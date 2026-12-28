"""CI-only smoke test of the actual Windows Avalonia Studio desktop lifecycle.

No autostart registration, screen saver selection, or settings writes.
Only launch processes owned by this test. The notification-area click itself
and startup at real logon remain manual Windows 11 acceptance checks.
"""
from pathlib import Path
import ctypes
from ctypes import wintypes as w
import os
import subprocess
import sys
import tempfile
import time

if sys.platform != "win32" or os.environ.get("GITHUB_ACTIONS") != "true":
    raise SystemExit("Run this smoke test only in the disposable Windows CI session.")

user = ctypes.WinDLL("user32", use_last_error=True)
callback = ctypes.WINFUNCTYPE(w.BOOL, w.HWND, w.LPARAM)
user.EnumWindows.argtypes = [callback, w.LPARAM]
user.EnumWindows.restype = w.BOOL
user.GetWindowThreadProcessId.argtypes = [w.HWND, ctypes.POINTER(w.DWORD)]
user.GetWindowThreadProcessId.restype = w.DWORD
user.GetWindowTextW.argtypes = [w.HWND, w.LPWSTR, ctypes.c_int]
user.GetWindowTextW.restype = ctypes.c_int
user.IsWindowVisible.argtypes = [w.HWND]
user.IsWindowVisible.restype = w.BOOL
user.PostMessageW.argtypes = [w.HWND, w.UINT, w.WPARAM, w.LPARAM]
user.PostMessageW.restype = w.BOOL

TITLE = "Matrix Screensaver Studio"


def main_windows(pid, visible):
    result = []
    @callback
    def collect(hwnd, _):
        owner = w.DWORD()
        user.GetWindowThreadProcessId(hwnd, ctypes.byref(owner))
        if owner.value == pid:
            title = ctypes.create_unicode_buffer(256)
            user.GetWindowTextW(hwnd, title, len(title))
            if title.value == TITLE and bool(user.IsWindowVisible(hwnd)) == visible:
                result.append(hwnd)
        return True
    user.EnumWindows(collect, 0)
    return result


def require(process, predicate, description, timeout=25):
    until = time.monotonic() + timeout
    while time.monotonic() < until:
        if process.poll() is not None:
            raise RuntimeError(f"Studio exited unexpectedly: {process.returncode}")
        value = predicate()
        if value:
            return value
        time.sleep(0.1)
    raise RuntimeError(description)


def main():
    studio = Path(sys.argv[1]).resolve(strict=True)
    saver = studio.with_name("wlmatrix.scr")
    with tempfile.TemporaryFile() as logs:
        process = subprocess.Popen([str(studio), "--background"], stdout=logs, stderr=logs)
        try:
            # The Avalonia native window may be created lazily, so do not insist
            # that a hidden HWND already exists. Allow startup, then /c must
            # reopen the same process, rather than launch a second Studio.
            time.sleep(4)
            if process.poll() is not None or main_windows(process.pid, True):
                raise RuntimeError("Background start did not remain a live, hidden Studio")
            subprocess.run([str(saver), "/c"], check=True, timeout=15)
            windows = require(process, lambda: main_windows(process.pid, True),
                              "Native /c did not reveal the existing hidden Studio")
            print("Actual Studio started in background and native /c reopened the same instance", flush=True)
            if not user.PostMessageW(windows[0], 0x0010, 0, 0):  # WM_CLOSE
                raise ctypes.WinError(ctypes.get_last_error())
            require(process, lambda: not main_windows(process.pid, True),
                    "Closing Studio did not hide it to tray")
            subprocess.run([str(studio)], check=True, timeout=15)
            windows = require(process, lambda: main_windows(process.pid, True),
                              "Second Studio launch did not reopen first instance")
            print("Close-to-tray and existing-instance restore verified", flush=True)
            if not user.PostMessageW(windows[0], 0x0112, 0xF020, 0):  # WM_SYSCOMMAND / SC_MINIMIZE
                raise ctypes.WinError(ctypes.get_last_error())
            require(process, lambda: not main_windows(process.pid, True),
                    "Minimizing Studio did not hide it to tray")
            subprocess.run([str(studio)], check=True, timeout=15)
            require(process, lambda: main_windows(process.pid, True),
                    "Minimized Studio did not reopen")
            print("Minimize-to-tray and existing-instance restore verified", flush=True)
        finally:
            if process.poll() is None:
                process.kill()
                process.wait(timeout=10)
            logs.seek(0)
            output = logs.read().decode("utf-8", errors="replace")
            if output:
                print(output[-8000:])


if __name__ == "__main__":
    main()
