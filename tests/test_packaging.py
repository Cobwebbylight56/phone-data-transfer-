"""The release is built from two bare scripts - check they start as scripts.

PyInstaller hands each entry file to Python with no parent package. Every other
test imports them as modules, which is how a release that crashed on launch got
published with a green suite.
"""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[1]


def run_script(script: str, *args: str) -> subprocess.CompletedProcess:
    env = {
        **os.environ,
        "PYTHONPATH": str(ROOT / "src"),
        "QT_QPA_PLATFORM": "offscreen",
        # Stand-ins: this is about the program starting, not about the tools.
        "PTRANSFER_ADB": sys.executable,
        "PTRANSFER_FASTBOOT": sys.executable,
        "PTRANSFER_SCRCPY": sys.executable,
    }
    return subprocess.run(
        [sys.executable, str(ROOT / script), *args],
        capture_output=True, text=True, env=env, cwd=ROOT, timeout=60,
    )


def test_cli_entry_file_runs_as_a_plain_script():
    result = run_script("src/ptransfer/cli.py", "--version")
    assert result.returncode == 0, result.stderr
    assert result.stdout.startswith("ptransfer ")


def test_gui_entry_file_runs_as_a_plain_script():
    pytest.importorskip("PySide6.QtWidgets", exc_type=ImportError)
    result = run_script("src/ptransfer_gui/app.py", "--self-test")
    assert result.returncode == 0, result.stderr
