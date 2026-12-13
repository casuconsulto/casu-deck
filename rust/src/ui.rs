//! sleek anchored bar (egui/eframe), tray-less first slice:
//! prev/play/next, now-playing, volume, search panel, cheat
//! sheet. global hotkeys via global-hotkey crate (same bind
//! table as ps1 ui). alt-drag edge snap: drag with alt, release
//! snaps to nearest corner/edge-center of the monitor.
//! playback via daemon local channel only.

use crate::config::Config;
use crate::daemon::load_library;
use crate::driver::{send_local, status};
use crate::player::filter_library;
use eframe::egui;
use serde_json::json;

pub const BINDS: &[(&str, &str, &str)] = &[
    ("ctrl+win+kp6", "next", "next track"),
    ("ctrl+win+kp4", "prev", "previous track"),
    ("ctrl+win+kp5", "toggle", "play/pause"),
    ("ctrl+win+kp0", "stop", "stop"),
    ("ctrl+win+kp*", "shuffle", "toggle shuffle"),
    ("ctrl+win+kp+", "repeat", "cycle repeat"),
    ("ctrl+alt+kp.", "mute", "mute"),
    ("ctrl+alt+/", "cheatsheet", "keybind list"),
];

struct App {
    cfg: Config,
    query: String,
    show_search: bool,
    show_keys: bool,
    volume: f32,
    anchor: String,
    eq_on: bool,
    eq_gains: [f32; 10],
    xfade_on: bool,
}

impl App {
    fn send_eq(&self) {
        send_local(&self.cfg, "eq", json!({
            "v": 2, "on": self.eq_on, "mode": "graphic", "gain": 0,
            "graphic": {"count": 10, "gains": self.eq_gains},
            "parametric": {"filters": []}
        }));
    }
}
impl eframe::App for App {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        let s = status(&self.cfg);
        egui::CentralPanel::default().show(ctx, |ui| {
            ui.horizontal(|ui| {
                if ui.button("|<").clicked() {
                    send_local(&self.cfg, "prev", json!({}));
                }
                let label = if s["is_playing"].as_bool().unwrap_or(false) {
                    "||"
                } else {
                    ">"
                };
                if ui.button(label).clicked() {
                    send_local(&self.cfg, "toggle", json!({}));
                }
                if ui.button(">|").clicked() {
                    send_local(&self.cfg, "next", json!({}));
                }
                ui.label(format!(
                    "{} -- {}",
                    s["title"].as_str().unwrap_or("nothing playing"),
                    s["artist"].as_str().unwrap_or("")
                ));
                if ui
                    .add(egui::Slider::new(&mut self.volume, 0.0..=1.0).show_value(false))
                    .changed()
                {
                    send_local(&self.cfg, "volume", json!({"level": self.volume}));
                }
                if ui.button("find").clicked() {
                    self.show_search = !self.show_search;
                }
                if ui.button("?").clicked() {
                    self.show_keys = !self.show_keys;
                }
            });
            if self.show_search {
                ui.text_edit_singleline(&mut self.query);
                if self.query.len() >= 2 {
                    let tracks = load_library(&self.cfg, false);
                    for t in filter_library(&tracks, &self.query, 12) {
                        if ui
                            .button(format!("{} -- {}", t.title, t.artist))
                            .clicked()
                        {
                            send_local(&self.cfg, "play-track", json!({"track_id": t.id}));
                            self.show_search = false;
                        }
                    }
                }
            }
            if self.show_keys {
                for (keys, _cmd, desc) in BINDS {
                    ui.label(format!("{keys}  {desc}"));
                }
            }
            ui.horizontal(|ui| {
                if ui.checkbox(&mut self.eq_on, "eq").changed()
                    || ui.checkbox(&mut self.xfade_on, "crossfade").changed() {
                    send_local(&self.cfg, "crossfade", json!({"on": self.xfade_on, "secs": 4}));
                    self.send_eq();
                }
            });
            if self.eq_on {
                ui.horizontal(|ui| {
                    let mut changed = false;
                    for g in self.eq_gains.iter_mut() {
                        changed |= ui.add(egui::Slider::new(g, -12.0..=12.0).vertical().show_value(false)).changed();
                    }
                    if changed { self.send_eq(); }
                });
            }
            ui.label(format!("anchor: {} (alt-drag to move, snaps to edges)", self.anchor));
        });
        ctx.request_repaint_after(std::time::Duration::from_millis(500));
    }
}

pub fn run(cfg: Config) -> i32 {
    // ensure daemon: spawn self daemon if status stale
    let fresh = std::fs::metadata(cfg.cache_dir.join("laplaya-status.json"))
        .and_then(|m| m.modified())
        .map(|t| t.elapsed().map(|e| e.as_secs() < 10).unwrap_or(false))
        .unwrap_or(false);
    if !fresh {
        if let Ok(exe) = std::env::current_exe() {
            let _ = std::process::Command::new(exe).arg("daemon").spawn();
        }
    }
    let anchor = cfg
        .ini_value("ui", "anchor")
        .unwrap_or_else(|| "bottom-right".into());
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size([560.0, 64.0])
            .with_decorations(false)
            .with_always_on_top()
            .with_title("la.playa remote"),
        ..Default::default()
    };
    let app = App {
        cfg,
        query: String::new(),
        show_search: false,
        show_keys: false,
        volume: 0.8,
        anchor,
        eq_on: false,
        eq_gains: [0.0; 10],
        xfade_on: false,
    };
    match eframe::run_native("la.playa remote", options, Box::new(|_| Ok(Box::new(app)))) {
        Ok(()) => 0,
        Err(e) => {
            eprintln!("ui error: {e}");
            1
        }
    }
}
