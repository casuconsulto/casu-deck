//! laplaya -- native la.playa desktop daemon + clients.
//! double-click / no args = ui (spawns daemon). subcommands:
//! daemon | ui (feature) | tui | driver verbs
//! (auth/now/command/play/queue/search/daemon-check).
//! bespoke protocol, config-driven; see docs/rust-daemon.md.

// gui subsystem on windows so double-click shows the bar, not a
// console flash; cli verbs reattach to the parent terminal.
#![cfg_attr(all(windows, feature = "ui"), windows_subsystem = "windows")]

mod config;
mod daemon;
mod diag;
mod eq;
mod driver;
mod player;
mod tui;
#[cfg(feature = "ui")]
mod ui;

#[derive(Debug, PartialEq)]
enum Route {
    Ui,
    Daemon,
    Tui,
    Driver,
}

/// no args (double-click) is the ui, never usage text: oz dec 13
/// opened the exe, got a console flash of help, and it closed.
fn route(args: &[String]) -> Route {
    match args.first().map(|s| s.as_str()) {
        None | Some("ui") => Route::Ui,
        Some("daemon") => Route::Daemon,
        Some("tui") => Route::Tui,
        Some(_) => Route::Driver,
    }
}

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let cfg = config::Config::load();
    diag::install_panic_hook(cfg.dir.clone());
    let code = match route(&args) {
        Route::Daemon => {
            diag::attach_parent_console();
            let code = daemon::run(cfg.clone());
            if code != 0 {
                diag::log_line(&cfg.dir, &format!("daemon exited {code}"));
            }
            code
        }
        Route::Tui => {
            diag::attach_parent_console();
            tui::run(cfg)
        }
        Route::Ui => {
            #[cfg(feature = "ui")]
            {
                ui::run(cfg)
            }
            #[cfg(not(feature = "ui"))]
            {
                diag::attach_parent_console();
                diag::fatal(
                    &cfg.dir,
                    "ui not compiled in: cargo build --features ui \
                     (or run a verb: daemon|tui|now|search)",
                );
                2
            }
        }
        Route::Driver => {
            diag::attach_parent_console();
            driver::run(&cfg, &args)
        }
    };
    std::process::exit(code);
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn no_args_is_ui() {
        assert_eq!(route(&[]), Route::Ui);
        assert_eq!(route(&["ui".into()]), Route::Ui);
        assert_eq!(route(&["daemon".into()]), Route::Daemon);
        assert_eq!(route(&["now".into()]), Route::Driver);
        assert_eq!(route(&["help".into()]), Route::Driver);
    }
}
