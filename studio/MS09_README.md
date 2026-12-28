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
direct modification of Windows screen saver settings by Studio, or idle daemon is needed.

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

## MS09.3: Windows tray, explicit login start, fullscreen exclusion

- Studio uses Avalonia's native Windows notification-area icon and menu, with an
  ICO image derived from the existing Studio icon. Linux service actions are not
  present on Windows; the menu includes saved profiles, immediate start, Windows
  screen saver settings, Studio autostart, hide icon, open Studio and exit.
- Close or minimize hides the Studio only while its tray is enabled. Disabling
  the icon restores an accessible window; without a tray the window closes
  normally. A second launch (including the native /c settings request) opens
  the existing instance.
- Studio login start is opt-in. The checkbox manages only the REG_SZ value
  MatrixScreensaverStudio under HKCU\Software\Microsoft\Windows\CurrentVersion\Run,
  with the quoted absolute Studio apphost followed by --background. It refuses
  foreign values, refuses absent launchers, and removes only its own matching
  entry. Use a permanent installation directory before enabling it. Windows
  can independently disable startup programs; the Studio does not touch
  StartupApproved, machine-wide keys, screen saver settings or policies.
- Immediate start uses the saved config, never the dirty editor draft. A
  session-local Win32 mutex handle shared by the new .exe and .scr protects
  all fullscreen starts. Conflicting launches return exit code 75. Embedded
  thumbnails and headless live previews are independent. Linux retains flock.
- CI tests command quoting and ownership, using only disposable registry
  subkeys, and verifies native fullscreen exclusion across processes.
  The actual packaged Studio is also launched in the disposable Windows
  runner to test hidden startup, /c reopening, close/minimize and restoration.
  Real notification-area clicks, login after reboot, operating-system startup
  disablement and two-display behavior remain Windows 11 acceptance tests.

Reference: [Microsoft Run and RunOnce keys](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys).

## MS09.4: Per-user Windows installer

Developer builds use Inno Setup 6.7.1 (Jordan Russell and Martijn Laan), Windows 11 x64 and the self-contained
.NET publish. The installer uses a fixed directory under
`%LOCALAPPDATA%\Programs\Matrix Screensaver Studio` (no administrator rights
requested), creates a Start Menu entry and registers the uninstaller in
Installed Apps. It does not activate the screen saver or login startup.

- The staged payload contains a SHA-256 receipt, upstream/Studio attribution,
  and dependency evidence for the actual Windows RID, plus exact upstream Inno Setup licensing and attribution. The installer validates
  existing receipts and files, refuses unmanaged locations and occupied
  conflicting paths, and retains verified copies under
  `%LOCALAPPDATA%\MatrixStudio\installer-backups` before updating.
- An existing changed owned file prevents update/removal rather than silently
  overwriting it. Missing files can be repaired by reinstalling, provided the
  receipt and registration are intact. Older owned files may remain until
  uninstall. Backups are retained for manual recovery; they are not an
  automatic transaction rollback. Foreign files are not recursively removed.
- Close Studio via Exit in the tray and dismiss fullscreen/preview renderers
  before installation or removal. Setup checks session-local application
  mutexes; do not start a new renderer or Studio during installation.
- Before removal, select a different non-wlmatrix screen saver or None using
  Windows settings. The uninstaller refuses a current or policy-selected
  wlmatrix reference (including ambiguous filenames). It removes only the
  exact managed Run value; personal configuration, profiles, preferences and
  backups remain. It does not change Windows idle, sign-in or policy settings.
- Installer and uninstaller pages are available in English, German and Spanish.
  The candidate is unsigned; it is not an official release.

Windows CI compiles and exercises a real silent installation, reinstallation,
backup and uninstallation in its disposable runner account. It checks refusal
of an unmanaged directory, a running Studio and a modified owned file, exact Run ownership,
and retention of unrelated files. The dependency inventory is uploaded for
review. A candidate binary is uploaded only after the inventory has no review
flags and the installation tests have passed. Full license review and real
Windows 11 acceptance remain required before release.

## MS09.5: Same-source cross-platform release candidate

The **Cross-platform release candidate** GitHub Actions workflow calls the existing
Linux and Windows build workflows in parallel. Both check out the exact workflow
commit. The assembly job runs only after both jobs succeed; it downloads only
the two named artifacts from that workflow run and verifies their artifact digests.

Each platform's package, checksum, dependency inventory and notices must pass
the release input gate before upload. The gate checks platform identity, package
hashes, dependency review flags, recorded evidence, and MPL covered-source
archives. Linux evidence is checked inside the tarball; Windows evidence is
checked against the receipt of the staged and installation-tested payload.
Both jobs record commit, Studio version, repository, CI run, attempt and hashes
in BUILD.json. The Windows receipt and renderer SHA-256 are retained for review.
A different commit, run, version, missing artifact or altered file prevents assembly.
Rerunning failed jobs may reuse a successful input from the same commit and run;
the individual attempt numbers are retained.

The combined CI artifact **wlmatrix-studio-release-candidate** contains:

- MatrixStudio-linux-x64.tar.gz
- MatrixStudio-windows-x64-Setup.exe
- SHA256SUMS (both packages)
- RELEASE_MANIFEST.json (source provenance and release gates)
- RELEASE_CANDIDATE.md (development status)
- license-review/linux-x64/ and license-review/win-x64/ (platform-specific
  manifests, inventory, notices, checksums and Windows installer attribution/receipt)

The individual workflows also remain manually runnable for diagnostics.
The shared workflow has read-only repository permissions: it cannot publish
releases or create tags. The combined manifest explicitly disallows official
publication; this is a CI artifact for review, not an official release.
Automated evidence checks do not replace manual license review or real
Windows 11 user-session tests. Windows binaries are unsigned. The Bitdefender
Atc4.Detection report for the renderer has been submitted for vendor review;
do not bypass antivirus protection. Any vendor response must be matched to the
exact sample hash. The existing Linux release remains unchanged.

## Next stages
- MS09.6: Complete live Windows 11 two-monitor and installer acceptance tests,
  including the native idle launch and configuration dialog.
- MS09.6a: Resolve the antivirus vendor review and verify the accepted binary.
- MS09.7: Release v0.2.0 for Linux x64 and Windows x64 only after manual license
  review, acceptance checks and explicit maintainer approval.
