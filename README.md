# wlmatrix-studio

**Matrix rain for every monitor, with a graphical configuration studio.**

[Deutsch](README.de.md) · [Español](README.es.md) · [Original wlmatrix](https://github.com/AsafSaar/wlmatrix)

wlmatrix-studio extends Asaf Saar's CPU-rendered wlmatrix screensaver with
multi-monitor rendering and an independent .NET / Avalonia desktop application.
The integrated Linux desktop experience is intended for GNOME on Wayland
with Mutter idle detection. It is a visual screensaver, **not a screen locker**.

## Features

- Matrix rain on all detected monitors, or only the active monitor.
- Built-in palettes, custom colors, character sets, font files, depth and bloom.
- Image and text masks (Operator View).
- Live preview with the real renderer and a separate fullscreen preview.
- Saved profiles, a desktop launcher, optional tray icon and optional Studio autostart.
- Independent controls for the user idle service and its login activation.
- German, English and Spanish UI. Changes to the Studio language take effect after a full restart.

## Windows 11 x64 (development status)

The development branch contains native Windows rendering, Studio and an unsigned
per-user installer. The common CI workflow builds both platforms from the same
commit. Windows acceptance and antivirus vendor review are still pending; CI
candidates are not official releases. See the [MS09 development notes](studio/MS09_README.md).

## Install on Linux

Use a published Linux binary release or the source installation below. Build
artifacts and release candidates are not automatically published.

### From a published binary release

Download the matching Linux archive and `SHA256SUMS` from
[Releases](https://github.com/thor-odinson-71/wlmatrix-studio/releases).
Verify the archive before extraction; do not install untrusted archives.

```bash
sha256sum -c SHA256SUMS
mkdir -p wlmatrix-studio-release
tar -xzf MatrixStudio-linux-x64.tar.gz -C wlmatrix-studio-release
cd wlmatrix-studio-release
python3 MS06_setup.py install
```

The self-contained Studio requires no separate .NET runtime or SDK.
The archive is native to its CPU architecture. Existing Linux graphics,
font, ICU and other native system libraries are still required.
Python 3, `systemctl`, `gdbus`, `flock`, and a GNOME Wayland user session are
required for the integrated installer and idle service. No sudo is used by
the installer.

### From source

Install the Rust toolchain, .NET 10 SDK and the Linux development libraries.
The CI targets Ubuntu 24.04; a live GNOME Wayland session is needed to test
the full desktop integration.

```bash
git clone https://github.com/thor-odinson-71/wlmatrix-studio.git
cd wlmatrix-studio
cargo test --locked
dotnet build studio/MatrixStudio.slnx -c Release
dotnet test studio/MatrixStudio.slnx -c Release --no-build
python3 -m unittest discover -s studio -p 'test_MS06_setup.py' -v
bash install.sh
```

Additional instructions, migration guidance and recovery details:
[installer guide](studio/MS06_README.md).

## Use

Launch **Matrix Screensaver Studio** from the application menu or run
`~/.local/bin/matrix-studio`. Select **Studio → Language** to change the language.
Save a draft to activate its configuration. Each monitor has its own CPU-rendered
surface; rendering load generally increases with the number and resolution of
displays. Select the active monitor in Studio (or set `monitors = "active"`)
for lower CPU usage. If an individual display cannot be opened, working windows
remain active and the missing display is retried at the next monitor check.
If no fullscreen window remains, the session exits with an error.

The optional tray icon provides
access to quick start, profiles and the service.

Fresh installs start and enable the idle service; Studio autostart is off by
default. Updates preserve the two service states and Studio autostart.
Quit Studio completely before installing an update or uninstalling.

```bash
python3 studio/MS06_setup.py status
python3 studio/MS06_setup.py uninstall
```

For a binary archive use `python3 MS06_setup.py status` or `uninstall` instead.
Personal configuration, profiles, preferences and backups are retained by
uninstall. The installer will not overwrite unrelated or modified installation files.
A known legacy installation can be explicitly adopted using `--adopt-legacy`.

## Build a binary archive

```bash
python3 studio/MS06_setup.py build-bundle --renderer-dir . \
  --output MatrixStudio-linux-x64.tar.gz
```

Build on the target architecture. The initial CI targets Linux x64; ARM64
can be built natively and requires its own live acceptance test. Only Linux
desktop integration is supported by this release workflow.

## License and credits

Original renderer: **Asaf Saar**, [wlmatrix](https://github.com/AsafSaar/wlmatrix),
MIT. Independent extensions and Studio: **thor-odinson-71 and contributors**, MIT.
See [NOTICE](NOTICE.md), [original license](LICENSE),
[extension license](studio/LICENSE) and [upstream README](README.upstream.md).
