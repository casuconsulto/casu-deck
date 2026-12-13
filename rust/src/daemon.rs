//! the desktop session, native. no browser, no powershell.
//! registers sid/class/label from config, polls api commands
//! (target=desktop), heartbeats now, counts plays at 30s listened.
//! audio: symphonia decode via rodio; track downloaded to cache
//! file first so seek is reliable (streaming seek is not).
//! local control: json lines over 127.0.0.1:control_port, same
//! {cmd,args} shape as the ps1 named pipe.

use crate::config::Config;
use crate::eq::{EqSource, EqState};
use crate::player::{resolve_next, Track};
use std::sync::{Arc, Mutex};
use serde_json::{json, Value};
use std::collections::HashMap;
use std::io::{BufRead, BufReader, Read, Write};
use std::sync::mpsc::{channel, Receiver, Sender};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

pub struct Cmd {
    pub cmd: String,
    pub args: Value,
}

struct State {
    queue: Vec<Track>,
    index: i64,
    playing: bool,
    volume: f32,
    muted: bool,
    shuffle: bool,
    repeat: String,
    position: f64,
    duration: f64,
    listened: f64,
    counted: bool,
    started_at: String,
    library: HashMap<String, Track>,
    eq: Arc<Mutex<EqState>>,
    xfade_on: bool,
    xfade_secs: f64,
    active_deck: usize,
    fade: Option<(usize, usize, Instant, f64)>,
}

fn log(cfg: &Config, msg: &str) {
    let line = format!("[{}] {}\n", iso_now(), msg);
    eprint!("{line}");
    let path = cfg.cache_dir.join("laplaya-daemon.log");
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(path) {
        let _ = f.write_all(line.as_bytes());
    }
}

pub fn iso_now() -> String {
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);
    // civil-from-days, no chrono dependency for one timestamp
    let days = (secs / 86400) as i64;
    let rem = secs % 86400;
    let (h, m, s) = (rem / 3600, (rem % 3600) / 60, rem % 60);
    let z = days + 719468;
    let era = if z >= 0 { z } else { z - 146096 } / 146097;
    let doe = z - era * 146097;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let y = yoe + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let mo = if mp < 10 { mp + 3 } else { mp - 9 };
    let y = if mo <= 2 { y + 1 } else { y };
    format!("{y:04}-{mo:02}-{d:02}T{h:02}:{m:02}:{s:02}.000Z")
}

pub fn api(cfg: &Config, method: &str, path: &str, body: Option<Value>) -> (u16, Value) {
    // path is written /api/player/...; cfg.api is the resolved
    // api root (derived from web base, or api_base_url primary)
    let suffix = path.strip_prefix("/api/player").unwrap_or(path);
    let url = format!("{}{}", cfg.api, suffix);
    let req = ureq::request(method, &url).timeout(Duration::from_secs(15));
    let resp = match body {
        Some(b) => req.send_json(b),
        None => req.call(),
    };
    match resp {
        Ok(r) => {
            let status = r.status();
            (status, r.into_json().unwrap_or(Value::Null))
        }
        Err(ureq::Error::Status(status, r)) => {
            (status, r.into_json().unwrap_or(Value::Null))
        }
        Err(_) => (0, Value::Null),
    }
}

pub fn load_library(cfg: &Config, force: bool) -> Vec<Track> {
    let cache = cfg.cache_dir.join("data-cache.json");
    let stale = force
        || std::fs::metadata(&cache)
            .and_then(|m| m.modified())
            .map(|t| {
                t.elapsed()
                    .map(|e| e.as_secs() >= cfg.cache_hours * 3600)
                    .unwrap_or(true)
            })
            .unwrap_or(true);
    if stale {
        // library sync for local search/filtering (the ps1
        // Invoke-WebRequest). an api search service would remove
        // this; noted in spec, not built.
        if let Ok(resp) = ureq::get(&format!("{}/data.json", cfg.base))
            .timeout(Duration::from_secs(60))
            .call()
        {
            let mut buf = Vec::new();
            if resp.into_reader().read_to_end(&mut buf).is_ok() && !buf.is_empty() {
                let _ = std::fs::write(&cache, &buf);
            }
        }
    }
    std::fs::read_to_string(&cache)
        .ok()
        .and_then(|s| serde_json::from_str::<Vec<Track>>(&s).ok())
        .unwrap_or_default()
}

fn heartbeat(cfg: &Config, st: &State) {
    let Some(t) = st.queue.get(st.index.max(0) as usize) else { return };
    if st.index < 0 || cfg.token.is_empty() {
        return;
    }
    let (status, _) = api(
        cfg,
        "POST",
        "/api/player/now",
        Some(json!({
            "track_id": t.id, "title": t.title, "artist": t.artist,
            "is_playing": st.playing,
            "position": (st.position * 10.0).round() / 10.0,
            "duration": (st.duration * 10.0).round() / 10.0,
            "started_at": st.started_at,
            "sid": cfg.session_id, "oztoken": cfg.token,
            "device_class": cfg.session_class, "label": cfg.session_label,
            "queue_position": st.index + 1, "queue_total": st.queue.len(),
            "shuffle": st.shuffle, "repeat": st.repeat,
        })),
    );
    if status != 200 {
        log(cfg, &format!("heartbeat rejected ({status})"));
    }
}

fn write_status(cfg: &Config, st: &State) {
    let t = if st.index >= 0 {
        st.queue.get(st.index as usize)
    } else {
        None
    };
    let status = json!({
        "ok": true, "daemon": true, "engine": "rust",
        "title": t.map(|t| t.title.as_str()).unwrap_or(""),
        "artist": t.map(|t| t.artist.as_str()).unwrap_or(""),
        "track_id": t.map(|t| t.id.as_str()).unwrap_or(""),
        "is_playing": st.playing, "stale": false,
        "position": (st.position * 10.0).round() / 10.0,
        "duration": (st.duration * 10.0).round() / 10.0,
        "volume": st.volume, "muted": st.muted,
        "shuffle": st.shuffle, "repeat": st.repeat,
        "queue_position": st.index + 1, "queue_total": st.queue.len(),
        "queue": st.queue.iter().take(100).map(|t| json!({
            "id": t.id, "title": t.title, "artist": t.artist
        })).collect::<Vec<_>>(),
        "index": st.index,
        "updated_at": iso_now(),
    });
    let _ = std::fs::write(
        cfg.cache_dir.join("laplaya-status.json"),
        status.to_string(),
    );
}

pub fn run(cfg: Config) -> i32 {
    let (tx, rx): (Sender<Cmd>, Receiver<Cmd>) = channel();

    // local control channel
    {
        let tx = tx.clone();
        let port = cfg.control_port;
        std::thread::spawn(move || {
            let listener = match std::net::TcpListener::bind(("127.0.0.1", port)) {
                Ok(l) => l,
                Err(e) => {
                    // gui-subsystem exe: no console, log file only
                    crate::diag::log_line(
                        &std::env::current_exe()
                            .ok()
                            .and_then(|p| p.parent().map(|d| d.to_path_buf()))
                            .unwrap_or_else(|| std::path::PathBuf::from(".")),
                        &format!("control port {port} busy (daemon already running?): {e}"),
                    );
                    std::process::exit(1);
                }
            };
            for stream in listener.incoming().flatten() {
                let tx = tx.clone();
                std::thread::spawn(move || {
                    let mut reader = BufReader::new(stream.try_clone().unwrap());
                    let mut line = String::new();
                    if reader.read_line(&mut line).is_ok() {
                        if let Ok(v) = serde_json::from_str::<Value>(&line) {
                            let _ = tx.send(Cmd {
                                cmd: v["cmd"].as_str().unwrap_or("").to_string(),
                                args: v["args"].clone(),
                            });
                        }
                    }
                    let mut w = stream;
                    let _ = w.write_all(b"{\"ok\":true}\n");
                });
            }
        });
    }

    // api command poll (remote senders: mcp, /remote/, phone)
    {
        let tx = tx.clone();
        let cfg2 = cfg.clone();
        std::thread::spawn(move || loop {
            if !cfg2.token.is_empty() {
                let path = format!(
                    "/api/player/command?oztoken={}&sid={}&class={}&label={}",
                    cfg2.token, cfg2.session_id, cfg2.session_class, cfg2.session_label
                );
                let (status, data) = api(&cfg2, "GET", &path, None);
                if status == 401 {
                    log(&cfg2, "command poll 401: token expired?");
                }
                if let Some(cmds) = data["cmds"].as_array() {
                    for c in cmds {
                        if let Some(cmd) = c["cmd"].as_str() {
                            let _ = tx.send(Cmd {
                                cmd: cmd.to_string(),
                                args: c["args"].clone(),
                            });
                        }
                    }
                }
            }
            std::thread::sleep(Duration::from_millis(cfg2.poll_ms));
        });
    }

    // audio engine
    let (_stream, handle) = match rodio::OutputStream::try_default() {
        Ok(v) => v,
        Err(e) => {
            log(&cfg, &format!("no audio output: {e}"));
            return 1;
        }
    };
    let decks: [rodio::Sink; 2] = [
        rodio::Sink::try_new(&handle).expect("sink"),
        rodio::Sink::try_new(&handle).expect("sink"),
    ];

    let mut st = State {
        queue: Vec::new(),
        index: -1,
        playing: false,
        volume: 0.8,
        muted: false,
        shuffle: false,
        repeat: "off".into(),
        position: 0.0,
        duration: 0.0,
        listened: 0.0,
        counted: false,
        started_at: String::new(),
        library: load_library(&cfg, false)
            .into_iter()
            .map(|t| (t.id.clone(), t))
            .collect(),
        eq: Arc::new(Mutex::new(
            cfg.ini_value("audio", "eq_json")
                .and_then(|j| serde_json::from_str::<EqState>(&j).ok())
                .unwrap_or_default()
                .sanitized(),
        )),
        xfade_on: cfg.ini_value("audio", "crossfade_on").as_deref() == Some("1"),
        xfade_secs: cfg
            .ini_value("audio", "crossfade_secs")
            .and_then(|v| v.parse().ok())
            .unwrap_or(4.0),
        active_deck: 0,
        fade: None,
    };
    log(&cfg, "daemon up: desktop session, rust engine, no browser involved");
    write_status(&cfg, &st);

    let mut last_tick = Instant::now();
    let mut last_heartbeat = Instant::now();
    let mut last_status = Instant::now();
    let mut track_started: Option<Instant> = None;
    let mut paused_accum = Duration::ZERO;
    let mut pause_began: Option<Instant> = None;

    loop {
        // drain commands
        while let Ok(c) = rx.try_recv() {
            apply(&cfg, &mut st, &decks, &c, &mut track_started, &mut paused_accum, &mut pause_began);
        }
        let now = Instant::now();
        let dt = now.duration_since(last_tick).as_secs_f64();
        last_tick = now;
        if st.playing {
            st.position += dt;
            st.listened += dt;
            if !st.counted && st.listened >= 30.0 {
                st.counted = true;
                if let Some(t) = st.queue.get(st.index.max(0) as usize) {
                    let (status, _) = api(&cfg, "POST", "/api/player/play", Some(json!({
                        "track_id": t.id,
                        "listened_seconds": st.listened as i64,
                        "sid": cfg.session_id, "oztoken": cfg.token,
                    })));
                    log(&cfg, &format!("play counted: {} (api {status})", t.title));
                }
            }
            // natural crossfade: start next when remaining <= fade
            if st.xfade_on && st.fade.is_none() && st.duration > 0.0
                && st.duration - st.position <= st.xfade_secs
                && st.repeat != "one" && st.queue.len() > 1 {
                let rand = (SystemTime::now().duration_since(UNIX_EPOCH)
                    .map(|d| d.subsec_nanos()).unwrap_or(0) % 10000) as f64 / 10000.0;
                if let Some(n) = resolve_next(st.queue.len(), st.index, &st.repeat, st.shuffle, rand) {
                    play_index(&cfg, &mut st, &decks, n, &mut track_started, &mut paused_accum, &mut pause_began);
                }
            }
            if decks[st.active_deck].empty() && st.index >= 0 && st.fade.is_none() {
                // track ended
                let rand = (SystemTime::now()
                    .duration_since(UNIX_EPOCH)
                    .map(|d| d.subsec_nanos())
                    .unwrap_or(0) % 10000) as f64
                    / 10000.0;
                match resolve_next(st.queue.len(), st.index, &st.repeat, st.shuffle, rand) {
                    Some(n) => play_index(&cfg, &mut st, &decks, n, &mut track_started, &mut paused_accum, &mut pause_began),
                    None => {
                        st.playing = false;
                        heartbeat(&cfg, &st);
                    }
                }
            }
        }
        if let Some((out_d, in_d, start, dur)) = st.fade {
            let t = (now.duration_since(start).as_secs_f64() / dur).clamp(0.0, 1.0);
            let master = if st.muted { 0.0 } else { st.volume };
            // equal-power cos/sin, same as web
            decks[out_d].set_volume(master * ((1.0 - t) * std::f64::consts::FRAC_PI_2).cos() as f32);
            decks[in_d].set_volume(master * (t * std::f64::consts::FRAC_PI_2).sin() as f32);
            if t >= 1.0 {
                decks[out_d].stop();
                st.fade = None;
            }
        }
        if now.duration_since(last_heartbeat).as_millis() as u64 >= cfg.heartbeat_ms {
            last_heartbeat = now;
            heartbeat(&cfg, &st);
        }
        if now.duration_since(last_status).as_millis() >= 1000 {
            last_status = now;
            write_status(&cfg, &st);
        }
        std::thread::sleep(Duration::from_millis(100));
    }
}

fn play_index(
    cfg: &Config,
    st: &mut State,
    decks: &[rodio::Sink; 2],
    i: usize,
    track_started: &mut Option<Instant>,
    paused_accum: &mut Duration,
    pause_began: &mut Option<Instant>,
) {
    let Some(t) = st.queue.get(i).cloned() else { return };
    st.index = i as i64;
    st.started_at = iso_now();
    st.listened = 0.0;
    st.counted = false;
    st.position = 0.0;
    st.duration = t.duration_ms.unwrap_or(0.0) / 1000.0;
    // cache-to-temp: download whole track, decode from file.
    // streaming http + seek is unreliable; files are a few mb.
    let ext = t.audio_url.rsplit('.').next().unwrap_or("mp3");
    let path = cfg.cache_dir.join(format!("laplaya-track.{}", &ext[..ext.len().min(5)]));
    let downloaded = ureq::get(&t.audio_url)
        .timeout(Duration::from_secs(120))
        .call()
        .ok()
        .and_then(|r| {
            let mut buf = Vec::new();
            r.into_reader().read_to_end(&mut buf).ok().map(|_| buf)
        })
        .filter(|b| !b.is_empty())
        .map(|b| std::fs::write(&path, b).is_ok())
        .unwrap_or(false);
    let was_playing = st.playing && st.fade.is_none();
    let in_deck = if was_playing && st.xfade_on { 1 - st.active_deck } else { st.active_deck };
    if !(was_playing && st.xfade_on) {
        decks[0].stop();
        decks[1].stop();
    } else {
        decks[in_deck].stop();
    }
    if downloaded {
        if let Ok(file) = std::fs::File::open(&path) {
            if let Ok(decoder) = rodio::Decoder::new(BufReader::new(file)) {
                decks[in_deck].append(EqSource::new(rodio::Source::convert_samples::<f32>(decoder), st.eq.clone()));
                let master = if st.muted { 0.0 } else { st.volume };
                if was_playing && st.xfade_on && st.xfade_secs > 0.0 {
                    decks[in_deck].set_volume(0.0);
                    st.fade = Some((st.active_deck, in_deck, Instant::now(), st.xfade_secs));
                } else {
                    decks[in_deck].set_volume(master);
                }
                st.active_deck = in_deck;
                decks[in_deck].play();
                st.playing = true;
                *track_started = Some(Instant::now());
                *paused_accum = Duration::ZERO;
                *pause_began = None;
                log(cfg, &format!("playing: {} -- {}", t.title, t.artist));
                heartbeat(cfg, st);
                write_status(cfg, st);
                return;
            }
        }
    }
    log(cfg, &format!("media failed: {} ({})", t.title, t.audio_url));
    st.playing = false;
    write_status(cfg, st);
}

fn apply(
    cfg: &Config,
    st: &mut State,
    decks: &[rodio::Sink; 2],
    c: &Cmd,
    track_started: &mut Option<Instant>,
    paused_accum: &mut Duration,
    pause_began: &mut Option<Instant>,
) {
    let a = &c.args;
    match c.cmd.as_str() {
        "play" => { decks[st.active_deck].play(); st.playing = true; }
        "pause" => { decks[st.active_deck].pause(); st.playing = false; }
        "toggle" => {
            st.playing = !st.playing;
            if st.playing { decks[st.active_deck].play() } else { decks[st.active_deck].pause() }
        }
        "stop" => { decks[0].stop(); decks[1].stop(); st.fade = None; st.playing = false; st.position = 0.0; }
        "next" => {
            let rand = (SystemTime::now().duration_since(UNIX_EPOCH)
                .map(|d| d.subsec_nanos()).unwrap_or(0) % 10000) as f64 / 10000.0;
            if let Some(n) = resolve_next(st.queue.len(), st.index, &st.repeat, st.shuffle, rand) {
                play_index(cfg, st, decks, n, track_started, paused_accum, pause_began);
            }
        }
        "prev" => {
            if st.position > 3.0 || st.index <= 0 {
                if st.index >= 0 {
                    play_index(cfg, st, decks, st.index as usize, track_started, paused_accum, pause_began);
                }
            } else {
                play_index(cfg, st, decks, (st.index - 1) as usize, track_started, paused_accum, pause_began);
            }
        }
        "seek" => {
            let target = if let Some(p) = a["position"].as_f64() {
                Some(p)
            } else {
                a["seconds"].as_f64().map(|s| (st.position + s).max(0.0))
            };
            if let Some(t) = target {
                if decks[st.active_deck].try_seek(Duration::from_secs_f64(t.max(0.0))).is_ok() {
                    st.position = t;
                }
            }
        }
        "volume" => {
            if let Some(level) = a["level"].as_f64() {
                st.volume = level.clamp(0.0, 1.0) as f32;
                if !st.muted { decks[st.active_deck].set_volume(st.volume); }
            }
        }
        "mute" => {
            st.muted = a["muted"].as_bool().unwrap_or(!st.muted);
            decks[st.active_deck].set_volume(if st.muted { 0.0 } else { st.volume });
        }
        "shuffle" => st.shuffle = a["on"].as_bool().unwrap_or(!st.shuffle),
        "repeat" => {
            st.repeat = a["mode"].as_str().map(|s| s.to_string()).unwrap_or_else(|| {
                match st.repeat.as_str() {
                    "off" => "all".into(),
                    "all" => "one".into(),
                    _ => "off".into(),
                }
            });
        }
        "play-track" | "queue" => {
            let id = a["track_id"].as_str().unwrap_or("");
            if !st.library.contains_key(id) {
                st.library = load_library(cfg, true)
                    .into_iter().map(|t| (t.id.clone(), t)).collect();
            }
            match st.library.get(id).cloned() {
                Some(t) => {
                    if c.cmd == "play-track" {
                        st.queue = vec![t];
                        play_index(cfg, st, decks, 0, track_started, paused_accum, pause_began);
                    } else if a["next"].as_bool().unwrap_or(false) && st.index >= 0 {
                        st.queue.insert((st.index + 1) as usize, t);
                    } else {
                        st.queue.push(t);
                        if st.index < 0 {
                            play_index(cfg, st, decks, 0, track_started, paused_accum, pause_began);
                        }
                    }
                }
                None => log(cfg, &format!("unknown track_id: {id}")),
            }
        }
        "eq" => {
            // args = eqV2 state json (same shape as web localstorage)
            if let Ok(state) = serde_json::from_value::<EqState>(a.clone()) {
                let state = state.sanitized();
                cfg.write_ini("audio", "eq_json", &serde_json::to_string(&state).unwrap_or_default());
                *st.eq.lock().unwrap() = state;
            }
        }
        "crossfade" => {
            if let Some(on) = a["on"].as_bool() {
                st.xfade_on = on;
                cfg.write_ini("audio", "crossfade_on", if on { "1" } else { "0" });
            }
            if let Some(secs) = a["secs"].as_f64() {
                st.xfade_secs = secs.clamp(0.0, 12.0);
                cfg.write_ini("audio", "crossfade_secs", &st.xfade_secs.to_string());
            }
        }
        _ => {}
    }
    write_status(cfg, st);
}
