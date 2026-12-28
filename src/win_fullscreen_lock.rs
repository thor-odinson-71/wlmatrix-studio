//! Windows fullscreen process exclusion. Both the native .scr entry point
//! and the ordinary renderer acquire the same kernel object in this session.
//! The kernel releases the handle even if a renderer crashes or is killed.
use std::io;
use windows_sys::Win32::Foundation::{CloseHandle, GetLastError, SetLastError, ERROR_ALREADY_EXISTS, HANDLE};
use windows_sys::Win32::System::Threading::CreateMutexW;

const NAME: &str = r"Local\MatrixScreensaverStudio.Renderer.v1";
pub(super) const ALREADY_RUNNING_EXIT: i32 = 75;

pub(super) struct FullscreenGuard(HANDLE);

impl FullscreenGuard {
    pub(super) fn acquire() -> io::Result<Option<Self>> {
        Self::acquire_named(NAME)
    }

    /// Every renderer process holds this non-exclusive activity marker, even previews.
    pub(super) fn activity() -> io::Result<Self> {
        Self::create_named(r"Local\MatrixScreensaverStudio.RendererProcess.v1").map(|(guard, _)| guard)
    }

    fn acquire_named(name: &str) -> io::Result<Option<Self>> {
        let (guard, already_exists) = Self::create_named(name)?;
        if already_exists { Ok(None) } else { Ok(Some(guard)) }
    }

    fn create_named(name: &str) -> io::Result<(Self, bool)> {
        let wide: Vec<u16> = name.encode_utf16().chain(std::iter::once(0)).collect();
        // SAFETY: NUL-terminated name, default security, no initial ownership.
        // Object existence, not mutex ownership, is the process-lifetime guard.
        let (handle, error) = unsafe {
            SetLastError(0);
            let handle = CreateMutexW(std::ptr::null(), 0, wide.as_ptr());
            (handle, GetLastError())
        };
        if handle.is_null() {
            return Err(io::Error::from_raw_os_error(error as i32));
        }
        Ok((Self(handle), error == ERROR_ALREADY_EXISTS))
    }
}

impl Drop for FullscreenGuard {
    fn drop(&mut self) {
        // SAFETY: this guard exclusively owns the valid handle it received.
        unsafe { CloseHandle(self.0); }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn exclusive_until_handle_is_released() {
        let name = format!(r"Local\MatrixScreensaverStudio.Test.{}", std::process::id());
        let first = FullscreenGuard::acquire_named(&name).unwrap().expect("first guard");
        assert!(FullscreenGuard::acquire_named(&name).unwrap().is_none());
        drop(first);
        assert!(FullscreenGuard::acquire_named(&name).unwrap().is_some());
    }
}
