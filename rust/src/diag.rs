//! diagnostics that survive a double-click: append-only log file
//! beside the exe + native message box on windows. a gui-subsystem
//! exe has no console, so eprintln alone is a silent exit -- the
//! exact bug oz hit dec 13 (no-args printed usage, window closed).

use std::io::Write;
use std::path::Path;

pub fn log_line(dir: &Path, msg: &str) {
    let path = dir.join("laplaya.log");
    if let Ok(mut f) = std::fs::OpenOptions::new()
        .create(true)
        .append(true)
        .open(&path)
    {
        let _ = writeln!(f, "{msg}");
    }
    eprintln!("{msg}");
}

#[cfg(windows)]
pub fn dialog(title: &str, msg: &str) {
    #[link(name = "user32")]
    extern "system" {
        fn MessageBoxW(
            hwnd: *mut std::ffi::c_void,
            text: *const u16,
            caption: *const u16,
            flags: u32,
        ) -> i32;
    }
    let wide = |s: &str| -> Vec<u16> {
        s.encode_utf16().chain(std::iter::once(0)).collect()
    };
    let (t, c) = (wide(msg), wide(title));
    // MB_OK | MB_ICONERROR | MB_SETFOREGROUND
    unsafe {
        MessageBoxW(std::ptr::null_mut(), t.as_ptr(), c.as_ptr(), 0x10 | 0x10000);
    }
}

#[cfg(not(windows))]
pub fn dialog(title: &str, msg: &str) {
    eprintln!("{title}: {msg}");
}

/// log + dialog; for failures a double-click user must see.
pub fn fatal(dir: &Path, msg: &str) {
    log_line(dir, msg);
    dialog(
        "la.playa remote",
        &format!("{msg}\n\nlog: {}", dir.join("laplaya.log").display()),
    );
}

/// panics go to the log + a dialog instead of vanishing.
pub fn install_panic_hook(dir: std::path::PathBuf) {
    std::panic::set_hook(Box::new(move |info| {
        let msg = format!("panic: {info}");
        log_line(&dir, &msg);
        dialog(
            "la.playa remote",
            &format!("{msg}\n\nlog: {}", dir.join("laplaya.log").display()),
        );
    }));
}

/// gui-subsystem exe: reattach to the parent terminal for cli
/// verbs so `laplaya now` still prints. no-op when double-clicked
/// (no parent console) and off windows.
#[cfg(windows)]
pub fn attach_parent_console() {
    #[link(name = "kernel32")]
    extern "system" {
        fn AttachConsole(pid: u32) -> i32;
    }
    const ATTACH_PARENT_PROCESS: u32 = 0xFFFF_FFFF;
    unsafe {
        AttachConsole(ATTACH_PARENT_PROCESS);
    }
}

#[cfg(not(windows))]
pub fn attach_parent_console() {}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn log_appends() {
        let dir = std::env::temp_dir().join("laplaya-diag-test");
        let _ = std::fs::create_dir_all(&dir);
        let _ = std::fs::remove_file(dir.join("laplaya.log"));
        log_line(&dir, "one");
        log_line(&dir, "two");
        let text = std::fs::read_to_string(dir.join("laplaya.log")).unwrap();
        assert_eq!(text, "one\ntwo\n");
    }
}
