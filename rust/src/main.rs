//! laplaya -- native la.playa desktop daemon + clients.
//! subcommands: daemon | ui (feature) | tui | driver verbs
//! (auth/now/command/play/queue/search/daemon-check).
//! bespoke protocol, config-driven; see docs/rust-daemon.md.

mod config;
mod daemon;
mod eq;
mod driver;
mod player;
#[cfg(feature = "ui")]
mod ui;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    let cfg = config::Config::load();
    let code = match args.first().map(|s| s.as_str()) {
        Some("daemon") => daemon::run(cfg),
        Some("tui") => driver::tui(&cfg),
        #[cfg(feature = "ui")]
        Some("ui") => ui::run(cfg),
        Some("ui") => {
            eprintln!("ui not compiled in: cargo build --features ui");
            2
        }
        _ => driver::run(&cfg, &args),
    };
    std::process::exit(code);
}
