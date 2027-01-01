"""Putting a bundle onto the new phone.

Three different kinds of restore, because Android treats them differently:

* **Direct** - files and APKs. adb pushes them, done.
* **Assisted** - contacts. The vCard is placed on the phone and the Contacts
  app imports it; one tap from the user.
* **Through an app** - messages and call logs. Android only lets the current
  default SMS app write to the message store, so they are left on the phone in
  the format a free, widely used app imports.

Anything claiming to restore messages over USB without an app on the phone is
either rooting it or lying.
"""

from __future__ import annotations

import json
import logging
import posixpath
import shlex
import time
from dataclasses import dataclass, field
from pathlib import Path

from .adb import Adb
from .content import calls_to_xml, sms_to_xml
from .copyplan import CopyPlan, batches, loose_plan, plan_copy, under
from .manifest import Bundle
from .proc import Cancel, Cancelled
from .progress import Reporter, human_bytes

log = logging.getLogger(__name__)

STAGING_DIR = "/sdcard/Download/ptransfer"
# Where a file goes when the new phone already has a different one by that name.
ASIDE_DIR = f"{STAGING_DIR}/from-old-phone"


@dataclass
class RestoreOptions:
    sections: tuple[str, ...] = ("media", "apps", "contacts", "sms", "calls")
    media_target: str = "/sdcard"
    install_apps: bool = True


@dataclass
class RestoreStep:
    name: str
    status: str = "pending"  # ok | partial | failed | skipped | needs-user
    message: str = ""
    files: int = 0
    bytes: int = 0
    todo: list[str] = field(default_factory=list)


@dataclass
class RestoreReport:
    steps: dict[str, RestoreStep] = field(default_factory=dict)
    seconds: float = 0.0
    complete: bool = True  # False when it was stopped part-way

    @property
    def ok(self) -> bool:
        """Everything a PC can do was done; the phone may still want a few taps."""
        return self.complete and all(
            s.status not in ("failed", "partial", "pending") for s in self.steps.values()
        )

    @property
    def needs_user(self) -> list[RestoreStep]:
        return [s for s in self.steps.values() if s.status == "needs-user"]

    def summary_lines(self) -> list[str]:
        out = []
        for name, s in self.steps.items():
            extra = f" - {s.message}" if s.message else ""
            out.append(f"  {name:<10} {s.status:<10}{extra}")
            for t in s.todo:
                out.append(f"      * {t}")
        return out


class RestoreEngine:
    def __init__(
        self,
        adb: Adb,
        serial: str | None,
        reporter: Reporter | None = None,
        cancel: Cancel | None = None,
    ) -> None:
        self.adb = adb
        self.serial = serial
        self.report = reporter or Reporter()
        self.cancel = cancel or Cancel()

    def run(self, bundle_path: str | Path, options: RestoreOptions | None = None) -> RestoreReport:
        options = options or RestoreOptions()
        started = time.time()
        bundle = Bundle.open(bundle_path)
        result = RestoreReport()

        src = bundle.manifest.source
        self.report.status(
            f"Restoring from {src.manufacturer} {src.model} (Android {src.android_release})"
        )

        handlers = {
            "media": self._restore_media,
            "apps": self._restore_apps,
            "contacts": self._restore_contacts,
            "sms": self._restore_messages,
            "calls": self._restore_calls,
        }
        for name in ("media", "apps", "contacts", "sms", "calls"):
            if name not in options.sections:
                result.steps[name] = RestoreStep(name, "skipped")
                continue
            self.report.start_section(name)
            try:
                self.cancel.raise_if_cancelled()
                step = handlers[name](bundle, options)
            except Cancelled:
                result.complete = False
                result.steps[name] = RestoreStep(name, "failed", "stopped by you")
                break
            except Exception as exc:
                log.exception("restore step %s failed", name)
                step = RestoreStep(name, "failed", f"{type(exc).__name__}: {exc}")
            result.steps[name] = step

        result.seconds = time.time() - started
        word = "finished" if result.complete else "stopped part-way"
        self.report.done(f"Restore {word} after {result.seconds:.0f}s")
        return result

    # --- steps --------------------------------------------------------
    def _restore_media(self, bundle: Bundle, options: RestoreOptions) -> RestoreStep:
        if not bundle.media_dir.exists():
            return RestoreStep("media", "skipped", "no media in this bundle")

        sizes = {
            p.relative_to(bundle.media_dir).as_posix(): p.stat().st_size
            for p in bundle.media_dir.rglob("*")
            if p.is_file()
        }
        if not sizes:
            return RestoreStep("media", "skipped", "no media in this bundle")

        # The new phone may already be in use. What it has stays as it is:
        # identical files are skipped, and where the names clash but the files
        # differ, the old phone's copy goes into a folder of its own.
        self.report.status("Checking what is already on the new phone")
        present = self._sizes_on_phone(options.media_target)
        aside_present = self._sizes_on_phone(ASIDE_DIR)
        clashes = {r for r, size in sizes.items() if r in present and present[r] not in (-1, size)}
        wanted = [r for r in sizes if r not in present]
        aside = [r for r in clashes if aside_present.get(r) != sizes[r]]

        total = sum(sizes[r] for r in wanted) + sum(sizes[r] for r in aside)
        self.report.status(f"Copying {len(wanted) + len(aside)} files ({human_bytes(total)}) to the phone")
        self._sent = 0
        self._push(plan_copy(sizes, wanted), wanted, sizes, bundle.media_dir, options.media_target, total)
        if aside:
            self._push(loose_plan(aside), aside, sizes, bundle.media_dir, ASIDE_DIR, total)

        # Check against the phone itself: adb's exit code cannot say which
        # files of a folder made it.
        missing = self._not_arrived(wanted, sizes, options.media_target)
        if missing:
            self.report.status(f"Going back for {len(missing)} files that did not arrive")
            self._push(loose_plan(missing), missing, sizes, bundle.media_dir, options.media_target, total)
            missing = self._not_arrived(wanted, sizes, options.media_target)
        if aside:
            missing += self._not_arrived(aside, sizes, ASIDE_DIR)

        # Modern Android indexes new files itself; asking for a scan makes sure
        # the gallery has them. Older builds have no such call and ignore it.
        self.adb.shell(
            "content call --uri content://media --method scan_volume --arg external_primary",
            self.serial,
            timeout=300,
        )

        step = RestoreStep("media", "ok", files=len(sizes) - len(missing), bytes=total)
        if clashes:
            step.message = (
                f"{len(clashes)} files had the same name as a different file on the new phone; "
                "both were kept, and the old phone's copies are in Download/ptransfer/from-old-phone"
            )
        if missing:
            step.status = "partial" if step.files else "failed"
            step.message = f"{len(missing)} files did not reach the new phone"
            step.todo = missing[:10]
        return step

    def _sizes_on_phone(self, folder: str) -> dict[str, int]:
        if not self.adb.shell(f"[ -d {shlex.quote(folder + '/')} ]", self.serial, timeout=30).ok:
            return {}
        files, _ = self.adb.list_files(folder, self.serial)
        return {f.relative_to(folder): f.size for f in files}

    def _not_arrived(self, rels: list[str], sizes: dict[str, int], folder: str) -> list[str]:
        on_phone = self._sizes_on_phone(folder)
        return [r for r in rels if on_phone.get(r) not in (sizes[r], -1)]

    def _push(
        self,
        plan: CopyPlan,
        wanted: list[str],
        sizes: dict[str, int],
        local_root: Path,
        remote_root: str,
        total: int,
    ) -> None:
        def push(sources: list[str], parent: str, label: str, size: int) -> None:
            self.cancel.raise_if_cancelled()
            dest = posixpath.join(remote_root, parent) if parent else remote_root
            made = self.adb.shell(f"mkdir -p {shlex.quote(dest + '/')}", self.serial)
            if not made.ok:
                log.warning("mkdir %s: %s", dest, made.output.strip()[:200])
            self.report.status(f"Copying {label} ({human_bytes(size)})")

            def on_line(line: str) -> None:
                if "%]" in line:
                    self.report.progress(
                        min(1.0, self._sent / total) if total else -1,
                        line.strip()[-70:],
                        done_bytes=self._sent,
                        total_bytes=total,
                    )

            # The trailing slash, and naming the *parent* folder, are what stop
            # adb creating DCIM/DCIM when the phone already has a DCIM.
            res = self.adb.push(sources, dest + "/", self.serial, on_line=on_line, cancel=self.cancel)
            if not res.ok:
                log.warning("push of %s: %s", label, res.output.strip()[-300:])
            self._sent = min(total, self._sent + size)
            self.report.progress(
                self._sent / total if total else -1,
                f"{label} done",
                done_bytes=self._sent,
                total_bytes=total,
                throttle=0,
            )

        for folder in plan.folders:
            size = sum(sizes[r] for r in under(folder, wanted))
            push([str(local_root / folder)], posixpath.dirname(folder), folder, size)
        for parent, rels in plan.loose.items():
            for batch in batches(str(local_root / r) for r in rels):
                size = sum(Path(p).stat().st_size for p in batch)
                push(batch, parent, parent or "loose files", size)

    def _restore_apps(self, bundle: Bundle, options: RestoreOptions) -> RestoreStep:
        index_path = bundle.apps_dir / "apps.json"
        if not index_path.exists():
            return RestoreStep("apps", "skipped", "no apps in this bundle")
        if not options.install_apps:
            return RestoreStep("apps", "skipped", "app install turned off")

        index = json.loads(index_path.read_text(encoding="utf-8")).get("packages", {})
        installed, failed = 0, []
        for i, (pkg, files) in enumerate(sorted(index.items()), 1):
            self.cancel.raise_if_cancelled()
            self.report.progress(i / max(1, len(index)), f"{pkg} ({i}/{len(index)})", done_items=i, total_items=len(index))
            apks = [str(bundle.apps_dir / pkg / f) for f in files]
            apks = [a for a in apks if Path(a).exists()]
            if not apks:
                failed.append(f"{pkg}: APK missing from bundle")
                continue
            res = self.adb.install_multiple(apks, self.serial)
            if res.ok and "Success" in res.output:
                installed += 1
            else:
                failed.append(f"{pkg}: {_short_install_error(res.output)}")

        status = "ok" if not failed else ("partial" if installed else "failed")
        msg = f"{installed} installed"
        if failed:
            msg += f", {len(failed)} refused by the new phone"
        return RestoreStep("apps", status, msg, files=installed, todo=failed[:15])

    def _restore_contacts(self, bundle: Bundle, options: RestoreOptions) -> RestoreStep:
        vcf = bundle.data_dir / "contacts.vcf"
        if not vcf.exists():
            return RestoreStep("contacts", "skipped", "no contacts in this bundle")

        self.adb.shell(f"mkdir -p {STAGING_DIR}", self.serial)
        remote = f"{STAGING_DIR}/contacts.vcf"
        res = self.adb.push(str(vcf), remote, self.serial)
        if not res.ok:
            return RestoreStep("contacts", "failed", res.output.strip()[:200])

        return RestoreStep(
            "contacts",
            "needs-user",
            "vCard copied to the phone - import it from the Contacts app.",
            files=1,
            bytes=vcf.stat().st_size,
            todo=[
                "On the phone: Contacts > Settings (or the three-dot menu) > Import",
                "Choose 'from .vcf file' and pick Download/ptransfer/contacts.vcf",
            ],
        )

    def _restore_messages(self, bundle: Bundle, options: RestoreOptions) -> RestoreStep:
        return self._stage_for_app(
            bundle, "sms", "sms.json", sms_to_xml, "messages", "Android will not let a PC write them into the messaging app"
        )

    def _restore_calls(self, bundle: Bundle, options: RestoreOptions) -> RestoreStep:
        return self._stage_for_app(
            bundle, "calls", "calls.json", calls_to_xml, "call log entries", "an app on the phone has to put them back"
        )

    def _stage_for_app(
        self, bundle: Bundle, name: str, source: str, convert, noun: str, why: str
    ) -> RestoreStep:
        """Put the records on the phone as a file a free app there can import."""
        path = bundle.data_dir / source
        if not path.exists():
            return RestoreStep(name, "skipped", f"no {noun} in this bundle")
        entries = json.loads(path.read_text(encoding="utf-8"))
        if not entries:
            return RestoreStep(name, "skipped", f"no {noun} in this bundle")

        # The app finds its files by this pattern: kind, dash, date.
        xml = bundle.data_dir / f"{name}-{time.strftime('%Y%m%d%H%M%S')}.xml"
        xml.write_text(convert(entries), encoding="utf-8")
        try:
            self.adb.shell(f"mkdir -p {STAGING_DIR}", self.serial)
            res = self.adb.push(str(xml), f"{STAGING_DIR}/{xml.name}", self.serial)
        finally:
            xml.unlink()  # made for the phone; the bundle keeps the original
        if not res.ok:
            return RestoreStep(name, "failed", res.output.strip()[:200])
        return RestoreStep(
            name,
            "needs-user",
            f"{len(entries)} {noun} are on the new phone as a file; {why}.",
            files=1,
            todo=[
                "On the new phone, install the free app 'SMS Backup & Restore' (by SyncTech) from the Play Store",
                f"In it: Restore, then choose the folder Download/ptransfer and pick {xml.name}",
                "Let it be the messaging app while it works, then switch back to your usual one",
            ],
        )


def _short_install_error(output: str) -> str:
    for line in output.splitlines():
        if "Failure" in line or "INSTALL_FAILED" in line:
            return line.strip()[:160]
    return output.strip()[:160] or "install failed"
