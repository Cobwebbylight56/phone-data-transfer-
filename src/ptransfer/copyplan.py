"""Working out the fewest adb calls that copy exactly the right files.

adb is fast when given a whole folder and slow when called once per file, but a
whole-folder copy takes everything inside it: folders the user excluded, and
files that already came across last time. So a folder is copied whole only when
every file under it is wanted, and everything else goes in batches of files.

Two adb rules shape the callers:

* copying folder ``X`` to a destination that already exists puts it *inside*
  that destination. The destination must therefore be X's parent, or the result
  is ``DCIM/DCIM``;
* a folder copy gives up at the first file it cannot read and abandons the
  rest, while a batch of files carries on past a bad one. So whatever a folder
  copy left behind is retried as a batch.
"""

from __future__ import annotations

import posixpath
from collections import Counter
from dataclasses import dataclass, field
from typing import Iterable, Iterator

# Windows refuses a command line over 32,767 characters.
MAX_COMMAND_CHARS = 20_000


@dataclass
class CopyPlan:
    folders: list[str] = field(default_factory=list)
    # parent folder ("" is the top) -> files directly inside it
    loose: dict[str, list[str]] = field(default_factory=dict)


def _ancestors(rel: str) -> Iterator[str]:
    parent = posixpath.dirname(rel)
    while parent:
        yield parent
        parent = posixpath.dirname(parent)


def plan_copy(everything: Iterable[str], wanted: Iterable[str]) -> CopyPlan:
    """Split ``wanted`` (relative paths) into whole folders and loose files."""
    wanted = sorted(set(wanted))
    total: Counter[str] = Counter()
    want: Counter[str] = Counter()
    for rel in set(everything) | set(wanted):
        total.update(_ancestors(rel))
    for rel in wanted:
        want.update(_ancestors(rel))

    plan = CopyPlan()
    folders: set[str] = set()
    for rel in wanted:
        whole = [d for d in _ancestors(rel) if want[d] == total[d]]
        if whole:
            folders.add(whole[-1])  # ancestors run upwards, so this is the topmost
        else:
            plan.loose.setdefault(posixpath.dirname(rel), []).append(rel)
    plan.folders = sorted(folders)
    return plan


def loose_plan(wanted: Iterable[str]) -> CopyPlan:
    """Every file on its own, for retrying what a folder copy abandoned."""
    plan = CopyPlan()
    for rel in sorted(set(wanted)):
        plan.loose.setdefault(posixpath.dirname(rel), []).append(rel)
    return plan


def batches(paths: Iterable[str], max_chars: int = MAX_COMMAND_CHARS) -> Iterator[list[str]]:
    batch: list[str] = []
    size = 0
    for path in paths:
        if batch and size + len(path) + 3 > max_chars:
            yield batch
            batch, size = [], 0
        batch.append(path)
        size += len(path) + 3
    if batch:
        yield batch


def under(folder: str, rels: Iterable[str]) -> list[str]:
    prefix = folder + "/"
    return [r for r in rels if r.startswith(prefix)]
