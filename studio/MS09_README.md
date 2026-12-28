# MS09 — Windows support

Target: Windows 11 x64. Keep one Avalonia/.NET 10 Studio and one Rust renderer.
Linux remains supported by the existing installer and build pipeline.

## MS09.1: Platform foundation

- Windows renderer config: `%APPDATA%\wlmatrix\config.toml`, matching the renderer. Profiles and Studio preferences stay alongside it.
- Session/instance state: `%LOCALAPPDATA%\MatrixStudio\session`.
- Find `wlmatrix.exe` next to the Studio apphost first, or on absolute PATH entries. Linux keeps its original `~/.local/bin` and PATH lookup.
- Enable the existing one-instance gate on Windows. Do not start systemd monitoring or use XDG autostart on Windows.
- Do not expose Linux idle-time/start/daemon controls on Windows until the native integration is available. The config field is retained for compatibility.
- CI builds and tests the renderer and Studio for Windows and checks the actual WLMP preview pipe. Linux-only XDG tests run on Linux, not on Windows.

### Developer build (Windows 11 x64, PowerShell)

Requires Rust and the .NET 10 SDK. This is a developer smoke test, not a released package:

```powershell
cargo test --locked
cargo build --release --locked
dotnet build studio/MatrixStudio.slnx -c Release -warnaserror
dotnet test studio/MatrixStudio.slnx -c Release --no-build
dotnet publish studio/src/MatrixStudio.Desktop/MatrixStudio.Desktop.csproj -c Release -r win-x64 --self-contained true -o win-publish
Copy-Item target/release/wlmatrix.exe win-publish/wlmatrix.exe
Copy-Item target/release/wlmatrix.exe win-publish/wlmatrix.scr
.\win-publish\MatrixStudio.Desktop.exe
```

Check config editing, saved profiles, live/fullscreen previews and opening Studio twice.
No Windows screen saver is registered automatically and no release is published.

## MS09.2: Native Windows screen saver entry points

The Windows developer publish contains both `wlmatrix.exe` (Studio renderer)
and `wlmatrix.scr` (the same native GUI executable under the Windows screen saver
extension). Keep both beside `MatrixStudio.Desktop.exe` in a permanent,
user-controlled directory. No elevated install, Windows system folder copy,
registry modification by Studio, or idle daemon is needed.

- Native `/s`: fullscreen, using the saved monitor mode and normal input dismissal.
- Native `/c`, `/c:<hwnd>` or a bare `.scr`: opens the packaged sibling Studio;
  it uses the existing single-instance gate. A standalone renderer retains the
  original config-file explanation if no sibling Studio exists.
- Native `/p <hwnd>` and `/p:<hwnd>`: embedded thumbnail, no fullscreen fallback
  on invalid handles. Resize with the parent and exit when it disappears.
- In the Studio settings tile, choose **Select Matrix as screen saver** explicitly
  to invoke Windows' documented InstallScreenSaver operation. **Open Windows
  settings** opens the native dialog independently. Select the wait time and
  confirm activation in that dialog. Windows owns resume/password settings,
  group policy and the actual idle launch. Studio does not write those settings.
  The TOML idle time remains a Linux-only setting.

References: [Microsoft SCRNSAVE.EXE selection method](https://learn.microsoft.com/en-us/windows/win32/devnotes/scrnsave-exe)
and [Control Panel entry points](https://learn.microsoft.com/en-us/windows/win32/shell/executing-control-panel-items).

### Native acceptance (Windows 11 x64)

Build as above; do not select a saver from a directory you will delete or move.
Test the Windows settings actions, thumbnail, timeout and Settings button while
Studio is both closed and running. Test full-screen on two real displays, all
and active monitor modes, mouse and keyboard dismissal, and native idle launch
with the selected Windows resume/sign-in policy. Select your previous saver (or
None) before removing the developer build. No CI test changes the selected
screen saver or system security settings.

CI checks the native argument parser, .scr preview pipe, and a real Win32
thumbnail parent/resize/destroy lifecycle; an actual Windows 11 user-session
test is still required.

## Next stages

- MS09.3: Windows tray and optional Studio autostart; active screensaver start and preview lifecycle.
- MS09.4: User-local installer/uninstaller, receipts, backups and Windows dependency license evidence.
- MS09.5: Windows release packaging CI; no publishing without successful checks.
- MS09.6: Live Windows 11 two-monitor and installer acceptance tests.
- MS09.7: Release v0.2.0 for Linux x64 and Windows x64.
