//! sleek anchored bar (egui/eframe) in la.playa's design
//! language: dark, mono, dotted separators, one accent
//! (config [ui] accent=#rrggbb). prev/play/next, now-playing,
//! volume, search panel, real eq panel (graphic bands +
//! parametric + response curve), cheat sheet. playback via
//! daemon local channel only; eq applies live on every change.

use crate::config::{derive_bases, Config};
use crate::daemon::{api, load_library};
use crate::diag;
use crate::driver::{send_local, status};
use crate::eq::band_freqs;
use crate::player::filter_library;
use eframe::egui;
use serde_json::{json, Value};
use std::sync::{mpsc, Arc, Mutex};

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

const BG: egui::Color32 = egui::Color32::from_rgb(0x0a, 0x0a, 0x0f);
const PANEL: egui::Color32 = egui::Color32::from_rgb(0x12, 0x12, 0x18);
const DIM: egui::Color32 = egui::Color32::from_rgb(0x8a, 0x8f, 0x98);
const FG: egui::Color32 = egui::Color32::from_rgb(0xe8, 0xe8, 0xec);

fn parse_hex(s: &str) -> Option<egui::Color32> {
    let h = s.trim().trim_start_matches('#');
    if h.len() != 6 {
        return None;
    }
    let n = u32::from_str_radix(h, 16).ok()?;
    Some(egui::Color32::from_rgb(
        (n >> 16) as u8,
        (n >> 8) as u8,
        n as u8,
    ))
}

#[derive(Clone)]
struct PFilter {
    kind: String,
    freq: f32,
    q: f32,
    gain: f32,
}

struct App {
    cfg: Config,
    accent: egui::Color32,
    query: String,
    show_search: bool,
    show_keys: bool,
    show_eq: bool,
    volume: f32,
    anchor: String,
    // eq
    eq_on: bool,
    eq_mode: String, // graphic | parametric
    eq_count: usize,
    eq_gains: Vec<f32>,
    pfilters: Vec<PFilter>,
    xfade_on: bool,
    xfade_secs: f32,
    // first run
    needs_setup: bool,
    setup_api: String,
    setup_passcode: String,
    setup_msg: String,
    // ui thread never blocks: commands go to a worker thread,
    // library loads in background, auth runs off-thread
    tx: mpsc::Sender<(String, Value)>,
    library: Arc<Mutex<Vec<crate::player::Track>>>,
    auth_rx: Option<mpsc::Receiver<(u16, Value, String, String)>>,
    drag_start: Option<(egui::Pos2, egui::Pos2)>, // (outer, local pointer)
}

impl App {
    fn send(&self, cmd: &str, args: Value) {
        let _ = self.tx.send((cmd.to_string(), args));
    }
    fn send_eq(&self) {
        self.send(
            "eq",
            json!({
                "v": 2, "on": self.eq_on, "mode": self.eq_mode, "gain": 0,
                "graphic": {"count": self.eq_count, "gains": self.eq_gains},
                "parametric": {"filters": self.pfilters.iter().map(|f| json!({
                    "type": f.kind, "freq": f.freq, "q": f.q, "gain": f.gain
                })).collect::<Vec<_>>()}
            }),
        );
    }
    fn resample_bands(&mut self, count: usize) {
        // curve-preserving: interpolate old gains in log-freq space
        let old_f = band_freqs(self.eq_count);
        let new_f = band_freqs(count);
        let old = self.eq_gains.clone();
        self.eq_gains = new_f
            .iter()
            .map(|f| {
                if old.is_empty() {
                    return 0.0;
                }
                let mut best = old[0];
                let mut bd = f64::MAX;
                for (i, of) in old_f.iter().enumerate() {
                    let d = (of.log10() - f.log10()).abs();
                    if d < bd {
                        bd = d;
                        best = old[i.min(old.len() - 1)];
                    }
                }
                best
            })
            .collect();
        self.eq_count = count;
    }
    fn preset(&mut self, name: &str) {
        let n = self.eq_count;
        self.eq_gains = (0..n)
            .map(|i| {
                let t = if n > 1 { i as f32 / (n - 1) as f32 } else { 0.5 };
                match name {
                    "bass" => 8.0 * (1.0 - t).powf(1.5),
                    "vocal" => 5.0 * (-((t - 0.55) * 3.0).powi(2)).exp(),
                    "lofi" => -10.0 * (t - 0.3).max(0.0) / 0.7,
                    _ => 0.0, // flat
                }
            })
            .collect();
        self.eq_on = true;
        self.send_eq();
    }
}

/// spawn the daemon half of this exe, windowless on windows.
fn spawn_daemon(cfg: &Config) {
    let fresh = std::fs::metadata(cfg.cache_dir.join("laplaya-status.json"))
        .and_then(|m| m.modified())
        .map(|t| t.elapsed().map(|e| e.as_secs() < 10).unwrap_or(false))
        .unwrap_or(false);
    if fresh {
        return;
    }
    match std::env::current_exe() {
        Ok(exe) => {
            let mut cmd = std::process::Command::new(exe);
            cmd.arg("daemon");
            #[cfg(windows)]
            {
                use std::os::windows::process::CommandExt;
                cmd.creation_flags(0x0800_0000); // CREATE_NO_WINDOW
            }
            if let Err(e) = cmd.spawn() {
                diag::fatal(&cfg.dir, &format!("could not start daemon: {e}"));
            }
        }
        Err(e) => diag::fatal(&cfg.dir, &format!("could not find own exe: {e}")),
    }
}

fn dotted(ui: &mut egui::Ui, color: egui::Color32) {
    let (rect, _) =
        ui.allocate_exact_size(egui::vec2(ui.available_width(), 6.0), egui::Sense::hover());
    let y = rect.center().y;
    let mut x = rect.left();
    while x < rect.right() {
        ui.painter().circle_filled(egui::pos2(x, y), 1.0, color);
        x += 7.0;
    }
}

impl eframe::App for App {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        let accent = self.accent;
        // alt-drag moves the bar; release snaps to nearest
        // corner/edge-center of the monitor (work area approx)
        let (alt, down, pointer, outer, monitor) = ctx.input(|i| {
            (
                i.modifiers.alt,
                i.pointer.primary_down(),
                i.pointer.interact_pos(),
                i.viewport().outer_rect,
                i.viewport().monitor_size,
            )
        });
        if alt && down {
            if let (Some(p), Some(outer)) = (pointer, outer) {
                match self.drag_start {
                    None => self.drag_start = Some((outer.min, p)),
                    Some((start_outer, start_local)) => {
                        let delta = p - start_local;
                        ctx.send_viewport_cmd(egui::ViewportCommand::OuterPosition(
                            start_outer + delta,
                        ));
                    }
                }
            }
        } else if self.drag_start.take().is_some() {
            if let (Some(outer), Some(monitor)) = (outer, monitor) {
                let size = outer.size();
                let cx = outer.center().x / monitor.x;
                let cy = outer.center().y / monitor.y;
                let x = if cx < 0.33 { 0.0 }
                    else if cx > 0.67 { monitor.x - size.x }
                    else { (monitor.x - size.x) / 2.0 };
                let y = if cy < 0.33 { 0.0 }
                    else if cy > 0.67 { monitor.y - size.y }
                    else { (monitor.y - size.y) / 2.0 };
                self.anchor = format!(
                    "{}-{}",
                    if cy < 0.33 { "top" } else if cy > 0.67 { "bottom" } else { "middle" },
                    if cx < 0.33 { "left" } else if cx > 0.67 { "right" } else { "center" }
                );
                self.cfg.write_ini("ui", "anchor", &self.anchor.clone());
                ctx.send_viewport_cmd(egui::ViewportCommand::OuterPosition(
                    egui::pos2(x, y),
                ));
            }
        }
        egui::CentralPanel::default()
            .frame(egui::Frame::none().fill(BG).inner_margin(10.0))
            .show(ctx, |ui| {
                if self.needs_setup {
                    ui.colored_label(accent, "la.playa remote -- first run");
                    dotted(ui, DIM);
                    ui.label("api base url (web url works too):");
                    ui.text_edit_singleline(&mut self.setup_api);
                    ui.label("passcode (never saved; token is):");
                    ui.add(
                        egui::TextEdit::singleline(&mut self.setup_passcode)
                            .password(true),
                    );
                    if ui.button("connect").clicked() && self.auth_rx.is_none() {
                        let (web, api_root) = derive_bases(&self.setup_api, "");
                        let mut probe = self.cfg.clone();
                        probe.base = web.clone();
                        probe.api = api_root.clone();
                        let passcode = self.setup_passcode.trim().to_string();
                        let (tx, rx) = mpsc::channel();
                        self.auth_rx = Some(rx);
                        self.setup_msg = "connecting...".into();
                        std::thread::spawn(move || {
                            let (status, data) = api(
                                &probe, "POST", "/api/player/auth",
                                Some(json!({"passcode": passcode})),
                            );
                            let _ = tx.send((status, data, web, api_root));
                        });
                    }
                    if let Some(rx) = &self.auth_rx {
                        if let Ok((status, data, web, api_root)) = rx.try_recv() {
                            self.auth_rx = None;
                            match (status, data["token"].as_str()) {
                                (200, Some(token)) => {
                                    self.cfg.write_ini("config", "api_base_url",
                                        self.setup_api.trim());
                                    self.cfg.write_ini("auth", "token", token);
                                    self.cfg.api = api_root;
                                    self.cfg.base = web;
                                    self.cfg.token = token.to_string();
                                    self.setup_passcode.clear();
                                    self.needs_setup = false;
                                    spawn_daemon(&self.cfg);
                                }
                                (401, _) => self.setup_msg = "wrong passcode".into(),
                                (0, _) => self.setup_msg =
                                    format!("could not reach {api_root}"),
                                (n, _) => self.setup_msg =
                                    format!("auth failed: http {n}"),
                            }
                        }
                    }
                    if !self.setup_msg.is_empty() {
                        ui.colored_label(egui::Color32::from_rgb(0xff, 0x6b, 0x6b), &self.setup_msg);
                    }
                    return;
                }
                let s = status(&self.cfg);
                ui.horizontal(|ui| {
                    if ui.button("|<").clicked() {
                        self.send("prev", json!({}));
                    }
                    let label = if s["is_playing"].as_bool().unwrap_or(false) {
                        "||"
                    } else {
                        ">"
                    };
                    if ui
                        .add(egui::Button::new(
                            egui::RichText::new(label).color(accent).strong(),
                        ))
                        .clicked()
                    {
                        self.send("toggle", json!({}));
                    }
                    if ui.button(">|").clicked() {
                        self.send("next", json!({}));
                    }
                    ui.vertical(|ui| {
                        ui.colored_label(
                            FG,
                            s["title"].as_str().unwrap_or("nothing playing"),
                        );
                        ui.colored_label(DIM, s["artist"].as_str().unwrap_or(""));
                    });
                    if ui.add(
                        egui::Slider::new(&mut self.volume, 0.0..=1.0)
                            .show_value(false)
                            .text("vol"),
                    ).changed() {
                        self.send("volume", json!({"level": self.volume}));
                    }
                    for (label, flag) in [
                        ("find", &mut self.show_search),
                        ("eq", &mut self.show_eq),
                        ("?", &mut self.show_keys),
                    ] {
                        let on = *flag;
                        if ui
                            .add(egui::Button::new(
                                egui::RichText::new(label)
                                    .color(if on { accent } else { DIM }),
                            ))
                            .clicked()
                        {
                            *flag = !on;
                        }
                    }
                });
                dotted(ui, DIM);
                if self.show_search {
                    let resp = ui.text_edit_singleline(&mut self.query);
                    let results: Vec<crate::player::Track> = if self.query.len() >= 2 {
                        let lib = self.library.lock().unwrap();
                        filter_library(&lib, &self.query, 12)
                            .into_iter().cloned().collect()
                    } else { Vec::new() };
                    if resp.lost_focus()
                        && ui.input(|i| i.key_pressed(egui::Key::Enter))
                    {
                        if let Some(t) = results.first() {
                            let cmd = if ui.input(|i| i.modifiers.shift) {
                                "queue"
                            } else { "play-track" };
                            self.send(cmd, json!({"track_id": t.id}));
                            self.show_search = false;
                        }
                    }
                    if self.query.len() >= 2 {
                        if results.is_empty() {
                            ui.colored_label(DIM, "no results (library syncing?)");
                        }
                        for t in &results {
                            if ui
                                .button(format!("{} -- {}", t.title, t.artist))
                                .clicked()
                            {
                                self.send("play-track",
                                    json!({"track_id": t.id}),
                                );
                                self.show_search = false;
                            }
                        }
                    }
                    dotted(ui, DIM);
                }
                if self.show_eq {
                    self.eq_panel(ui, accent);
                    dotted(ui, DIM);
                }
                if self.show_keys {
                    // separate popup window, never overlaps the bar
                    let mut open = true;
                    ctx.show_viewport_immediate(
                        egui::ViewportId::from_hash_of("laplaya-cheatsheet"),
                        egui::ViewportBuilder::default()
                            .with_title("la.playa keybinds")
                            .with_inner_size([360.0, 280.0])
                            .with_always_on_top(),
                        |ctx, _class| {
                            if ctx.input(|i| i.viewport().close_requested()) {
                                open = false;
                            }
                            egui::CentralPanel::default()
                                .frame(egui::Frame::none().fill(BG).inner_margin(12.0))
                                .show(ctx, |ui| {
                                    ui.colored_label(accent, "keybinds");
                                    dotted(ui, DIM);
                                    for (keys, _cmd, desc) in BINDS {
                                        ui.horizontal(|ui| {
                                            ui.colored_label(accent, *keys);
                                            ui.colored_label(DIM, *desc);
                                        });
                                    }
                                });
                        },
                    );
                    if !open {
                        self.show_keys = false;
                    }
                }
                ui.colored_label(
                    DIM,
                    format!("anchor: {} (alt-drag, snaps to edges)", self.anchor),
                );
            });
        ctx.request_repaint_after(std::time::Duration::from_millis(500));
    }
}

impl App {
    fn eq_panel(&mut self, ui: &mut egui::Ui, accent: egui::Color32) {
        ui.horizontal(|ui| {
            let label = if self.eq_on { "eq: ON" } else { "eq: off" };
            if ui
                .add(egui::Button::new(
                    egui::RichText::new(label)
                        .color(if self.eq_on { accent } else { DIM })
                        .strong(),
                ))
                .clicked()
            {
                self.eq_on = !self.eq_on;
                self.send_eq();
            }
            for mode in ["graphic", "parametric"] {
                if ui
                    .add(egui::Button::new(egui::RichText::new(mode).color(
                        if self.eq_mode == mode { accent } else { DIM },
                    )))
                    .clicked()
                {
                    self.eq_mode = mode.into();
                    self.eq_on = true;
                    self.send_eq();
                }
            }
            if ui
                .add(egui::Button::new(egui::RichText::new(
                    if self.xfade_on { "xfade: ON" } else { "xfade: off" },
                ).color(if self.xfade_on { accent } else { DIM })))
                .clicked()
            {
                self.xfade_on = !self.xfade_on;
                self.send("crossfade",
                    json!({"on": self.xfade_on, "secs": self.xfade_secs}),
                );
            }
            if ui.add(egui::Slider::new(&mut self.xfade_secs, 0.0..=12.0).text("s")).changed() {
                self.send("crossfade",
                    json!({"on": self.xfade_on, "secs": self.xfade_secs}));
            }
        });
        // response curve: gains interpolated in log-freq space
        let (rect, _) = ui.allocate_exact_size(
            egui::vec2(ui.available_width(), 64.0),
            egui::Sense::hover(),
        );
        let painter = ui.painter_at(rect);
        painter.rect_filled(rect, 2.0, PANEL);
        let mid = rect.center().y;
        painter.line_segment(
            [egui::pos2(rect.left(), mid), egui::pos2(rect.right(), mid)],
            egui::Stroke::new(1.0_f32, DIM),
        );
        let gains: Vec<f32> = if self.eq_mode == "parametric" {
            (0..=48)
                .map(|i| {
                    let f = 20.0f32 * (1000.0f32).powf(i as f32 / 48.0);
                    self.pfilters
                        .iter()
                        .map(|pf| {
                            let d = (f.log10() - pf.freq.log10()) * pf.q.max(0.1);
                            pf.gain * (-d * d).exp()
                        })
                        .sum()
                })
                .collect()
        } else {
            self.eq_gains.clone()
        };
        if gains.len() > 1 {
            let pts: Vec<egui::Pos2> = gains
                .iter()
                .enumerate()
                .map(|(i, g)| {
                    egui::pos2(
                        rect.left() + rect.width() * i as f32 / (gains.len() - 1) as f32,
                        mid - g.clamp(-18.0, 18.0) / 18.0 * (rect.height() / 2.0 - 4.0),
                    )
                })
                .collect();
            painter.add(egui::Shape::line(
                pts,
                egui::Stroke::new(2.0_f32, if self.eq_on { accent } else { DIM }),
            ));
        }
        if self.eq_mode == "graphic" {
            ui.horizontal(|ui| {
                ui.colored_label(DIM, "bands:");
                for n in [3usize, 5, 10, 15, 31] {
                    if ui
                        .add(egui::Button::new(egui::RichText::new(n.to_string()).color(
                            if self.eq_count == n { accent } else { DIM },
                        )))
                        .clicked()
                    {
                        self.resample_bands(n);
                        self.eq_on = true;
                        self.send_eq();
                    }
                }
                for preset in ["flat", "bass", "vocal", "lofi"] {
                    if ui.button(preset).clicked() {
                        self.preset(preset);
                    }
                }
            });
            let freqs = band_freqs(self.eq_count);
            ui.horizontal(|ui| {
                let mut changed = false;
                for (i, g) in self.eq_gains.iter_mut().enumerate() {
                    ui.vertical(|ui| {
                        changed |= ui
                            .add(
                                egui::Slider::new(g, -12.0..=12.0)
                                    .vertical()
                                    .show_value(false),
                            )
                            .changed();
                        ui.colored_label(DIM, format!("{:+.0}", g));
                        ui.colored_label(
                            DIM,
                            if freqs[i] >= 1000.0 {
                                format!("{:.0}k", freqs[i] / 1000.0)
                            } else {
                                format!("{:.0}", freqs[i])
                            },
                        );
                    });
                }
                if changed {
                    self.eq_on = true;
                    self.send_eq();
                }
            });
        } else {
            let kinds = ["peaking", "lowshelf", "highshelf", "lowpass", "highpass", "notch"];
            let mut changed = false;
            let mut remove: Option<usize> = None;
            for (i, pf) in self.pfilters.iter_mut().enumerate() {
                ui.horizontal(|ui| {
                    egui::ComboBox::from_id_salt(i)
                        .selected_text(&pf.kind)
                        .show_ui(ui, |ui| {
                            for k in kinds {
                                if ui.selectable_value(&mut pf.kind, k.to_string(), k).changed() {
                                    changed = true;
                                }
                            }
                        });
                    changed |= ui
                        .add(egui::Slider::new(&mut pf.freq, 20.0..=20000.0).logarithmic(true).text("hz"))
                        .changed();
                    changed |= ui.add(egui::Slider::new(&mut pf.q, 0.1..=18.0).text("q")).changed();
                    changed |= ui
                        .add(egui::Slider::new(&mut pf.gain, -18.0..=18.0).text("db"))
                        .changed();
                    if ui.button("x").clicked() {
                        remove = Some(i);
                    }
                });
            }
            if let Some(i) = remove {
                self.pfilters.remove(i);
                changed = true;
            }
            if ui.button("+ filter").clicked() {
                self.pfilters.push(PFilter {
                    kind: "peaking".into(),
                    freq: 1000.0,
                    q: 0.9,
                    gain: 0.0,
                });
                changed = true;
            }
            if changed {
                self.eq_on = true;
                self.send_eq();
            }
        }
    }
}

pub fn run(cfg: Config) -> i32 {
    let needs_setup = cfg.token.is_empty();
    if !needs_setup {
        spawn_daemon(&cfg);
    }
    let anchor = cfg
        .ini_value("ui", "anchor")
        .unwrap_or_else(|| "bottom-right".into());
    let accent = cfg
        .ini_value("ui", "accent")
        .and_then(|s| parse_hex(&s))
        .unwrap_or_else(|| egui::Color32::from_rgb(0x7c, 0xfc, 0x9a));
    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_inner_size(if needs_setup { [560.0, 280.0] } else { [640.0, 420.0] })
            .with_decorations(false)
            .with_always_on_top()
            .with_title("la.playa remote"),
        ..Default::default()
    };
    let setup_api = cfg.api.clone();
    // command worker: send_local can block 800ms; ui never does
    let (tx, rx) = mpsc::channel::<(String, Value)>();
    {
        let cfg2 = cfg.clone();
        std::thread::spawn(move || {
            while let Ok((cmd, args)) = rx.recv() {
                send_local(&cfg2, &cmd, args);
            }
        });
    }
    let library = Arc::new(Mutex::new(Vec::new()));
    {
        let cfg3 = cfg.clone();
        let lib = library.clone();
        std::thread::spawn(move || {
            let tracks = load_library(&cfg3, false);
            *lib.lock().unwrap() = tracks;
        });
    }
    let app = App {
        cfg,
        accent,
        query: String::new(),
        show_search: false,
        show_keys: false,
        show_eq: false,
        volume: 0.8,
        anchor,
        eq_on: false,
        eq_mode: "graphic".into(),
        eq_count: 10,
        eq_gains: vec![0.0; 10],
        pfilters: vec![
            PFilter { kind: "lowshelf".into(), freq: 200.0, q: 0.707, gain: 0.0 },
            PFilter { kind: "peaking".into(), freq: 1000.0, q: 0.9, gain: 0.0 },
            PFilter { kind: "highshelf".into(), freq: 4000.0, q: 0.707, gain: 0.0 },
        ],
        xfade_on: false,
        xfade_secs: 4.0,
        needs_setup,
        setup_api,
        setup_passcode: String::new(),
        setup_msg: String::new(),
        tx,
        library,
        auth_rx: None,
        drag_start: None,
    };
    match eframe::run_native(
        "la.playa remote",
        options,
        Box::new(move |cc| {
            let mut style = (*cc.egui_ctx.style()).clone();
            style.visuals = egui::Visuals::dark();
            style.visuals.panel_fill = BG;
            style.visuals.window_fill = BG;
            style.visuals.extreme_bg_color = PANEL;
            style.visuals.widgets.inactive.bg_fill = PANEL;
            style.visuals.widgets.hovered.bg_fill = PANEL;
            style.visuals.selection.bg_fill = accent;
            style.override_font_id = Some(egui::FontId::monospace(13.0));
            cc.egui_ctx.set_style(style);
            Ok(Box::new(app))
        }),
    ) {
        Ok(()) => 0,
        Err(e) => {
            diag::fatal(
                &std::env::current_exe()
                    .ok()
                    .and_then(|p| p.parent().map(|d| d.to_path_buf()))
                    .unwrap_or_else(|| std::path::PathBuf::from(".")),
                &format!("ui error: {e}"),
            );
            1
        }
    }
}
