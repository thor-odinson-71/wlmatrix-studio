"""Exercise the actual candidate in a disposable Windows CI user session."""
import hashlib
import os
from pathlib import Path
import subprocess
import sys
import time
import winreg

if sys.platform != "win32" or os.environ.get("GITHUB_ACTIONS") != "true":
    raise SystemExit("CI-only: modifies this test user's installation and Run entry")

ROOT = Path(os.environ["LOCALAPPDATA"]) / "Programs" / "Matrix Screensaver Studio"
BACKUPS = Path(os.environ["LOCALAPPDATA"]) / "MatrixStudio" / "installer-backups"
CONFIG = Path(os.environ["APPDATA"]) / "wlmatrix"
LINK = Path(os.environ["APPDATA"]) / "Microsoft/Windows/Start Menu/Programs/Matrix Screensaver Studio.lnk"
ARP = r"Software\Microsoft\Windows\CurrentVersion\Uninstall\MatrixScreensaverStudio-windows-x64_is1"
RUN = r"Software\Microsoft\Windows\CurrentVersion\Run"
RUN_NAME = "MatrixScreensaverStudio"


def read(key, name):
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, key) as handle:
            return winreg.QueryValueEx(handle, name)
    except FileNotFoundError:
        return None


def write_run(value):
    with winreg.CreateKeyEx(winreg.HKEY_CURRENT_USER, RUN, 0, winreg.KEY_SET_VALUE) as key:
        if value is None:
            try:
                winreg.DeleteValue(key, RUN_NAME)
            except FileNotFoundError:
                pass
        else:
            winreg.SetValueEx(key, RUN_NAME, 0, value[1], value[0])


def verify_receipt(root):
    lines = (root / "payload-manifest.txt").read_text(encoding="ascii").splitlines()
    assert lines[0] == "MatrixStudio Windows receipt v1"
    assert len(lines) > 10
    for row in lines[1:]:
        digest, name = row.split("|", 1)
        with (root / name).open("rb") as f:
            assert hashlib.file_digest(f, "sha256").hexdigest() == digest, name


def execute(exe, label, expected_success=True):
    log = Path.cwd() / f"installer-{label}.log"
    result = subprocess.run([str(exe), "/VERYSILENT", "/SUPPRESSMSGBOXES",
                             "/NORESTART", f"/LOG={log}"], timeout=180)
    if log.exists():
        text = log.read_text(encoding="utf-8-sig", errors="replace")
        print(text[-3500:], flush=True)
    if expected_success:
        assert result.returncode == 0, (label, result.returncode)
    else:
        assert result.returncode != 0, (label, "unexpected success")


def wait_for(predicate, message):
    for _ in range(300):
        if predicate():
            return
        time.sleep(0.1)
    raise AssertionError(message)


def main():
    installer = Path(sys.argv[1]).resolve(strict=True)
    assert not ROOT.exists() and not LINK.exists() and read(ARP, "InstallLocation") is None
    original_run = read(RUN, RUN_NAME)
    assert original_run is None, "Refusing to overwrite an existing Run entry"
    CONFIG.mkdir(parents=True, exist_ok=True)
    config_sentinel = CONFIG / "ms094-ci-preserve.txt"
    assert not config_sentinel.exists()
    config_sentinel.write_text("personal settings must survive", encoding="utf-8")
    ROOT.mkdir(parents=True)
    foreign = ROOT / "foreign.txt"
    foreign.write_text("foreign", encoding="utf-8")
    try:
        execute(installer, "foreign-root", expected_success=False)
        assert foreign.read_text(encoding="utf-8") == "foreign"
        foreign.unlink()
        ROOT.rmdir()
        execute(installer, "install")
        verify_receipt(ROOT)
        assert LINK.is_file()
        assert Path(read(ARP, "InstallLocation")[0]) == ROOT
        assert read(RUN, RUN_NAME) is None
        assert (ROOT / "wlmatrix.scr").is_file()
        subprocess.run([str(ROOT / "wlmatrix.exe"), "--version"], check=True, timeout=15)
        assert subprocess.run([str(ROOT / "MatrixStudio.Desktop.exe"), "--installer-check-uninstall"],
                              timeout=15).returncode == 0
        print("Fresh per-user install, registered application, Start Menu and actual executables verified")

        # The installed Studio owns its activity mutex; setup must refuse an
        # active application without forcibly closing it.
        running = subprocess.Popen([str(ROOT / "MatrixStudio.Desktop.exe"), "--background"])
        try:
            time.sleep(4)
            assert running.poll() is None, "Installed Studio did not remain running"
            execute(installer, "running-studio", expected_success=False)
            assert running.poll() is None, "Setup stopped a running Studio"
            verify_receipt(ROOT)
            print("Running installed Studio prevented update without forced shutdown")
        finally:
            if running.poll() is None:
                running.kill()
                running.wait(timeout=10)

        # Refuse changes to owned files. No forced process or registry changes.
        owned = ROOT / "matrix-studio.ico"
        before = owned.read_bytes()
        owned.write_bytes(before + b"changed")
        execute(installer, "changed-file", expected_success=False)
        assert owned.read_bytes() == before + b"changed"
        owned.write_bytes(before)
        foreign.write_text("must survive update and removal", encoding="utf-8")
        execute(installer, "update")
        verify_receipt(ROOT)
        backups = list(BACKUPS.glob("*/payload-manifest.txt"))
        assert backups, "Missing update backup"
        verify_receipt(backups[-1].parent)
        assert foreign.read_text(encoding="utf-8") == "must survive update and removal"
        print("Modified-file refusal, reinstallation and verified retained backup passed")

        # Exact owned value is removable; foreign values are untouched.
        foreign_run = ("foreign-program.exe", winreg.REG_SZ)
        write_run(foreign_run)
        subprocess.run([str(ROOT / "MatrixStudio.Desktop.exe"), "--installer-remove-autostart"],
                       check=True, timeout=15)
        assert read(RUN, RUN_NAME) == foreign_run
        write_run((f'"{ROOT / "MatrixStudio.Desktop.exe"}" --background', winreg.REG_SZ))
        execute(ROOT / "unins000.exe", "uninstall")
        wait_for(lambda: read(ARP, "InstallLocation") is None and not (ROOT / "MatrixStudio.Desktop.exe").exists(),
                 "Uninstall did not finish")
        assert not LINK.exists()
        assert read(RUN, RUN_NAME) is None
        assert foreign.read_text(encoding="utf-8") == "must survive update and removal"
        assert config_sentinel.read_text(encoding="utf-8") == "personal settings must survive"
        assert backups[-1].is_file()
        print("Actual uninstall removed owned files, shortcut and opt-in Run entry; user files and backup retained")
    finally:
        write_run(original_run)
        config_sentinel.unlink(missing_ok=True)


if __name__ == "__main__":
    main()
