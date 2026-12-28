//! Windows screen saver protocol. Parsing is tested on both CI platforms;
//! Win32 operations remain Windows-only. No settings or policies are written.

#[derive(Debug, PartialEq, Eq)]
pub(super) enum Mode {
    Run,
    Configure(Option<isize>),
    Preview(isize),
}

/// Parse the OS invocation only at the first argument. A slash-prefixed
/// filename or mask text later in an ordinary CLI command is not a switch.
/// A bare .scr opens settings, whereas a bare .exe still starts the renderer.
pub(super) fn parse_mode(args: &[String], is_scr: bool) -> Result<Option<Mode>, &'static str> {
    let Some(first) = args.first() else {
        return Ok(if is_scr { Some(Mode::Configure(None)) } else { None });
    };
    let Some(rest) = first.strip_prefix('/').or_else(|| first.strip_prefix('-')) else {
        return Ok(None);
    };
    let (flag, inline) = rest.split_once(':').map_or((rest, None), |(f, v)| (f, Some(v)));
    let value = match (inline, args.get(1), args.len()) {
        (Some(v), None, 1) => Some(v),
        (None, Some(v), 2) => Some(v.as_str()),
        (None, None, 1) => None,
        _ if flag.eq_ignore_ascii_case("s") || flag.eq_ignore_ascii_case("c") || flag.eq_ignore_ascii_case("p") =>
            return Err("invalid screensaver arguments"),
        _ => return Ok(None),
    };
    // Windows passes HWND as an unsigned decimal. Preserve all pointer bits.
    let handle = |v: &str| v.parse::<usize>().ok().filter(|n| *n != 0).map(|n| n as isize);
    match flag.to_ascii_lowercase().as_str() {
        "s" if value.is_none() => Ok(Some(Mode::Run)),
        "s" => Err("/s does not accept a window handle"),
        "c" => {
            let owner = match value {
                None | Some("0") => None,
                Some(v) => Some(handle(v).ok_or("invalid /c window handle")?),
            };
            Ok(Some(Mode::Configure(owner)))
        }
        "p" => Ok(Some(Mode::Preview(value.and_then(handle).ok_or("/p requires a valid window handle")?))),
        _ => Ok(None),
    }
}

#[cfg(windows)]
pub(super) use native::{client_size, run};

#[cfg(windows)]
mod native {
    use super::Mode;
    use crate::{default_config_path, parse_config_text, run_fullscreen, App, Config};
    use std::{path::Path, process::Command};
    use windows_sys::Win32::Foundation::{HWND, RECT};
    use windows_sys::Win32::UI::WindowsAndMessaging::{GetClientRect, IsWindow, MessageBoxW, MB_ICONINFORMATION, MB_OK};
    use winit::event_loop::{ControlFlow, EventLoop};

    pub(in crate::win_scr) fn studio_path(executable: &Path) -> Option<std::path::PathBuf> {
        executable.parent().map(|p| p.join("MatrixStudio.Desktop.exe")).filter(|p| p.is_file())
    }

    pub(in crate) fn run(mode: Mode) -> Result<(), String> {
        match mode {
            Mode::Run => { run_fullscreen(&load_cfg()); Ok(()) }
            Mode::Configure(owner) => configure(owner),
            Mode::Preview(hwnd) => preview(&load_cfg(), hwnd),
        }
    }

    fn load_cfg() -> Config {
        let mut cfg = Config::default();
        if let Some(p) = default_config_path() {
            if let Ok(text) = std::fs::read_to_string(p) {
                parse_config_text(&text, &mut cfg);
            }
        }
        cfg
    }

    fn configure(owner: Option<isize>) -> Result<(), String> {
        // Use only the packaged sibling, never PATH or the working directory.
        // Studio's existing instance gate opens its window if already running.
        let executable = std::env::current_exe().map_err(|e| e.to_string())?;
        if let Some(studio) = studio_path(&executable) {
            let directory = studio.parent().ok_or("Studio directory missing")?;
            Command::new(&studio).current_dir(directory).spawn()
                .map_err(|e| format!("cannot start Matrix Screensaver Studio: {e}"))?;
            return Ok(());
        }
        // Keep upstream's standalone renderer behavior if Studio was not shipped.
        let path = default_config_path()
            .map(|p| p.display().to_string())
            .unwrap_or_else(|| "%APPDATA%\\wlmatrix\\config.toml".to_string());
        let body = wide(&format!(
            "Matrix Screensaver Studio is not installed next to this renderer.\n\n\
             wlmatrix can also be configured with this text file:\n\n{path}\n\n\
             Changes take effect the next time the screensaver runs."
        ));
        let title = wide("wlmatrix");
        let owner = owner.map_or(std::ptr::null_mut(), |h| h as HWND);
        // SAFETY: Validate the optional owner and pass NUL-terminated UTF-16.
        unsafe {
            let owner = if IsWindow(owner) != 0 { owner } else { std::ptr::null_mut() };
            MessageBoxW(owner, body.as_ptr(), title.as_ptr(), MB_OK | MB_ICONINFORMATION);
        }
        Ok(())
    }

    fn preview(cfg: &Config, hwnd: isize) -> Result<(), String> {
        // An invalid preview parent must never become a fullscreen window.
        let (w, h) = client_size(hwnd).ok_or("invalid preview parent window")?;
        let event_loop = EventLoop::new().map_err(|e| e.to_string())?;
        event_loop.set_control_flow(ControlFlow::Wait);
        let mut app = App::new(cfg).into_preview(hwnd, w, h);
        event_loop.run_app(&mut app).map_err(|e| e.to_string())?;
        if let Some(error) = app.preview_error.take() { return Err(error); }
        Ok(())
    }

    /// The child follows the host's client size; a destroyed handle ends preview.
    pub(in crate) fn client_size(hwnd: isize) -> Option<(u32, u32)> {
        let mut r = RECT { left: 0, top: 0, right: 0, bottom: 0 };
        // SAFETY: Win32 validates the opaque HWND, RECT is writable.
        let valid = unsafe { IsWindow(hwnd as HWND) != 0 && GetClientRect(hwnd as HWND, &mut r) != 0 };
        valid.then(|| ((r.right - r.left).max(1) as u32, (r.bottom - r.top).max(1) as u32))
    }

    fn wide(s: &str) -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn parse(args: &[&str], is_scr: bool) -> Result<Option<Mode>, &'static str> {
        parse_mode(&args.iter().map(|s| s.to_string()).collect::<Vec<_>>(), is_scr)
    }

    #[test]
    fn bare_scr_configures_bare_exe_runs_normal_cli() {
        assert_eq!(parse(&[], true), Ok(Some(Mode::Configure(None))));
        assert_eq!(parse(&[], false), Ok(None));
    }

    #[test]
    fn standard_run_and_configuration_forms() {
        assert_eq!(parse(&["/S"], true), Ok(Some(Mode::Run)));
        assert_eq!(parse(&["-s"], false), Ok(Some(Mode::Run)));
        assert_eq!(parse(&["/C"], true), Ok(Some(Mode::Configure(None))));
        assert_eq!(parse(&["/c:0"], true), Ok(Some(Mode::Configure(None))));
        assert_eq!(parse(&["/c:123"], true), Ok(Some(Mode::Configure(Some(123)))));
        assert_eq!(parse(&["/c", "42"], true), Ok(Some(Mode::Configure(Some(42)))));
    }

    #[test]
    fn preview_supports_split_inline_and_unsigned_handles() {
        assert_eq!(parse(&["/p", "123"], true), Ok(Some(Mode::Preview(123))));
        assert_eq!(parse(&["-P:42"], true), Ok(Some(Mode::Preview(42))));
        let max = usize::MAX.to_string();
        assert_eq!(parse(&["/p", &max], true), Ok(Some(Mode::Preview(-1))));
    }

    #[test]
    fn malformed_native_invocations_are_rejected() {
        for args in [
            vec!["/p"], vec!["/p:0"], vec!["/p", "-2"], vec!["/p", "oops"],
            vec!["/p:10", "20"], vec!["/p", "10", "/s"], vec!["/s", "10"],
            vec!["/s:"], vec!["/c:abc"],
        ] {
            assert!(parse(&args, true).is_err(), "{args:?}");
        }
    }

    #[test]
    fn ordinary_cli_arguments_are_not_reinterpreted() {
        assert_eq!(parse(&["--mask-text", "/s"], false), Ok(None));
        assert_eq!(parse(&["--config", "/p"], false), Ok(None));
        assert_eq!(parse(&["--preview-stream"], true), Ok(None));
        assert_eq!(parse(&["--version"], true), Ok(None));
    }
}
