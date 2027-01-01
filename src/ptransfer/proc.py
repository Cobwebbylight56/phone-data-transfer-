"""Subprocess helpers.

Every external binary (adb, fastboot, powershell) is invoked through here so
that timeouts, encoding and logging behave identically everywhere, and so that
tests can swap in a fake runner.
"""

from __future__ import annotations

import contextlib
import contextvars
import logging
import re
import subprocess
import threading
import time
from dataclasses import dataclass, field
from typing import Callable, Iterable, Sequence

log = logging.getLogger(__name__)

# On Windows, keep console windows from flashing up for every adb call.
try:  # pragma: no cover - platform dependent
    _NO_WINDOW = subprocess.CREATE_NO_WINDOW  # type: ignore[attr-defined]
except AttributeError:  # pragma: no cover
    _NO_WINDOW = 0


# The phone's PIN travels as ``input text`` / ``input keyevent``. The log file
# records every command and gets shared when something goes wrong, so what was
# typed must never reach it.
_TYPED = re.compile(r"(input (?:text|keyevent)) .*", re.DOTALL)


def loggable(args: "Sequence[str]") -> str:
    return _TYPED.sub(r"\1 [hidden]", " ".join(args))


class ToolError(RuntimeError):
    """Raised when an external tool cannot be run at all."""


@dataclass
class Result:
    args: Sequence[str]
    returncode: int
    stdout: str = ""
    stderr: str = ""
    timed_out: bool = False

    @property
    def ok(self) -> bool:
        return self.returncode == 0 and not self.timed_out

    @property
    def output(self) -> str:
        """stdout with stderr appended - adb likes to talk on both."""
        parts = [p for p in (self.stdout, self.stderr) if p]
        return "\n".join(parts).strip()

    def lines(self) -> list[str]:
        return [ln.strip() for ln in self.stdout.splitlines() if ln.strip()]


class Runner:
    """Thin wrapper over subprocess. Subclass/replace in tests."""

    def run(
        self,
        args: Sequence[str],
        timeout: float | None = 60.0,
        input_text: str | None = None,
        cwd: str | None = None,
    ) -> Result:
        log.debug("run: %s", loggable(args))
        cancel = _active_cancel.get()
        try:
            proc = subprocess.Popen(
                list(args),
                stdin=subprocess.PIPE if input_text is not None else None,
                stdout=subprocess.PIPE,
                stderr=subprocess.PIPE,
                text=True,
                encoding="utf-8",
                errors="replace",
                cwd=cwd,
                creationflags=_NO_WINDOW,
            )
        except FileNotFoundError as exc:
            raise ToolError(f"{args[0]!r} not found on PATH") from exc

        # With a cancel token in play, wait in short slices so that Stop works
        # even while the command prints nothing at all.
        deadline = None if timeout is None else time.monotonic() + timeout
        pending_input = input_text
        while True:
            left = None if deadline is None else max(0.0, deadline - time.monotonic())
            wait = left if cancel is None else min(0.2, 0.2 if left is None else left)
            try:
                out, err = proc.communicate(pending_input, timeout=wait)
                return Result(args, proc.returncode, out or "", err or "")
            except subprocess.TimeoutExpired:
                pending_input = None  # already handed over; sending it twice is an error
                if cancel is not None and cancel.is_set():
                    proc.kill()
                    proc.communicate()
                    raise Cancelled() from None
                if deadline is not None and time.monotonic() >= deadline:
                    proc.kill()
                    out, err = proc.communicate()
                    return Result(args, -1, out or "", err or "", timed_out=True)
            except BaseException:  # Ctrl-C: do not leave adb copying behind us
                proc.kill()
                raise

    def run_bytes(self, args: Sequence[str], timeout: float | None = 30.0) -> tuple[int, bytes]:
        """Run a command and return stdout as raw bytes.

        Needed for anything binary - ``screencap -p`` emits a PNG, and decoding
        it as text mangles it beyond recovery.
        """
        log.debug("run_bytes: %s", loggable(args))
        try:
            proc = subprocess.run(
                list(args),
                capture_output=True,
                timeout=timeout,
                creationflags=_NO_WINDOW,
            )
        except FileNotFoundError as exc:
            raise ToolError(f"{args[0]!r} not found on PATH") from exc
        except subprocess.TimeoutExpired:
            return -1, b""
        return proc.returncode, proc.stdout or b""

    def stream(
        self,
        args: Sequence[str],
        on_line: Callable[[str], None],
        timeout: float | None = None,
        cancel: "Cancel | None" = None,
    ) -> Result:
        """Run a command, calling ``on_line`` for each line of output.

        Used for long operations (``adb pull`` of a whole card, sideload) where
        the user needs to see something happening.
        """
        log.debug("stream: %s", loggable(args))
        collected: list[str] = []
        try:
            proc = subprocess.Popen(
                list(args),
                stdout=subprocess.PIPE,
                stderr=subprocess.STDOUT,
                text=True,
                encoding="utf-8",
                errors="replace",
                bufsize=1,
                creationflags=_NO_WINDOW,
            )
        except FileNotFoundError as exc:
            raise ToolError(f"{args[0]!r} not found on PATH") from exc

        cancel = cancel or _active_cancel.get()
        finished = threading.Event()
        timed_out = threading.Event()

        def watchdog() -> None:
            # Checking only when a line arrives would leave Stop dead for as
            # long as adb stays silent, which is exactly when it gets pressed.
            deadline = None if not timeout else time.monotonic() + timeout
            while not finished.wait(0.2):
                if cancel is not None and cancel.is_set():
                    proc.kill()
                    return
                if deadline is not None and time.monotonic() >= deadline:
                    timed_out.set()
                    proc.kill()
                    return

        threading.Thread(target=watchdog, daemon=True).start()
        try:
            assert proc.stdout is not None
            for raw in proc.stdout:
                line = raw.rstrip("\r\n")
                collected.append(line)
                on_line(line)
            proc.wait()
        except BaseException:
            proc.kill()
            raise
        finally:
            finished.set()
        if cancel is not None and cancel.is_set():
            raise Cancelled()
        return Result(
            args, proc.returncode or 0, "\n".join(collected), "", timed_out=timed_out.is_set()
        )


class Cancel:
    """Cooperative cancellation token shared between the GUI and the engine."""

    def __init__(self) -> None:
        self._event = threading.Event()

    def set(self) -> None:
        self._event.set()

    def is_set(self) -> bool:
        return self._event.is_set()

    def raise_if_cancelled(self) -> None:
        if self._event.is_set():
            raise Cancelled()

    @contextlib.contextmanager
    def active(self):
        """Make this the token that every command started in this thread obeys."""
        token = _active_cancel.set(self)
        try:
            yield self
        finally:
            _active_cancel.reset(token)


_active_cancel: contextvars.ContextVar["Cancel | None"] = contextvars.ContextVar(
    "ptransfer_cancel", default=None
)


class Cancelled(Exception):
    """Raised inside the engine when the user aborts an operation."""


@dataclass
class FakeRunner(Runner):
    """Test double: maps a command signature to a canned :class:`Result`."""

    responses: dict[str, Result] = field(default_factory=dict)
    calls: list[list[str]] = field(default_factory=list)
    default: Result | None = None
    binary_responses: dict[str, bytes] = field(default_factory=dict)

    def key(self, args: Iterable[str]) -> str:
        return " ".join(args)

    def run(self, args, timeout=60.0, input_text=None, cwd=None) -> Result:  # type: ignore[override]
        self.calls.append(list(args))
        k = self.key(args)
        if k in self.responses:
            return self.responses[k]
        for prefix, res in self.responses.items():
            if k.startswith(prefix):
                return res
        if self.default is not None:
            return self.default
        return Result(args, 0, "", "")

    def stream(self, args, on_line, timeout=None, cancel=None) -> Result:  # type: ignore[override]
        res = self.run(args)
        for line in res.stdout.splitlines():
            on_line(line)
        return res

    def run_bytes(self, args, timeout=30.0) -> tuple[int, bytes]:  # type: ignore[override]
        self.calls.append(list(args))
        k = self.key(args)
        for prefix, data in self.binary_responses.items():
            if k == prefix or k.startswith(prefix):
                return 0, data
        return 1, b""

