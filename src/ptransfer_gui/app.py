"""Desktop app entry point."""

from __future__ import annotations

import sys

from ptransfer.logging_setup import setup_logging

MISSING_QT = """
Phone Data Transfer needs PySide6 for its window, and it is not installed.

Install it with:

    python -m pip install PySide6

Or re-run install.bat, which does it for you.

You do not need it for the command line - 'ptransfer devices', 'ptransfer backup'
and 'ptransfer nokia --fix-bootloop' all work without a window.
"""


def run(argv: list[str] | None = None) -> int:
    argv = sys.argv if argv is None else argv
    setup_logging()
    try:
        from PySide6.QtWidgets import QApplication
    except ImportError:
        # Someone double-clicking a shortcut should get a sentence, not a
        # traceback about a module they have never heard of.
        print(MISSING_QT, file=sys.stderr)
        return 2

    # Absolute on purpose: PyInstaller runs this file as a bare script, where a
    # relative import has no package to be relative to.
    from ptransfer_gui.main_window import MainWindow

    app = QApplication.instance() or QApplication(argv)
    app.setApplicationName("Phone Data Transfer")
    app.setOrganizationName("PhoneDataTransfer")

    window = MainWindow()
    if "--self-test" in argv:
        return _self_test(window)
    window.show()
    return app.exec()


def _self_test(window) -> int:
    """Build the whole window, check the bundled tools, and exit.

    Run against the packaged .exe before a release is published. The unit tests
    import the package normally, so they cannot notice a build that dies on its
    first import. Exit codes: 0 fine, 3 a bundled tool is missing.
    """
    from ptransfer.platform_tools import find_scrcpy

    tools = window.manager.tools
    missing = [
        name
        for name, path in (("adb", tools.adb), ("fastboot", tools.fastboot), ("scrcpy", find_scrcpy()))
        if not path
    ]
    window.close()
    if missing:
        print("missing: " + ", ".join(missing), file=sys.stderr)
        return 3
    return 0


def main() -> int:  # console/gui script entry point
    return run()


if __name__ == "__main__":  # pragma: no cover
    raise SystemExit(run())
