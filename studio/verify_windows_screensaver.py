"""Windows-only CI smoke test of the actual .scr protocol, without registration.

Create a disposable thumbnail host, exercise /p and resize/close lifecycle.
A temporary probe executable verifies /c routes only to the packaged sibling.
No control-panel invocation, policy or registry changes.
"""
from pathlib import Path
import ctypes
from ctypes import wintypes as w
import shutil
import subprocess
import sys
import tempfile
import time

if sys.platform != "win32":
    raise SystemExit("Windows required")

user = ctypes.WinDLL("user32", use_last_error=True)

def api(name, restype, *args):
    f = getattr(user, name)
    f.restype = restype
    f.argtypes = args
    return f

create_window = api("CreateWindowExW", w.HWND, w.DWORD, w.LPCWSTR, w.LPCWSTR,
                    w.DWORD, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
                    w.HWND, w.HMENU, w.HINSTANCE, w.LPVOID)
destroy_window = api("DestroyWindow", w.BOOL, w.HWND)
find_child = api("FindWindowExW", w.HWND, w.HWND, w.HWND, w.LPCWSTR, w.LPCWSTR)
client_rect = api("GetClientRect", w.BOOL, w.HWND, ctypes.POINTER(w.RECT))
set_pos = api("SetWindowPos", w.BOOL, w.HWND, w.HWND, ctypes.c_int, ctypes.c_int,
              ctypes.c_int, ctypes.c_int, w.UINT)
peek = api("PeekMessageW", w.BOOL, ctypes.POINTER(w.MSG), w.HWND, w.UINT, w.UINT, w.UINT)
translate = api("TranslateMessage", w.BOOL, ctypes.POINTER(w.MSG))
dispatch = api("DispatchMessageW", ctypes.c_ssize_t, ctypes.POINTER(w.MSG))
api("SetProcessDPIAware", w.BOOL)()


def pump():
    msg = w.MSG()
    while peek(ctypes.byref(msg), None, 0, 0, 1):
        translate(ctypes.byref(msg))
        dispatch(ctypes.byref(msg))


def require(predicate, description, timeout=15):
    until = time.monotonic() + timeout
    while time.monotonic() < until:
        pump()
        if predicate():
            return
        time.sleep(0.03)
    raise RuntimeError(description)


def size(hwnd):
    rect = w.RECT()
    if not hwnd or not client_rect(hwnd, ctypes.byref(rect)):
        return None
    return (rect.right - rect.left, rect.bottom - rect.top)


def test_preview(saver):
    # A borderless, non-activating top-level STATIC is enough to host the real
    # winit child. It is not a full screen window, nor does it register a saver.
    parent = create_window(0x08000000, "STATIC", "wlmatrix CI preview host",
                           0x80000000 | 0x10000000, 50, 50, 320, 180,
                           None, None, None, None)
    if not parent:
        raise ctypes.WinError(ctypes.get_last_error())
    process = None
    try:
        # Decimal parent handle, exactly as Windows supplies it.
        process = subprocess.Popen([str(saver), "/p", str(parent)])
        child = lambda: find_child(parent, None, None, None)
        require(lambda: size(child()) == (320, 180) and process.poll() is None,
                "No correctly sized embedded preview child")
        print("Native /p child created at 320x180", flush=True)

        # SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
        if not set_pos(parent, None, 0, 0, 400, 240, 0x0002 | 0x0004 | 0x0010):
            raise ctypes.WinError(ctypes.get_last_error())
        require(lambda: size(child()) == (400, 240) and process.poll() is None,
                "Preview did not follow parent resize")
        print("Native preview resized to 400x240", flush=True)

        if not destroy_window(parent):
            raise ctypes.WinError(ctypes.get_last_error())
        parent = None
        require(lambda: process.poll() is not None, "Preview orphan after parent destruction")
        if process.returncode:
            raise RuntimeError(f"Preview exited with {process.returncode}")
        print("Native preview exited cleanly after parent destruction", flush=True)
    finally:
        if process is not None and process.poll() is None:
            process.kill()
            process.wait(timeout=5)
        if parent:
            destroy_window(parent)


def test_configure(saver):
    # A tiny marker-writing sibling records actual invocation without launching
    # Studio on the runner. Spaces in the package path are intentional.
    with tempfile.TemporaryDirectory(prefix="matrix native ") as tmp:
        package = Path(tmp) / "Matrix Studio"
        package.mkdir()
        isolated = package / "wlmatrix.scr"
        shutil.copyfile(saver, isolated)
        probe = package / "probe.rs"
        probe.write_text(
            '#![windows_subsystem = "windows"]\n'
            'fn main() { std::fs::write("configure-probe.txt", b"studio invoked").unwrap(); }\n',
            encoding="utf-8")
        subprocess.run(["rustc", "--edition=2021", "-D", "warnings", str(probe),
                        "-o", str(package / "MatrixStudio.Desktop.exe")],
                       check=True, timeout=45)
        marker = package / "configure-probe.txt"
        for flags in (["/c"], ["/C:0"], []):
            marker.unlink(missing_ok=True)
            result = subprocess.run([str(isolated), *flags], cwd=tmp, timeout=15)
            if result.returncode:
                raise RuntimeError(f"Configure {flags} exited {result.returncode}")
            require(lambda: marker.is_file() and marker.read_bytes() == b"studio invoked",
                    f"Configure {flags} did not launch its sibling Studio")
        print("Native /c and bare .scr launched packaged Studio probe", flush=True)


def test_fullscreen_exclusion(saver):
    # Hold the real session-local object from a different process. Neither
    # native /s nor the manual CLI path should open a competing fullscreen.
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create_mutex = kernel.CreateMutexW
    create_mutex.restype = w.HANDLE
    create_mutex.argtypes = [w.LPVOID, w.BOOL, w.LPCWSTR]
    close_handle = kernel.CloseHandle
    close_handle.restype = w.BOOL
    close_handle.argtypes = [w.HANDLE]
    ctypes.set_last_error(0)
    guard = create_mutex(None, False, r"Local\MatrixScreensaverStudio.Renderer.v1")
    error = ctypes.get_last_error()
    if not guard:
        raise ctypes.WinError(error)
    try:
        if error == 183:
            raise RuntimeError("Unexpected pre-existing fullscreen guard on CI")
        with tempfile.TemporaryDirectory(prefix="matrix fullscreen ") as tmp:
            config = Path(tmp) / "config.toml"
            config.write_text('monitors = "all"\n', encoding="utf-8")
            for args in ([str(saver), "/s"],
                         [str(saver.with_suffix(".exe")), "--config", str(config)]):
                result = subprocess.run(args, timeout=15)
                if result.returncode != 75:
                    raise RuntimeError(f"Fullscreen guard returned {result.returncode}, expected 75")
        print("Native /s and manual fullscreen start share exit-75 exclusion", flush=True)
        # Thumbnail and headless live preview still work during an active
        # fullscreen guard; neither owns nor releases somebody else's guard.
        test_preview(saver)
        from verify_preview_stream import verify
        verify(saver.with_suffix(".exe"))
        print("Independent thumbnail and live preview verified while fullscreen guard held", flush=True)
    finally:
        close_handle(guard)


def main():
    saver = Path(sys.argv[1]).resolve(strict=True)
    if saver.suffix.lower() != ".scr":
        raise ValueError("Expected the packaged .scr executable")
    for args in (["/p"], ["/p:0"], ["/p", "nonsense"]):
        result = subprocess.run([str(saver), *args], timeout=10)
        if result.returncode == 0:
            raise RuntimeError(f"Malformed preview mode was accepted: {args}")
    print("Malformed native preview switches rejected", flush=True)
    test_configure(saver)
    test_fullscreen_exclusion(saver)


if __name__ == "__main__":
    main()
