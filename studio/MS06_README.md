# Installer and release engineering

This installer manages the renderer, the idle daemon, and Studio in the
current desktop user's home. It supports Linux x64 and arm64; the integrated
idle service targets GNOME on Wayland (Mutter). It is **not** a screen locker.

## Source build

From the repository root, with Cargo/Rust and .NET 10 SDK installed:

```bash
bash install.sh
```

This invokes `python3 studio/MS06_setup.py install --from-source --renderer-dir .`.
It builds the renderer in `target/ms06`, publishes Studio self-contained, and
installs the resulting release. Existing MS06 installations are updated.
Use `--adopt-legacy` only when intentionally migrating a recognized pre-MS06
installation. Unknown, changed or foreign installation files and custom
systemd drop-ins are rejected, not overwritten.

## Binary release

From an extracted archive, after verifying the published archive checksum:

```bash
python3 MS06_setup.py install
```

No compiler or separately installed .NET runtime is required. Native Linux
dependencies and Python 3, systemctl, gdbus and flock are required. No sudo.

The installer builds or validates the complete payload before changing the
service. Both app binaries are published together through a versioned
`~/.local/share/matrix-studio/current` link. The installer stores SHA-256
hashes and an installation receipt. A checksum detects accidental corruption,
not authenticity; only download releases from trusted sources.

## Options and updates

Quit Studio completely, including its tray process, and stop any fullscreen
preview before installing or uninstalling.

```bash
python3 studio/MS06_setup.py status
bash install.sh --service on --studio-autostart off
```

The `--service on|off|preserve` option controls both runtime and service
activation on login when given explicitly. With `preserve`, existing runtime
state and login activation are preserved independently. A failed service is
treated as not running. Fresh installations start and enable the idle
service. The `--studio-autostart on|off|preserve` option independently
controls Studio at login; fresh installs default to off.

If the systemd user environment has no WAYLAND_DISPLAY, from a GNOME Wayland
terminal run `systemctl --user import-environment WAYLAND_DISPLAY` and retry.

If adopting a recognized old installation, the old unit content is retained
and its managed installation files are backed up in
`~/.local/share/matrix-studio/backups/legacy-…`. Unknown files are not changed.
On an ordinary error the installer attempts to restore the previous
installation and service state. A forced shutdown is not an atomic
transaction; check the error messages and retained backups before retrying.

## Uninstall

From a source checkout:

```bash
python3 studio/MS06_setup.py uninstall
```

Or from an extracted binary archive:

```bash
python3 MS06_setup.py uninstall
```

The managed user service is stopped and disabled. Verified MS06 launchers,
desktop entries, daemon and release directories are removed. Personal
configurations, profiles, preferences, backup files, old legacy releases and
lock/cache files remain. The installer intentionally has no destructive purge
option.

## Maintainer release build

```bash
python3 -m unittest discover -s studio -p 'test_*.py' -v
python3 studio/MS06_setup.py build-bundle --renderer-dir . \
  --output MatrixStudio-linux-x64.tar.gz
sha256sum MatrixStudio-linux-x64.tar.gz > SHA256SUMS
```

Build natively on each target architecture. The initial workflow builds x64.
The installer tests use a temporary home and simulated systemd; live GNOME,
multi-monitor, tray, preview, installation and uninstall tests are required
before marking a release production-ready. Review redistributed dependency
licenses and notices as part of release acceptance.

### Third-party attribution

Each newly built binary bundle includes `payload/credits/THIRD_PARTY_NOTICES.md`,
`payload/credits/third-party-licenses/inventory.json` and the original license
and notice documents collected from the resolved Cargo dependency graph and
published .NET dependencies. The inventory includes conservative additional
build dependencies and marks missing evidence for manual review. GitHub Actions
also exposes the notice and JSON inventory next to the binary archive.
Review all reported gaps and the applicable redistribution requirements before
publishing a release; automated collection is not a license compliance approval.

The first release is built with Rust 1.101.0 and .NET SDK 10.0.405. Version-specific upstream evidence is checked into `license-evidence/` with exact Git blob hashes and provenance, and copied only for matching versions. When updating dependencies or toolchains, review the new inventory and update that evidence before releasing. The MPL-covered registry source archive is included unchanged under its own license. A successful CI release candidate requires no unresolved inventory flags; this is a technical evidence check, not a legal certification.
