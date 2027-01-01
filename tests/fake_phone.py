"""A fake phone: enough of adb's behaviour to drive the engines end to end.

It simulates a storage tree, packages, and content providers, and it actually
writes files when ``adb pull`` is called - so the backup engine's verification
pass is exercised for real rather than mocked away.
"""

from __future__ import annotations

import hashlib
import posixpath
import shlex
from pathlib import Path

from ptransfer.content import parse_rows
from ptransfer.proc import Result, Runner


class FakePhone(Runner):
    def __init__(
        self,
        files: dict[str, bytes] | None = None,
        packages: dict[str, list[str]] | None = None,
        props: dict[str, str] | None = None,
        contacts: str = "",
        sms: str = "",
        calls: str = "",
        numbers: dict[str, list[str]] | None = None,
        provider_denied: bool = False,
        unpullable: set[str] | None = None,
    ) -> None:
        self.files = files or {}
        self.packages = packages or {}
        self.props = props or {
            "ro.product.brand": "Sony",
            "ro.product.manufacturer": "Sony",
            "ro.product.model": "XQ-CT54",
            "ro.product.device": "pdx223",
            "ro.build.version.release": "13",
            "ro.build.version.sdk": "33",
            "ro.build.display.id": "68.1.A.2.55",
        }
        self.contacts = contacts
        self.sms = sms
        self.calls = calls
        self.numbers = numbers or {}
        self.provider_denied = provider_denied
        self.unpullable = unpullable or set()
        self.unpushable: set[str] = set()
        self.dirs: set[str] = {"/sdcard"}
        self.unplugged = False
        self.listing_cut_short = False
        self.provider_output: dict[str, str] = {}  # exact output for a uri
        self.calls_made: list[list[str]] = []

    # --- Runner API ---------------------------------------------------
    def run(self, args, timeout=60.0, input_text=None, cwd=None) -> Result:
        self.calls_made.append(list(args))
        args = list(args)
        # strip "adb" and any "-s SERIAL"
        rest = args[1:]
        if rest[:1] == ["-s"]:
            rest = rest[2:]
        if not rest:
            return Result(args, 1, stderr="no command")

        verb, params = rest[0], rest[1:]
        handler = getattr(self, f"_do_{verb.replace('-', '_')}", None)
        if handler is None:
            return Result(args, 0, "")
        return handler(args, params)

    def stream(self, args, on_line, timeout=None, cancel=None) -> Result:
        res = self.run(args)
        for line in res.stdout.splitlines():
            on_line(line)
        return res

    # --- commands -----------------------------------------------------
    def _do_devices(self, args, params) -> Result:
        return Result(args, 0, "List of devices attached\nFAKE123  device product:x model:XQ_CT54\n")

    def _do_shell(self, args, params) -> Result:
        command = " ".join(params)
        return self._shell(args, command)

    def _do_exec_out(self, args, params) -> Result:
        return self._shell(args, " ".join(params))

    def _do_get_state(self, args, params) -> Result:
        if self.unplugged:
            return Result(args, 1, stderr="error: device not found")
        return Result(args, 0, "device")

    def _is_dir(self, path: str) -> bool:
        path = path.rstrip("/")
        return path in self.dirs or any(p.startswith(path + "/") for p in self.files)

    def _do_pull(self, args, params) -> Result:
        """Follows adb's own rules, including the two awkward ones.

        A folder pulled to a destination that exists lands *inside* it, and a
        folder copy stops at the first file it cannot read.
        """
        *remotes, local = [p for p in params if p != "-a"]
        target = Path(local)
        if len(remotes) > 1 and not target.is_dir():
            return Result(args, 1, stderr=f"adb: error: target '{local}' is not a directory")

        lines, errors, count = [], [], 0
        for remote in remotes:
            name = posixpath.basename(remote.rstrip("/"))
            if remote in self.files:
                if remote in self.unpullable:
                    errors.append(f"adb: error: failed to copy '{remote}': Permission denied")
                    continue
                dest = target / name if target.is_dir() else target
                if not dest.parent.is_dir():
                    errors.append(f"adb: error: cannot create '{dest}': No such file or directory")
                    continue
                dest.write_bytes(self.files[remote])
                lines.append(f"[ 50%] {remote}")
                count += 1
                continue
            inside = sorted(p for p in self.files if p.startswith(remote.rstrip("/") + "/"))
            if not inside:
                errors.append(f"adb: error: failed to stat remote object '{remote}'")
                continue
            base = target / name if target.exists() else target
            for path in inside:
                if path in self.unpullable:
                    errors.append(f"adb: error: failed to copy '{path}': Permission denied")
                    break
                dest = base / posixpath.relpath(path, remote)
                dest.parent.mkdir(parents=True, exist_ok=True)
                dest.write_bytes(self.files[path])
                lines.append(f"[ 50%] {path}")
                count += 1
        lines.append(f"{count} files pulled")
        return Result(args, 1 if errors else 0, "\n".join(lines), "\n".join(errors))

    def _do_push(self, args, params) -> Result:
        *locals_, remote = params
        into = self._is_dir(remote)
        if (remote.endswith("/") or len(locals_) > 1) and not into:
            return Result(args, 1, stderr=f"adb: error: target '{remote}' is not a directory")
        remote = remote.rstrip("/")
        for local in locals_:
            p = Path(local)
            if not p.exists():
                return Result(args, 1, stderr="no such local file")
            base = posixpath.join(remote, p.name) if into else remote
            if p.is_file():
                self._store(base, p.read_bytes())
            for f in p.rglob("*") if p.is_dir() else ():
                if f.is_file():
                    self._store(posixpath.join(base, f.relative_to(p).as_posix()), f.read_bytes())
        return Result(args, 0, "[100%] pushed\n1 file pushed")

    def _store(self, path: str, data: bytes) -> None:
        if path not in self.unpushable:
            self.files[path] = data

    def _do_install(self, args, params) -> Result:
        return Result(args, 0, "Success")

    def _do_install_multiple(self, args, params) -> Result:
        return Result(args, 0, "Success")

    def _do_reboot(self, args, params) -> Result:
        return Result(args, 0, "")

    def _do_start_server(self, args, params) -> Result:
        return Result(args, 0, "")

    def _do_kill_server(self, args, params) -> Result:
        return Result(args, 0, "")

    # --- the shell ----------------------------------------------------
    def _shell(self, args, command: str) -> Result:
        body, chained, marker = command.partition("; echo ")
        if chained:
            res = self._shell(args, body)
            if not self.listing_cut_short:
                res.stdout = res.stdout.rstrip("\n") + f"\n{marker}\n"
            return res
        if command.startswith("getprop") and command.strip() == "getprop":
            return Result(args, 0, "\n".join(f"[{k}]: [{v}]" for k, v in self.props.items()))
        if command.startswith("getprop "):
            name = shlex.split(command)[1]
            return Result(args, 0, self.props.get(name, ""))
        if command.startswith("[ -e "):
            path = shlex.split(command)[2]
            hit = any(p == path or p.startswith(path.rstrip("/") + "/") for p in self.files)
            return Result(args, 0, "yes" if hit or path == "/sdcard" else "no")
        if command.startswith("[ -d "):
            return Result(args, 0 if self._is_dir(shlex.split(command)[2]) else 1, "")
        if command == "ls /storage":
            cards = {p.split("/")[2] for p in self.files if p.startswith("/storage/")}
            return Result(args, 0, "\n".join(sorted(cards | {"emulated", "self"})))
        if "sha256sum" in command:
            words = shlex.split(command)
            hits = (
                [p for p in sorted(self.files) if p.startswith(words[1])] if words[0] == "find" else [words[1]]
            )
            return Result(
                args, 0, "\n".join(f"{hashlib.sha256(self.files[p]).hexdigest()}  {p}" for p in hits if p in self.files)
            )
        if "-exec stat" in command:
            root = shlex.split(command)[1]
            # /sdcard is a symlink, and toybox find does not follow one that is
            # named on its command line without a trailing slash.
            if root == "/sdcard":
                return Result(args, 1, "")
            rows = [
                f"{len(data)}|1700000000|{path}"
                for path, data in sorted(self.files.items())
                if path.startswith(root.rstrip("/") + "/")
            ]
            return Result(args, 0, "\n".join(rows))
        if command.startswith("pm list packages -3"):
            return Result(args, 0, "\n".join(f"package:{p}" for p in sorted(self.packages)))
        if command.startswith("pm list packages"):
            wanted = command.split()[-1]
            found = [p for p in self.packages if p == wanted]
            return Result(args, 0, "\n".join(f"package:{p}" for p in found))
        if command.startswith("pm path"):
            pkg = shlex.split(command)[2]
            return Result(args, 0, "\n".join(f"package:{p}" for p in self.packages.get(pkg, [])))
        if command.startswith("content query"):
            return self._content_query(args, command)
        if command.startswith("settings list"):
            ns = command.split()[-1]
            return Result(args, 0, f"{ns}_key=1\nanother_{ns}=hello")
        if command.startswith("dumpsys battery"):
            return Result(args, 0, "  level: 78")
        if command.startswith("dumpsys package"):
            return Result(args, 0, "    versionName=1.2.3")
        if command.startswith("mkdir"):
            self.dirs.add(shlex.split(command)[2].rstrip("/"))
            return Result(args, 0, "")
        if command.startswith("echo ok"):
            return Result(args, 0, "ok")
        if command.startswith("df "):
            return Result(args, 0, "/dev/fuse  118G  61G  57G  52% /storage/emulated")
        return Result(args, 0, "")

    def _content_query(self, args, command: str) -> Result:
        if self.provider_denied:
            return Result(
                args,
                0,
                "Error while accessing provider:sms\njava.lang.SecurityException: Permission Denial",
            )
        words = shlex.split(command)
        uri = words[words.index("--uri") + 1]
        if uri in self.provider_output:
            return Result(args, 0, self.provider_output[uri])
        columns = words[words.index("--projection") + 1].split(":") if "--projection" in words else []
        if columns:
            return Result(args, 0, self._project(self._canned(uri), columns))
        return Result(args, 0, self._canned(uri))

    def _project(self, text: str, columns) -> str:
        """Re-print the canned rows the way --projection would."""

        def cell(row, column):
            if column.startswith("hex("):
                return row.get(column[4:-1], "").encode().hex().upper()
            return row.get(column) or "NULL"

        rows = parse_rows(text)
        if not rows:
            return "No result found.\n"
        return "".join(
            f"Row: {i} " + ", ".join(f"{c}={cell(row, c)}" for c in columns) + "\n"
            for i, row in enumerate(rows)
        )

    def _canned(self, uri: str) -> str:
        if uri.endswith("contacts/data") or "contacts/data" in uri:
            # One row per detail, as Android stores it.
            rows = []
            for person in parse_rows(self.contacts):
                base = f"lookup={person['lookup']}, display_name={person.get('display_name', '')}"
                rows.append(f"{base}, mimetype=vnd.android.cursor.item/name, data1={person.get('display_name', '')}")
                for number in self.numbers.get(person["lookup"], []):
                    rows.append(f"{base}, mimetype=vnd.android.cursor.item/phone_v2, data2=2, data1={number}")
            return "".join(f"Row: {i} {r}\n" for i, r in enumerate(rows))
        if "sms" in uri:
            return self.sms
        if "call_log" in uri:
            return self.calls
        return ""
