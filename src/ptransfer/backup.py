"""Pulling everything off the source phone into a bundle.

What is and is not possible without rooting the phone, stated plainly because
it decides the whole design:

* Photos, videos, music, documents, downloads - everything in internal
  storage - copy perfectly. This is the bulk of what people mean by "my data".
* Contacts, text messages and call logs can be read through the content
  providers when the build allows the shell user to, which stock Android does.
  Picture messages (MMS), contact photos and drafts are not copied.
* Installed apps: the APKs copy. Their *private data* does not - Android
  deliberately isolates it, and no unrooted PC tool can reach it. The honest
  answer is that app data comes back via each app's own account sign-in or
  Google's backup, and this app says so rather than pretending otherwise.
"""

from __future__ import annotations

import contextlib
import csv
import hashlib
import json
import logging
import os
import posixpath
import re
import shlex
import shutil
import threading
import time
from dataclasses import dataclass, field
from pathlib import Path

from . import __version__
from .adb import Adb, RemoteFile, filter_inventory
from .content import (
    CALL_COLUMNS,
    CALLS_URI,
    CONTACT_DATA_COLUMNS,
    CONTACT_DATA_URI,
    MMS_URI,
    SMS_COLUMNS,
    SMS_HEX_COLUMNS,
    SMS_URI,
    ProviderError,
    check_provider_output,
    decode_hex_body,
    has_rows,
    normalise_calls,
    normalise_sms,
    parse_projected,
    parse_rows,
    rows_to_vcard,
)
from .copyplan import CopyPlan, batches, loose_plan, plan_copy, under
from .devices import Device
from .manifest import Bundle, SectionResult, SourceDevice, sha256_file
from .proc import Cancel, Cancelled
from .progress import Reporter, human_bytes

log = logging.getLogger(__name__)

DEFAULT_MEDIA_EXCLUDES = (
    "Android/data/*",
    "Android/obb/*",
    "*/.thumbnails/*",
    ".thumbnails/*",
    "*/cache/*",
    "*/.trashed-*",
    "LOST.DIR/*",
)

SECTIONS = ("deviceinfo", "media", "contacts", "sms", "calls", "apps", "settings")

_PULL_PROGRESS = re.compile(r"\[\s*(\d+)%\]\s+(\S.*)$")


class PhoneLost(RuntimeError):
    """The phone stopped answering, so nothing after this point can be read."""


@dataclass
class BackupOptions:
    sections: tuple[str, ...] = SECTIONS
    media_excludes: tuple[str, ...] = DEFAULT_MEDIA_EXCLUDES
    include_apk_splits: bool = True
    verify: bool = True
    skip_existing: bool = True
    max_media_bytes: int = 0  # 0 = no limit


@dataclass
class BackupReport:
    bundle_path: str = ""
    sections: dict[str, SectionResult] = field(default_factory=dict)
    warnings: list[str] = field(default_factory=list)
    seconds: float = 0.0
    complete: bool = True  # False when it was stopped or the phone went away

    @property
    def ok(self) -> bool:
        return self.complete and all(
            s.status in ("ok", "skipped", "partial") for s in self.sections.values()
        )

    def summary_lines(self) -> list[str]:
        lines = []
        for name, s in self.sections.items():
            detail = []
            if s.items:
                detail.append(f"{s.items} items")
            if s.files:
                detail.append(f"{s.files} files")
            if s.bytes:
                detail.append(human_bytes(s.bytes))
            tail = ", ".join(detail)
            msg = f" - {s.message}" if s.message else ""
            lines.append(f"  {name:<10} {s.status:<8} {tail}{msg}")
        return lines


class BackupEngine:
    def __init__(
        self,
        adb: Adb,
        device: Device,
        reporter: Reporter | None = None,
        cancel: Cancel | None = None,
    ) -> None:
        self.adb = adb
        self.device = device
        self.serial = device.serial or None
        self.report = reporter or Reporter()
        self.cancel = cancel or Cancel()
        self._digests: dict[Path, str] = {}  # worked out while checking copies

    # --- entry point --------------------------------------------------
    def run(self, dest: str | Path, options: BackupOptions | None = None) -> BackupReport:
        options = options or BackupOptions()
        started = time.time()
        bundle = Bundle.create(dest, self._source(), app_version=__version__)
        result = BackupReport(bundle_path=str(bundle.root))

        handlers = {
            "deviceinfo": self._do_deviceinfo,
            "media": self._do_media,
            "contacts": self._do_contacts,
            "sms": self._do_sms,
            "calls": self._do_calls,
            "apps": self._do_apps,
            "settings": self._do_settings,
        }

        for name in SECTIONS:
            if name not in options.sections:
                # A resumed bundle may already hold this from an earlier run.
                if name not in bundle.manifest.sections:
                    bundle.record(SectionResult(name, "skipped", message="not selected"))
                continue
            self.report.start_section(name)
            try:
                self.cancel.raise_if_cancelled()
                section = handlers[name](bundle, options)
            except Cancelled:
                result.complete = False
                section = SectionResult(name, "failed", message="stopped by you")
                bundle.record(section)
                result.sections[name] = section
                bundle.warn("Backup stopped part-way. Run it again to carry on where it left off.")
                break
            except PhoneLost as exc:
                result.complete = False
                section = SectionResult(name, "failed", message=str(exc))
                bundle.record(section)
                result.sections[name] = section
                self.report.error(str(exc))
                bundle.warn(f"{exc} Plug it back in and run the backup again to carry on.")
                break
            except ProviderError as exc:
                section = SectionResult(name, "failed", message=str(exc))
            except Exception as exc:  # keep going: one bad section must not lose the rest
                log.exception("section %s failed", name)
                section = SectionResult(name, "failed", message=f"{type(exc).__name__}: {exc}")
            bundle.record(section)
            result.sections[name] = section
            if section.status == "failed":
                self.report.warn(f"{name}: {section.message}")

        # A stopped backup gets no checksums: they would take minutes, and would
        # vouch for a bundle that is known to be incomplete.
        if options.verify and result.complete:
            self.report.start_section("verify", "Hashing the bundle")

            def hashing(fraction: float, rel: str) -> None:
                self.cancel.raise_if_cancelled()
                self.report.progress(fraction, f"hashing {rel}")

            try:
                count = bundle.write_checksums(progress=hashing, known=self._digests)
                self.report.status(f"Wrote checksums for {count} files")
            except Cancelled:
                bundle.warn("Everything was copied, but the final check was stopped before it finished.")

        bundle.finish(complete=result.complete)
        result.warnings = list(bundle.manifest.warnings)
        result.seconds = time.time() - started
        word = "finished" if result.complete else "stopped part-way"
        self.report.done(f"Backup {word} after {result.seconds:.0f}s -> {bundle.root}")
        return result

    def _require_phone(self) -> None:
        if not self.adb.connected(self.serial):
            raise PhoneLost("The phone stopped answering - it was unplugged, restarted or switched off.")

    # --- sections -----------------------------------------------------
    def _source(self) -> SourceDevice:
        d = self.device
        return SourceDevice(
            serial=d.serial,
            brand=d.brand,
            manufacturer=d.manufacturer,
            model=d.model,
            device=d.device_name,
            android_release=d.android_release,
            sdk=d.sdk,
            build_id=d.build_id,
        )

    def _do_deviceinfo(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        props = self.device.props or self.adb.all_props(self.serial)
        path = bundle.data_dir / "device.json"
        payload = {
            "captured_at": time.strftime("%Y-%m-%dT%H:%M:%S"),
            "serial": self.device.serial,
            "props": props,
            "storage_root": self.adb.storage_root(self.serial),
            "battery": self.adb.battery_level(self.serial),
        }
        path.write_text(json.dumps(payload, indent=2, sort_keys=True), encoding="utf-8")
        return SectionResult("deviceinfo", "ok", files=1, bytes=path.stat().st_size, items=len(props))

    def _do_media(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        bundle.media_dir.mkdir(parents=True, exist_ok=True)
        places = [(self.adb.storage_root(self.serial), bundle.media_dir, options.media_excludes)]
        for card in self.adb.sd_cards(self.serial):
            # Beside the phone's own folders, so a restore brings it back too.
            places.append((card, bundle.media_dir / f"SD card {posixpath.basename(card)}", ()))

        total = 0
        problems: list[str] = []
        for root, local_root, excludes in places:
            count, bad = self._copy_storage(bundle, options, root, local_root, excludes)
            total += count
            problems += bad
        if not total:
            self._require_phone()
            return SectionResult(
                "media", "failed", message="The phone showed no files. Unlock it with its PIN and try again."
            )

        report_path = bundle.logs_dir / "media-not-copied.txt"
        report_path.unlink(missing_ok=True)
        size = _local_bytes(bundle.media_dir)
        if not problems:
            return SectionResult("media", "ok", files=total, bytes=size)

        report_path.write_text("\n".join(problems) + "\n", encoding="utf-8")
        bundle.warn(
            f"{len(problems)} files need a look; they are listed in logs/{report_path.name}. "
            "Files that were changing during the copy show up here too - running the backup "
            "again picks those up."
        )
        return SectionResult(
            "media",
            "partial" if len(problems) < total else "failed",
            files=total - len(problems),
            bytes=size,
            message=f"{len(problems)} files not copied",
        )

    def _copy_storage(
        self,
        bundle: Bundle,
        options: BackupOptions,
        root: str,
        local_root: Path,
        excludes: tuple[str, ...],
    ) -> tuple[int, list[str]]:
        """Copy one storage area. Returns (files there, problems found)."""
        self.report.status(f"Listing files under {root} (this takes a minute on a full phone)")
        full_inventory, method = self.adb.list_files(root, self.serial)
        inventory = filter_inventory(full_inventory, root, excludes)
        if not inventory:
            return 0, []

        total_bytes = sum(max(0, f.size) for f in inventory)
        self.report.status(
            f"{len(inventory)} files, {human_bytes(total_bytes)} to copy (listed via {method})"
        )
        if options.max_media_bytes and total_bytes > options.max_media_bytes:
            bundle.warn(
                f"Media is {human_bytes(total_bytes)}, above the {human_bytes(options.max_media_bytes)} limit set."
            )
        local_root.mkdir(parents=True, exist_ok=True)

        by_rel = {f.relative_to(root): f for f in inventory}
        if options.skip_existing:
            wanted = [f.relative_to(root) for f in _missing_files(inventory, root, local_root)]
        else:
            wanted = list(by_rel)
        if len(wanted) < len(by_rel):
            self.report.status(f"{len(by_rel) - len(wanted)} files already copied, skipping those")

        needed = sum(max(0, by_rel[r].size) for r in wanted)
        free = shutil.disk_usage(local_root).free
        if free < needed * 1.02:
            raise OSError(
                f"Not enough room on this PC: {human_bytes(needed)} is needed and {human_bytes(free)} "
                "is free. Choose a drive with more space."
            )

        tracker = _PullTracker({f.path: max(0, f.size) for f in inventory}, done_bytes=total_bytes - needed)
        everything = [f.relative_to(root) for f in full_inventory]
        self._pull(plan_copy(everything, wanted), wanted, root, local_root, tracker, total_bytes)

        # adb abandons a folder at the first file it cannot read, so what is
        # missing now is mostly files it never reached. Ask for them by name.
        missing = _missing_files(inventory, root, local_root)
        if missing:
            self._require_phone()
            self.report.status(f"Going back for {len(missing)} files that did not come across")
            # Names Windows cannot store are fetched singly, under a close one.
            renamed = [f for f in missing if _local_path(f, root, local_root) != local_root / f.relative_to(root)]
            for f in renamed:
                self._pull_one(f, root, local_root)
            rels = [f.relative_to(root) for f in missing if f not in renamed]
            tracker.done_bytes = total_bytes - sum(max(0, f.size) for f in missing)
            self._pull(loose_plan(rels), rels, root, local_root, tracker, total_bytes)
            self._require_phone()
            missing = _missing_files(inventory, root, local_root)

        problems = [f"not copied: {f.path}" for f in missing]
        if options.verify:
            gone = {f.path for f in missing}
            problems += self._check_copies([f for f in inventory if f.path not in gone], root, local_root, bundle)
        return len(inventory), problems

    def _pull_one(self, f: RemoteFile, root: str, local_root: Path) -> None:
        self.cancel.raise_if_cancelled()
        dest = _local_path(f, root, local_root)
        dest.parent.mkdir(parents=True, exist_ok=True)
        self.adb.pull(f.path, str(dest), self.serial)

    def _check_copies(
        self, files: list[RemoteFile], root: str, local_root: Path, bundle: Bundle
    ) -> list[str]:
        """Compare every copy with the phone's own fingerprint of the original.

        A file of the right size can still hold the wrong bytes. This is the
        only check that can honestly say a photo arrived intact.
        """
        sizes = {f.path: max(0, f.size) for f in files}
        total = sum(sizes.values())
        seen = 0

        def progress(path: str) -> None:
            nonlocal seen
            seen += sizes.get(path, 0)
            self.report.progress(
                min(1.0, seen / total) if total else -1,
                f"checking {posixpath.basename(path)}",
                done_bytes=seen,
                total_bytes=total,
            )

        self.report.status("Checking every copy against the phone")
        on_phone = self.adb.hash_files(root, self.serial, on_file=progress)
        self._require_phone()
        if not on_phone:
            bundle.warn("This phone cannot fingerprint its files, so the copies were checked by size only.")
            return []

        problems = []
        for f in files:
            self.cancel.raise_if_cancelled()
            local = _local_path(f, root, local_root)
            digest = sha256_file(local)
            if digest != on_phone.get(f.path):
                # Damaged on the way, or changed since. A fresh copy settles it.
                self._pull_one(f, root, local_root)
                digest = sha256_file(local) if local.exists() else ""
                now = self.adb.shell(f"sha256sum {shlex.quote(f.path)}", self.serial, timeout=600).stdout[:64]
                if not digest or digest != now:
                    problems.append(f"does not match the phone: {f.path}")
                    continue
            self._digests[local] = digest
        return problems

    def _pull(
        self,
        plan: CopyPlan,
        wanted: list[str],
        root: str,
        local_root: Path,
        tracker: "_PullTracker",
        total_bytes: int,
    ) -> None:
        """Carry out a copy plan. What arrived is judged by the caller, from disk."""

        def show(label: str, done: int = -1, **kw) -> None:
            done = max(done, tracker.done_bytes)
            self.report.progress(
                min(1.0, done / total_bytes) if total_bytes else -1,
                label,
                done_bytes=done,
                total_bytes=total_bytes,
                **kw,
            )

        def on_line(line: str) -> None:
            m = _PULL_PROGRESS.search(line)
            if m:
                tracker.saw(m.group(2).strip())
                show(tracker.current_label())

        def pull(sources: list[str], parent: str, label: str, size: int, count: int) -> None:
            self.cancel.raise_if_cancelled()
            before = tracker.done_bytes
            dest = local_root / parent if parent else local_root
            dest.mkdir(parents=True, exist_ok=True)
            self.report.status(f"Copying {label} ({count} files, {human_bytes(size)})")
            with _watch_growth(local_root, lambda grown: show(label, done=before + min(grown, size))):
                res = self.adb.pull(sources, str(dest), self.serial, on_line=on_line, cancel=self.cancel)
            if not res.ok:
                log.warning("pull of %s: %s", label, res.output.strip()[-300:])
                self._require_phone()
            tracker.settle(before + size)
            show(f"{label} done", throttle=0)

        def size_of(paths: list[str]) -> int:
            return sum(tracker.sizes.get(p, 0) for p in paths)

        for folder in plan.folders:
            inside = [posixpath.join(root, r) for r in under(folder, wanted)]
            # The destination is the folder's *parent*: given one that already
            # exists, adb would nest the copy inside it.
            pull(
                [posixpath.join(root, folder)],
                posixpath.dirname(folder),
                folder,
                size_of(inside),
                len(inside),
            )
        for parent, rels in plan.loose.items():
            for batch in batches(posixpath.join(root, r) for r in rels):
                pull(batch, parent, parent or "loose files", size_of(batch), len(batch))

    def _do_contacts(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        rows = self._rows(CONTACT_DATA_URI, CONTACT_DATA_COLUMNS, parse_projected, timeout=300)
        text, people = rows_to_vcard(rows)
        if not people:
            return SectionResult("contacts", "ok", items=0, message="no contacts on this phone")
        path = bundle.data_dir / "contacts.vcf"
        path.write_text(text, encoding="utf-8", newline="")
        return SectionResult(
            "contacts",
            "ok",
            files=1,
            bytes=path.stat().st_size,
            items=people,
            message="everything except contact photos",
        )

    def _rows(self, uri: str, columns, parse, timeout: float) -> list[dict[str, str]]:
        """Read a provider, or raise - never an empty list standing in for an error."""
        res = self.adb.content_query(uri, self.serial, timeout=timeout, columns=columns)
        if res.timed_out:
            self._require_phone()
            raise ProviderError("The phone took too long to answer.", res.output)
        if not has_rows(res.stdout):
            check_provider_output(res.output)
            if "no result found" not in res.output.lower():
                # Neither rows nor "there are none": something went wrong.
                self._require_phone()
                raise ProviderError(res.output.strip()[:200] or "The phone sent nothing back.", res.output)
        return parse(res.stdout, columns) if columns else parse(res.stdout)

    def _provider_rows(self, uri: str, columns, timeout: float) -> list[dict[str, str]]:
        try:
            return self._rows(uri, columns, parse_projected, timeout)
        except ProviderError:
            # Some makers drop a standard column, which fails the whole query.
            return self._rows(uri, (), parse_rows, timeout)

    def _do_sms(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        try:
            rows = decode_hex_body(self._rows(SMS_URI, SMS_HEX_COLUMNS, parse_projected, timeout=900))
        except (ProviderError, ValueError):
            # Not every maker's message store will hex-encode for us.
            rows = self._provider_rows(SMS_URI, SMS_COLUMNS, timeout=600)
        messages = normalise_sms(rows)
        path = bundle.data_dir / "sms.json"
        path.write_text(json.dumps(messages, indent=1, ensure_ascii=False), encoding="utf-8")
        _write_csv(
            bundle.data_dir / "Texts.csv",
            ("When", "Direction", "Number", "Message"),
            ((_when(m["date"]), _SMS_WORDS.get(m["type"], "Other"), m["address"], m["body"]) for m in messages),
        )
        note = "" if messages else "the phone reports no messages"

        pictures = self._count(MMS_URI)
        if pictures:
            bundle.warn(
                f"{pictures} picture or group messages (MMS) are on the phone and are NOT in this "
                "backup - only ordinary texts are. Save those from the phone itself."
            )
        if self.device.sdk >= 37:
            bundle.warn(
                "Android 17 hides some conversations from a PC. Check the message count against "
                "the phone before you wipe or sell it."
            )
        return SectionResult("sms", "ok", files=1, bytes=path.stat().st_size, items=len(messages), message=note)

    def _count(self, uri: str) -> int:
        try:
            return len(self._rows(uri, ("_id",), parse_projected, timeout=120))
        except ProviderError:
            return 0

    def _do_calls(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        calls = normalise_calls(self._provider_rows(CALLS_URI, CALL_COLUMNS, timeout=300))
        path = bundle.data_dir / "calls.json"
        path.write_text(json.dumps(calls, indent=1, ensure_ascii=False), encoding="utf-8")
        _write_csv(
            bundle.data_dir / "Calls.csv",
            ("When", "Type", "Seconds", "Number", "Name"),
            (
                (_when(c["date"]), _CALL_WORDS.get(c["type"], "Other"), c["duration"], c["number"], c["name"])
                for c in calls
            ),
        )
        return SectionResult("calls", "ok", files=1, bytes=path.stat().st_size, items=len(calls))

    def _do_apps(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        packages = self.adb.third_party_packages(self.serial)
        if not packages:
            self._require_phone()
            return SectionResult("apps", "ok", items=0, message="no user-installed apps found")

        bundle.warn(
            "App APKs are saved, but Android does not let a PC read apps' private data without "
            "rooting the phone. Sign in to each app on the new phone to get its data back."
        )
        total_files = 0
        total_bytes = 0
        failed: list[str] = []
        index: dict[str, list[str]] = {}

        for i, pkg in enumerate(packages, 1):
            self.cancel.raise_if_cancelled()
            self.report.progress(i / len(packages), f"{pkg} ({i}/{len(packages)})", done_items=i, total_items=len(packages))
            paths = self.adb.package_paths(pkg, self.serial)
            if not paths:
                failed.append(pkg)
                continue
            if not options.include_apk_splits:
                paths = [p for p in paths if p.endswith("base.apk")] or paths[:1]
            out_dir = bundle.apps_dir / pkg
            out_dir.mkdir(parents=True, exist_ok=True)
            saved: list[str] = []
            for remote in paths:
                dest = out_dir / posixpath.basename(remote)
                res = self.adb.pull(remote, str(dest), self.serial, timeout=600)
                if res.ok and dest.exists():
                    saved.append(dest.name)
                    total_files += 1
                    total_bytes += dest.stat().st_size
                else:
                    dest.unlink(missing_ok=True)  # half an APK is no use to anyone
                    self._require_phone()
            # An app missing one of its parts will not install, so it is all
            # or nothing.
            if len(saved) == len(paths):
                index[pkg] = saved
            else:
                failed.append(pkg)

        labels = self._app_labels(list(index))
        (bundle.apps_dir / "apps.json").write_text(
            json.dumps(
                {"packages": index, "labels": labels, "failed": failed},
                indent=2,
                sort_keys=True,
            ),
            encoding="utf-8",
        )
        status = "partial" if failed else "ok"
        msg = f"{len(failed)} apps could not be copied (usually system-protected)" if failed else ""
        return SectionResult("apps", status, files=total_files, bytes=total_bytes, items=len(index), message=msg)

    def _app_labels(self, packages: list[str]) -> dict[str, str]:
        """Human names for the packages, best effort - purely cosmetic."""
        labels: dict[str, str] = {}
        for pkg in packages:
            res = self.adb.shell(
                f"dumpsys package {shlex.quote(pkg)} | grep -m1 -i 'application-label\\|versionName'",
                self.serial,
                timeout=20,
            )
            m = re.search(r"versionName=(\S+)", res.output)
            labels[pkg] = m.group(1) if m else ""
        return labels

    def _do_settings(self, bundle: Bundle, options: BackupOptions) -> SectionResult:
        out: dict[str, dict[str, str]] = {}
        for namespace in ("system", "secure", "global"):
            res = self.adb.shell(f"settings list {namespace}", self.serial, timeout=60)
            values: dict[str, str] = {}
            for line in res.lines():
                key, sep, value = line.partition("=")
                if sep:
                    values[key.strip()] = value.strip()
            out[namespace] = values
        if not any(out.values()):
            self._require_phone()
            return SectionResult("settings", "failed", message="the phone would not list its settings")
        path = bundle.data_dir / "settings.json"
        path.write_text(json.dumps(out, indent=2, sort_keys=True), encoding="utf-8")
        count = sum(len(v) for v in out.values())
        return SectionResult(
            "settings",
            "ok",
            files=1,
            bytes=path.stat().st_size,
            items=count,
            message="reference copy - Android does not allow most of these to be written back",
        )


class _PullTracker:
    """Turns adb pull's per-file progress lines into a byte count."""

    def __init__(self, sizes: dict[str, int], done_bytes: int = 0) -> None:
        self.sizes = sizes
        self.done_bytes = done_bytes
        self._current = ""
        self._counted: set[str] = set()

    def saw(self, remote_path: str) -> None:
        if remote_path == self._current:
            return
        if self._current and self._current not in self._counted:
            self.done_bytes += self.sizes.get(self._current, 0)
            self._counted.add(self._current)
        self._current = remote_path

    def settle(self, done_bytes: int) -> None:
        self.done_bytes = done_bytes
        self._current = ""

    def current_label(self) -> str:
        return posixpath.basename(self._current) or "copying"


# Android allows these in a file name and Windows does not.
_WINDOWS_ILLEGAL = re.compile(r'[<>:"|?*\\\x00-\x1f]|[. ](?=/|$)')
_WINDOWS_RESERVED = re.compile(r"(^|/)(?=(?:con|prn|aux|nul|com\d|lpt\d)(?:[./]|$))", re.IGNORECASE)
_WINDOWS_MAX_PATH = 235  # 259 is the limit; adb and the folder itself need some of it


def local_name(rel: str, windows: bool = os.name == "nt") -> str:
    """The name a phone file gets on this PC."""
    if not windows:
        return rel
    return _WINDOWS_RESERVED.sub(r"\1_", _WINDOWS_ILLEGAL.sub("_", rel))


def _local_path(f: RemoteFile, root: str, local_root: Path) -> Path:
    rel = f.relative_to(root)
    path = local_root / local_name(rel)
    if os.name == "nt" and len(str(path)) > _WINDOWS_MAX_PATH:
        tag = hashlib.sha256(rel.encode()).hexdigest()[:8]
        path = local_root / "Long names" / f"{tag}_{path.stem[:40]}{path.suffix[:10]}"
    return path


def _missing_files(files: list[RemoteFile], root: str, local_root: Path) -> list[RemoteFile]:
    missing = []
    for f in files:
        p = _local_path(f, root, local_root)
        if not p.exists() or (f.size >= 0 and p.stat().st_size != f.size):
            missing.append(f)
    return missing


@contextlib.contextmanager
def _watch_growth(folder: Path, report, every: float = 3.0):
    """Report how much ``folder`` has grown, while a copy into it runs.

    adb only names files as it goes when it is talking to a real console. Run
    from a program it stays silent, and a 50 GB photo folder would look hung.
    """
    start = _local_bytes(folder)
    finished = threading.Event()

    def watch() -> None:
        while not finished.wait(every):
            report(_local_bytes(folder) - start)

    threading.Thread(target=watch, daemon=True).start()
    try:
        yield
    finally:
        finished.set()


def _local_bytes(path: Path) -> int:
    total = 0
    for folder, _, names in os.walk(path):
        for name in names:
            try:
                total += os.path.getsize(os.path.join(folder, name))
            except OSError:
                pass  # adb may be replacing it this very moment
    return total


_SMS_WORDS = {1: "Received", 2: "Sent"}
_CALL_WORDS = {1: "Incoming", 2: "Outgoing", 3: "Missed", 5: "Rejected"}


def _when(ms) -> str:
    return time.strftime("%Y-%m-%d %H:%M:%S", time.localtime(ms / 1000)) if ms else ""


def _write_csv(path: Path, header, rows) -> None:
    """A copy a person can open in Excel; the JSON beside it is for the app."""
    with path.open("w", encoding="utf-8-sig", newline="") as fh:
        writer = csv.writer(fh)
        writer.writerow(header)
        writer.writerows(rows)
