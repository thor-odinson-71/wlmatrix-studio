#!/usr/bin/env python3
"""Matrix Screensaver Studio MS06: user-local source build and release lifecycle."""
from __future__ import annotations

import argparse
from contextlib import contextmanager
from dataclasses import dataclass
import fcntl
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import shlex
import shutil
import stat
import subprocess
import sys
import tarfile
import tempfile
import uuid

ROOT = Path(__file__).resolve().parent
UNIT = "wl-screensaver.service"
MARKER = "X-MatrixStudio-Managed=true"
LAUNCHER = "# MatrixStudio-managed-launcher-v1"
SCHEMA = 1
OLD_DAEMON = "4425c52fe8d55ab1c8234aeb510a8801c909a45ed6b73a70a539434049b3ea58"
NEW_DAEMON = "b9dd0d4b999677c3e9ffb7264dbb865fdc64f1ffcfa9559502cb1e82892a47b3"
OLD_UNIT = "e7ae610b4ce20c8bf8958b9c51aecbd910757594e18cae8e7e6279ea34031e8a"
UNIT_BYTES = b"""[Unit]
Description=Wayland-native screensaver (wlmatrix via Mutter idle detection)
After=graphical-session.target
PartOf=graphical-session.target

[Service]
Type=simple
ExecStart=%h/.local/bin/wl-screensaver
Restart=on-failure

[Install]
WantedBy=graphical-session.target
"""

class SetupError(Exception):
    pass

def require(condition, message):
    if not condition:
        raise SetupError(message)

def sha(path):
    digest = hashlib.sha256()
    with Path(path).open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()

def content_hash(data):
    return hashlib.sha256(data).hexdigest()

def present(p):
    return p.exists() or p.is_symlink()

def regular(p):
    return p.is_file() and not p.is_symlink()

def xdg(name, default):
    path = Path(os.environ.get(name, ""))
    return path if path.is_absolute() else default

@dataclass(frozen=True)
class Paths:
    home: Path
    config: Path
    share: Path

    @classmethod
    def user(cls):
        home = Path.home()
        return cls(home, xdg("XDG_CONFIG_HOME", home / ".config"),
                   xdg("XDG_DATA_HOME", home / ".local/share"))

    @property
    def bin(self): return self.home / ".local/bin"
    @property
    def data(self): return self.home / ".local/share/matrix-studio"
    @property
    def releases(self): return self.data / "releases"
    @property
    def current(self): return self.data / "current"
    @property
    def renderer(self): return self.bin / "wlmatrix"
    @property
    def daemon(self): return self.bin / "wl-screensaver"
    @property
    def launcher(self): return self.bin / "matrix-studio"
    @property
    def unit(self): return self.config / "systemd/user" / UNIT
    @property
    def menu(self): return self.share / "applications/matrix-studio.desktop"
    @property
    def auto(self): return self.config / "autostart/matrix-studio.desktop"
    @property
    def config_file(self): return self.config / "wlmatrix/config.toml"
    @property
    def studio_lock(self): return self.home / ".cache/matrix-studio/session/studio.lock"
    @property
    def renderer_lock(self): return self.home / ".cache/wlmatrix/renderer.lock"
    @property
    def receipt(self): return self.data / "ms06-installation.json"

def run(args, *, check=True, capture=False, timeout=None):
    try:
        p = subprocess.run([str(x) for x in args], check=False, text=True,
                           capture_output=capture, timeout=timeout)
    except (OSError, subprocess.TimeoutExpired) as e:
        raise SetupError(f"Command failed: {args[0]}: {e}") from e
    if check and p.returncode:
        error = (p.stderr or p.stdout or "").strip() if capture else ""
        raise SetupError(f"Command failed ({p.returncode}): {shlex.join(map(str,args))}\n{error}")
    return p

def systemctl(*args, check=True, capture=False):
    return run(["systemctl", "--user", "--no-pager", "--no-ask-password", *args],
               check=check, capture=capture, timeout=30)

@dataclass(frozen=True)
class ServiceState:
    load: str
    active: str
    enabled: str
    fragment: str
    dropins: str

    @property
    def missing(self): return self.load == "not-found"
    @property
    def running(self): return self.active == "active"

def read_service():
    p = systemctl("show", "--property=LoadState,ActiveState,UnitFileState,FragmentPath,DropInPaths",
                  UNIT, check=False, capture=True)
    values = dict(line.split("=", 1) for line in p.stdout.splitlines() if "=" in line)
    require(values.get("LoadState") in {"loaded", "not-found"} and
            values.get("ActiveState") in {"active", "inactive", "failed"},
            "User systemd unavailable, unit masked, or service transitioning. " + p.stderr.strip())
    if p.returncode:
        require(values["LoadState"] == "not-found", "Cannot read service status: " + p.stderr.strip())
    result = ServiceState(values["LoadState"], values["ActiveState"],
                          values.get("UnitFileState", ""), values.get("FragmentPath", ""),
                          values.get("DropInPaths", ""))
    require(result.missing or result.enabled in {"enabled", "disabled"},
            "Unsupported unit activation state; resolve it manually first: " + result.enabled)
    require(not result.dropins, "Custom systemd drop-ins detected; setup will not change this unit.")
    return result

def safe_exec_value(path):
    s = str(path)
    require(path.is_absolute() and not any(ord(c) < 32 or ord(c) == 127 or c in '"\\$`%' for c in s),
            "Unsupported characters in desktop entry path.")
    return '"' + s + '"'

def desktop_files(p):
    value = safe_exec_value(p.launcher)
    icon = str(p.current / "matrix-studio.png")
    require("\n" not in icon and "\r" not in icon, "Invalid icon path.")
    base = "[Desktop Entry]\nType=Application\nName=Matrix Screensaver Studio\n"
    menu = base + f"Exec={value}\nIcon={icon}\nTerminal=false\nCategories=Settings;Utility;\nStartupNotify=false\n{MARKER}\n"
    auto = base + f"Exec={value} --background\nTerminal=false\nX-GNOME-Autostart-enabled=true\n{MARKER}\n"
    launcher = "#!/bin/bash\n" + LAUNCHER + "\nexec " + shlex.quote(str(p.current / "MatrixStudio.Desktop")) + ' "$@"\n'
    return menu.encode(), auto.encode(), launcher.encode()

def legacy_launcher(data, p):
    # Old MS05.3 launcher called the absolute dotnet path and the same current DLL.
    try:
        lines = data.decode().splitlines()
        words = shlex.split(lines[2])
    except (UnicodeError, IndexError, ValueError):
        return False
    return (len(lines) == 3 and lines[:2] == ["#!/bin/bash", LAUNCHER]
            and len(words) == 4 and words[0] == "exec"
            and Path(words[1]).is_absolute() and Path(words[1]).name == "dotnet"
            and words[2] == str(p.current / "MatrixStudio.Desktop.dll")
            and words[3] == "$@" and lines[2] == "exec " + shlex.quote(words[1]) + " " +
            shlex.quote(words[2]) + ' "$@"')

def exact_or_absent(p, expected):
    require(not present(p) or (regular(p) and p.read_bytes() == expected),
            f"Unknown or modified file; not overwritten: {p}")

def check_directories(p):
    for directory in (p.data, p.releases):
        require(not present(directory) or (directory.is_dir() and not directory.is_symlink()),
                f"Unsafe application directory: {directory}")

def current_release(p):
    if not present(p.current):
        return None
    require(p.current.is_symlink(), f"Not a managed symlink: {p.current}")
    candidate = p.current.resolve()
    require(candidate.parent == p.releases.resolve() and candidate.is_dir() and
            not (p.releases / candidate.name).is_symlink(), "Invalid current release link.")
    return candidate

def validate_receipt(p):
    if not present(p.receipt):
        return None
    require(regular(p.receipt), f"Invalid installation receipt: {p.receipt}")
    data = json.loads(p.receipt.read_text(encoding="utf-8"))
    require(isinstance(data, dict) and data.get("schema") == SCHEMA and
            data.get("paths") == [str(x) for x in (p.bin, p.unit, p.menu, p.auto, p.data)],
            "Invalid installation receipt or XDG paths changed; use original environment.")
    release = current_release(p)
    require(release is not None and release.name == data.get("release") and
            re.fullmatch(r"ms06-[0-9a-f]{32}", release.name) is not None,
            "Installation receipt does not match the current release.")
    require(regular(release / "manifest.json") and sha(release / "manifest.json") == data.get("manifest"),
            "Current release manifest changed.")
    verify_payload(release)
    return data

def verify_legacy_renderer(p):
    require(p.renderer.is_file() and os.access(p.renderer, os.X_OK), "Legacy renderer missing or broken.")
    result = run([p.renderer, "--version"], capture=True, timeout=8)
    require(re.fullmatch(r"wlmatrix 0\.8\.0(?:\+ms01|\+ms04)?", result.stdout.strip()),
            "Unknown legacy renderer. Not replacing it.")

def preflight(p, state, *, adopt=False, managed_only=False):
    check_directories(p)
    receipt = validate_receipt(p)
    if managed_only: require(receipt is not None, "No MS06-managed installation found.")
    menu, auto, launcher = desktop_files(p)
    exact_or_absent(p.menu, menu)
    exact_or_absent(p.auto, auto)
    release = current_release(p)
    if state.fragment:
        require(Path(state.fragment).resolve() == p.unit.resolve(),
                "The loaded unit comes from another installation: " + state.fragment)
    require(not state.missing or not state.fragment, "Inconsistent unit status.")
    if state.missing and present(p.unit):
        raise SetupError("Unit file exists but systemd has not loaded it. Run systemctl --user daemon-reload first.")
    if not state.missing:
        require(present(p.unit), "Loaded unit has no matching user-local file.")
    if present(p.unit):
        require(regular(p.unit) and sha(p.unit) in {OLD_UNIT, content_hash(UNIT_BYTES)},
                f"Unknown or modified service unit: {p.unit}")
    if present(p.daemon):
        require(regular(p.daemon) and sha(p.daemon) in {OLD_DAEMON, NEW_DAEMON},
                f"Unknown or modified daemon: {p.daemon}")
    if receipt is not None:
        require(p.renderer.is_symlink() and os.readlink(p.renderer) == str(p.current / "wlmatrix"),
                "Renderer launcher changed.")
        require(regular(p.launcher) and p.launcher.read_bytes() == launcher, "Studio launcher changed.")
        require(regular(p.daemon) and sha(p.daemon) == NEW_DAEMON and regular(p.unit) and
                sha(p.unit) == receipt.get("unit_sha256") and regular(p.menu),
                "A managed component is missing or changed.")
        return receipt
    legacy = any(present(x) for x in (p.renderer, p.daemon, p.launcher, p.unit, p.current, p.menu, p.auto))
    if legacy:
        require(adopt, "Existing installation found. Use --adopt-legacy to migrate a known MS05 installation.")
        if release is not None:
            require(release.name.startswith("ms053-") and regular(release / "MatrixStudio.Desktop.dll") and
                    regular(release / "credits/LICENSE.wlmatrix"), "Unknown legacy Studio release.")
        if present(p.launcher):
            require(regular(p.launcher) and legacy_launcher(p.launcher.read_bytes(), p),
                    "Unknown legacy Studio launcher.")
        if present(p.renderer):
            verify_legacy_renderer(p)
    return None

@contextmanager
def lock(path, failure):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd = os.open(path, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    try:
        require(stat.S_ISREG(os.fstat(fd).st_mode), f"Invalid lock file: {path}")
        try:
            fcntl.flock(fd, fcntl.LOCK_EX | fcntl.LOCK_NB)
        except BlockingIOError:
            raise SetupError(failure)
        yield
    finally:
        os.close(fd)

def atomic_file(path, data, mode=0o644):
    path.parent.mkdir(parents=True, exist_ok=True)
    fd, name = tempfile.mkstemp(dir=path.parent, prefix=".ms06-")
    try:
        with os.fdopen(fd, "wb") as stream:
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.chmod(name, mode)
        os.replace(name, path)
    finally:
        Path(name).unlink(missing_ok=True)

def atomic_link(path, target):
    path.parent.mkdir(parents=True, exist_ok=True)
    tmp = path.parent / (".ms06-link-" + uuid.uuid4().hex)
    try:
        tmp.symlink_to(target)
        os.replace(tmp, path)
    finally:
        tmp.unlink(missing_ok=True)

class Transaction:
    """Snapshot only exact installation paths, never preferences or profile directories."""
    def __init__(self, paths):
        self.before = {}
        self.changed = []
        self.after = {}
        for p in paths:
            if p.is_symlink():
                self.before[p] = ("link", os.readlink(p), None)
            elif p.exists():
                require(regular(p), f"Not a regular file: {p}")
                self.before[p] = ("file", p.read_bytes(), stat.S_IMODE(p.stat().st_mode))
            else:
                self.before[p] = ("absent", None, None)

    def verify(self, path, snapshot=None):
        kind, data, _ = (self.before if snapshot is None else snapshot)[path]
        equal = (not present(path) if kind == "absent" else
                 path.is_symlink() and os.readlink(path) == data if kind == "link" else
                 regular(path) and path.read_bytes() == data)
        require(equal, f"Path changed during installation: {path}")

    def file(self, path, data, mode=0o644):
        self.verify(path)
        atomic_file(path, data, mode)
        self.changed.append(path)
        self.after[path] = ("file", data, mode)

    def link(self, path, target):
        self.verify(path)
        atomic_link(path, target)
        self.changed.append(path)
        self.after[path] = ("link", str(target), None)

    def delete(self, path):
        self.verify(path)
        if present(path):
            path.unlink()
            self.changed.append(path)
            self.after[path] = ("absent", None, None)

    def rollback(self):
        for p in reversed(self.changed):
            kind, data, mode = self.before[p]
            try:
                self.verify(p, self.after)
                if kind == "absent": p.unlink(missing_ok=True)
                elif kind == "file": atomic_file(p, data, mode)
                else: atomic_link(p, data)
            except (OSError, SetupError) as e:
                print(f"ROLLBACK ERROR for {p}: {e}", file=sys.stderr)

    def save_legacy(self, directory):
        # Durable backup for explicitly adopted MS05 files, including the previous
        # renderer if it was a regular binary. No existing data is deleted.
        directory.mkdir(mode=0o700, parents=True, exist_ok=False)
        index = {}
        for i, (path, (kind, data, mode)) in enumerate(self.before.items()):
            # A pre-existing real configuration is not part of the backup.
            if kind == "absent": continue
            entry = {"path": str(path), "kind": kind, "mode": mode}
            if kind == "file":
                name = str(i) + "-" + path.name
                atomic_file(directory / name, data, 0o600)
                entry["file"] = name
            else:
                entry["target"] = data
            index[str(i)] = entry
        atomic_file(directory / "index.json", json.dumps(index, indent=2).encode(), 0o600)

def rid():
    require(sys.platform.startswith("linux"), "Linux only.")
    arch = platform.machine().lower()
    require(arch in {"x86_64", "amd64", "aarch64", "arm64"}, "Unsupported CPU architecture.")
    return "linux-x64" if arch in {"x86_64", "amd64"} else "linux-arm64"

def payload_files(path):
    result = {}
    for p in sorted(path.rglob("*")):
        require(not p.is_symlink(), f"Symlink not supported in release: {p}")
        if p.is_dir(): continue
        require(regular(p), f"Invalid release file: {p}")
        relative = p.relative_to(path).as_posix()
        if relative == "manifest.json": continue
        result[relative] = {"sha256": sha(p), "mode": stat.S_IMODE(p.stat().st_mode)}
    return result

def verify_payload(payload):
    require(payload.is_dir() and not payload.is_symlink() and regular(payload / "manifest.json"),
            "Missing release payload or manifest.")
    m = json.loads((payload / "manifest.json").read_text(encoding="utf-8"))
    require(isinstance(m, dict) and m.get("schema") == SCHEMA and m.get("rid") == rid(),
            "Invalid release manifest or architecture mismatch.")
    require(m.get("files") == payload_files(payload), "Release payload differs from its manifest.")
    for name in ("wlmatrix", "MatrixStudio.Desktop", "MatrixStudio.Desktop.dll", "matrix-studio.png",
                 "credits/LICENSE.wlmatrix", "credits/UPSTREAM_NOTICE.md", "install-data/wl-screensaver",
                 "install-data/config.toml"):
        require(regular(payload / name), "Required release file missing: " + name)
    require(sha(payload / "install-data/wl-screensaver") == NEW_DAEMON, "Unexpected daemon version.")
    for name in ("wlmatrix", "MatrixStudio.Desktop"):
        require(os.access(payload / name, os.X_OK), f"Missing executable permission: {name}")
    return m

def build_payload(root, renderer, payload):
    require(shutil.which("cargo") and shutil.which("dotnet"), "Source build needs Cargo and .NET 10 SDK.")
    project = root / "src/MatrixStudio.Desktop/MatrixStudio.Desktop.csproj"
    require(regular(project) and regular(renderer / "Cargo.toml"), "Source trees not found.")
    require(regular(root / "src/MatrixStudio.Core/StudioText.cs"),
            "Use the accepted MS05.4 Studio source tree.")
    daemon = root / "daemon/wl-screensaver"
    require(regular(daemon) and sha(daemon) == NEW_DAEMON, "MS05.2 daemon missing or modified.")
    print("Building renderer …", flush=True)
    target = renderer / "target" / "ms06"  # isolate from any live legacy binary
    run(["cargo", "build", "--release", "--locked", "--manifest-path", renderer / "Cargo.toml",
         "--target-dir", target])
    binary = target / "release/wlmatrix"
    version = run([binary, "--version"], capture=True, timeout=10).stdout.strip()
    require(version == "wlmatrix 0.8.0+ms04", f"Expected MS04 renderer, got {version}.")
    print("Publishing self-contained Studio …", flush=True)
    payload.mkdir()
    run(["dotnet", "publish", project, "-c", "Release", "-r", rid(), "--self-contained", "true",
         "-o", payload])
    shutil.copy2(binary, payload / "wlmatrix")
    shutil.copytree(root / "credits", payload / "credits")
    shutil.copy2(root / "credits/matrix-studio.png", payload / "matrix-studio.png")
    (payload / "install-data").mkdir()
    shutil.copy2(daemon, payload / "install-data/wl-screensaver")
    shutil.copy2(renderer / "dist/config.toml", payload / "install-data/config.toml")
    # License evidence belongs inside the verified payload, not in a separate
    # untracked archive. Import only when building; binary install needs no SDK.
    from collect_licenses import collect
    try:
        collect(root, renderer, payload, rid())
    except Exception as e:
        raise SetupError(f"Third-party license inventory failed: {e}") from e
    manifest = {"schema": SCHEMA, "rid": rid(), "renderer_version": version, "files": payload_files(payload)}
    atomic_file(payload / "manifest.json", (json.dumps(manifest, indent=2) + "\n").encode())
    verify_payload(payload)

def check_runtime():
    require(os.geteuid() != 0, "Run this installer as the desktop user, not root/sudo.")
    rid()
    for executable in ("systemctl", "gdbus", "flock"):
        require(shutil.which(executable), f"Runtime dependency missing: {executable}.")

def waypoint(p, unit_data, start):
    if not start or unit_data != UNIT_BYTES:
        return
    env = systemctl("show-environment", capture=True).stdout.splitlines()
    require(any(line.startswith("WAYLAND_DISPLAY=") and line != "WAYLAND_DISPLAY=" for line in env),
            "WAYLAND_DISPLAY is missing in the user service environment. From your GNOME Wayland terminal run: "
            "systemctl --user import-environment WAYLAND_DISPLAY; then retry.")

def restore_service(old, tx):
    # The current service may have been enabled by a fresh install.
    try:
        now = read_service()
        if not now.missing and now.running: systemctl("stop", UNIT)
        if not now.missing and now.enabled == "enabled" and old.enabled != "enabled":
            systemctl("disable", UNIT)
    except Exception as e:
        print(f"Service rollback preparation: {e}", file=sys.stderr)
    tx.rollback()
    try:
        systemctl("daemon-reload")
        if not old.missing:
            now = read_service()
            if now.enabled != old.enabled:
                systemctl("enable" if old.enabled == "enabled" else "disable", UNIT)
            if old.running: systemctl("start", UNIT)
    except Exception as e:
        print(f"SERVICE ROLLBACK ERROR: {e}", file=sys.stderr)

def desired_state(choice, existing, default):
    return existing if choice == "preserve" and existing is not None else default if choice == "preserve" else choice == "on"

def receipt_bytes(p, release, unit_data):
    return (json.dumps({"schema": SCHEMA, "release": release.name,
                        "manifest": sha(release / "manifest.json"), "unit_sha256": content_hash(unit_data),
                        "paths": [str(x) for x in (p.bin,p.unit,p.menu,p.auto,p.data)]}, indent=2) + "\n").encode()

def install(p, payload, *, adopt, service, studio_auto):
    verify_payload(payload)
    check_directories(p)
    with lock(p.data / "ms06.lock", "Another installer is running."), lock(p.studio_lock, "Quit Studio completely (including tray) and retry."):
        old = read_service()
        previous = preflight(p, old, adopt=adopt)
        enabled = desired_state(service, None if old.missing else old.enabled == "enabled", True)
        start = desired_state(service, None if old.missing else old.running, True)
        menu, auto, launcher = desktop_files(p)
        autostart = desired_state(studio_auto, present(p.auto), False)
        # Keep the known original unit on upgrades, including its legacy display
        # setting. Fresh installs use the user manager's WAYLAND_DISPLAY.
        unit_data = p.unit.read_bytes() if regular(p.unit) else UNIT_BYTES
        waypoint(p, unit_data, start)
        require(not present(p.config_file) or p.config_file.is_file(),
                f"Invalid configuration path: {p.config_file}")
        owned = [p.renderer,p.daemon,p.launcher,p.unit,p.menu,p.auto,p.current,p.receipt]
        new_config = not present(p.config_file)
        tx = Transaction(owned + ([p.config_file] if new_config else []))
        release = p.releases / ("ms06-" + uuid.uuid4().hex)
        p.releases.mkdir(parents=True, exist_ok=True)
        changed_service = False
        try:
            shutil.copytree(payload, release)
            verify_payload(release)
            # Smoke-check native executable before changing paths or service state.
            result = run([release / "wlmatrix","--version"], capture=True, timeout=10)
            require(result.stdout.strip() == "wlmatrix 0.8.0+ms04","Unexpected renderer executable.")
            if previous is None and any(present(x) for x in owned[:-1]):
                backup = p.data / "backups" / ("legacy-" + uuid.uuid4().hex)
                tx.save_legacy(backup)
                print("Legacy installation backup:", backup)
            if old.running:
                changed_service = True
                systemctl("stop", UNIT)
            # After stopping the daemon, check for a still-running immediate render.
            with lock(p.renderer_lock, "Close the screensaver or fullscreen preview and retry."):
                if new_config:
                    tx.file(p.config_file,(release/"install-data/config.toml").read_bytes(),0o600)
                tx.file(p.daemon,(release/"install-data/wl-screensaver").read_bytes(),0o755)
                tx.file(p.unit,unit_data)
                tx.file(p.launcher,launcher,0o755)
                tx.file(p.menu,menu)
                if autostart: tx.file(p.auto,auto)
                else: tx.delete(p.auto)
                tx.link(p.renderer,str(p.current/"wlmatrix"))
                tx.link(p.current,str(release))
                tx.file(p.receipt,receipt_bytes(p,release,unit_data),0o600)
                changed_service = True
                systemctl("daemon-reload")
                now = read_service()
                if (now.enabled == "enabled") != enabled:
                    systemctl("enable" if enabled else "disable", UNIT)
                # Release renderer lock before starting the daemon.
            if start: systemctl("start",UNIT)
            final = read_service()
            require(final.running == start and (final.enabled == "enabled") == enabled,
                    "Service did not reach the requested state.")
        except BaseException:
            if changed_service: restore_service(old,tx)
            else: tx.rollback()
            # Avoid deleting a release still referenced after an incomplete rollback.
            if not (p.current.is_symlink() and p.current.resolve() == release):
                shutil.rmtree(release, ignore_errors=True)
            raise
        print("Installed:", release)
        print(f"Service: {'running' if start else 'stopped'}, login: {'enabled' if enabled else 'disabled'}; Studio login: {'enabled' if autostart else 'disabled'}.")
        print("Start Studio:", p.launcher)

def uninstall(p):
    require(present(p.receipt), "No MS06-managed installation to uninstall. Existing MS05 files are untouched.")
    check_directories(p)
    with lock(p.data/"ms06.lock","Another installer is running."), lock(p.studio_lock,"Quit Studio completely (including tray) and retry."):
        old = read_service()
        preflight(p, old, managed_only=True)
        tx = Transaction([p.renderer,p.daemon,p.launcher,p.unit,p.menu,p.auto,p.current,p.receipt])
        try:
            if old.running: systemctl("stop",UNIT)
            if old.enabled == "enabled": systemctl("disable",UNIT)
            with lock(p.renderer_lock,"Close the screensaver or fullscreen preview and retry."):
                for path in (p.auto,p.menu,p.launcher,p.renderer,p.daemon,p.unit,p.current,p.receipt):
                    tx.delete(path)
                systemctl("daemon-reload")
        except BaseException:
            restore_service(old,tx)
            raise
        # Only remove validated MS06 releases; leave MS05 releases/backups and any
        # altered directory for manual review. No recursive deletion of data root.
        for release in sorted(p.releases.iterdir()):
            if not re.fullmatch(r"ms06-[0-9a-f]{32}", release.name) or release.is_symlink() or not release.is_dir():
                continue
            try:
                verify_payload(release)
                shutil.rmtree(release)
            except (OSError, ValueError, SetupError) as e:
                print(f"Retained {release}: {e}",file=sys.stderr)
        print("MS06 uninstalled. Config, profiles, preferences and legacy backups retained:", p.config/"wlmatrix")

def status(p):
    check_directories(p)
    data = validate_receipt(p)
    print("MS06:", data["release"] if data else "not installed / legacy installation")
    for path in (p.renderer,p.launcher,p.daemon,p.unit):
        print(f"  {path}: {'present' if present(path) else 'missing'}")
    state = read_service()
    print(f"Service: {state.load}, {state.active}, {state.enabled or 'n/a'}")
    print("Studio login:", "enabled" if present(p.auto) else "disabled")
    print("Configuration:", p.config_file)

def bundle(root, renderer, output):
    require(not present(output), f"Output already exists: {output}")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="matrix-build-") as tmp:
        payload = Path(tmp)/"payload"
        build_payload(root,renderer,payload)
        fd,name = tempfile.mkstemp(dir=output.parent,prefix=".ms06-bundle-")
        os.close(fd)
        try:
            with tarfile.open(name,"w:gz") as archive:
                archive.add(ROOT/"MS06_setup.py",arcname="MS06_setup.py")
                archive.add(ROOT/"MS06_README.md",arcname="MS06_README.md")
                archive.add(payload,arcname="payload")
            require(not present(output),f"Output already exists: {output}")
            os.link(name,output)  # publish without overwriting an existing archive
        finally:
            Path(name).unlink(missing_ok=True)
    print("Release bundle:",output)
    print("SHA256:",sha(output))

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command",required=True)
    i = commands.add_parser("install",help="Install or update the user-local release.")
    i.add_argument("--from-source",action="store_true",help="Build the accepted source tree locally first.")
    i.add_argument("--renderer-dir",type=Path,default=ROOT/"wlmatrix-ms01")
    i.add_argument("--payload",type=Path,default=ROOT/"payload")
    i.add_argument("--adopt-legacy",action="store_true",help="Explicitly adopt a verified MS05 installation.")
    i.add_argument("--service",choices=["preserve","on","off"],default="preserve")
    i.add_argument("--studio-autostart",choices=["preserve","on","off"],default="preserve")
    b = commands.add_parser("build-bundle",help="Build a distributable self-contained release.")
    b.add_argument("--renderer-dir",type=Path,default=ROOT/"wlmatrix-ms01")
    b.add_argument("--output",type=Path,required=True)
    commands.add_parser("uninstall",help="Remove verified MS06 application files, not personal data.")
    commands.add_parser("status",help="Show installation and service state.")
    args = parser.parse_args()
    require(os.geteuid() != 0, "Do not run as root/sudo.")
    p = Paths.user()
    if args.command == "build-bundle":
        bundle(ROOT,args.renderer_dir.resolve(),args.output.resolve())
        return
    check_runtime()
    if args.command == "status": status(p)
    elif args.command == "uninstall": uninstall(p)
    else:
        opts = dict(adopt=args.adopt_legacy,service=args.service,studio_auto=args.studio_autostart)
        # Early validation avoids building for a conflicting existing installation.
        preflight(p,read_service(),adopt=args.adopt_legacy)
        if args.from_source:
            with tempfile.TemporaryDirectory(prefix="matrix-build-") as tmp:
                payload = Path(tmp)/"payload"
                build_payload(ROOT,args.renderer_dir.resolve(),payload)
                install(p,payload,**opts)
        else:
            install(p,args.payload.resolve(),**opts)

if __name__ == "__main__":
    try: main()
    except (SetupError,OSError,ValueError,KeyboardInterrupt) as e:
        print("Setup stopped:",e,file=sys.stderr)
        sys.exit(1)
