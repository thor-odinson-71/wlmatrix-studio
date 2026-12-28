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
.\win-publish\MatrixStudio.Desktop.exe
```

Check config editing, saved profiles, live/fullscreen previews and opening Studio twice.
No Windows screen saver is registered, no security settings are changed and no release is published in MS09.1.

## Next stages

- MS09.2: Native Windows screensaver selection, timeout and activation using current-user settings; preserve lock/password/group policy settings.
- MS09.3: Windows tray and optional Studio autostart; active screensaver start and preview lifecycle.
- MS09.4: User-local installer/uninstaller, receipts, backups and Windows dependency license evidence.
- MS09.5: Windows release packaging CI; no publishing without successful checks.
- MS09.6: Live Windows 11 two-monitor and installer acceptance tests.
- MS09.7: Release v0.2.0 for Linux x64 and Windows x64.
