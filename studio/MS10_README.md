# MS10.1 — Multi-monitor resilience

Follow-up to Asaf Saar's review of [upstream PR #3](https://github.com/AsafSaar/wlmatrix/pull/3).

- An individual fullscreen window creation or softbuffer setup failure is logged;
  opening other displays continues.
- Already working windows keep their renderer and animation state.
- Disconnected targets are removed even if a replacement fails.
- Missing targets are retried at the existing one-second refresh interval while
  at least one fullscreen window remains.
- A session with no remaining windows reports an error and exits. Single-monitor
  mode retains its fatal-error behavior when its only window cannot be opened.
- Input on any active window still dismisses the entire screensaver.
  Headless output, preview streams and embedded Windows previews are unchanged.
- The README describes the CPU cost of rendering multiple displays separately.

Six new renderer unit tests exercise the reconciliation logic using fake
screens (partial failure at startup, hotplug and retry, removal of stale
screens, complete startup failure, loss of the final screen, and a single
window failure). Actual hotplug behavior still requires live display testing.

This work is isolated from MS09.5 and does not replace the Windows release
candidate already under antivirus review. Any newly built renderer has its own
binary hash and requires the appropriate release acceptance and vendor review.
