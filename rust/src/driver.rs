//! cli over api + local control channel; json stdout, exit 2 =
//! unauthorized. same verbs as laplaya-driver.ps1. tui is a thin
//! terminal client over the same channel (protocol test).

use crate::config::Config;
use crate::daemon::{api, load_library};
use crate::player::filter_library;
use serde_json::{json, Value};
use std::io::{BufRead, Read, Write};

pub fn send_local(cfg: &Config, cmd: &str, args: Value) -> bool {
    let Ok(mut stream) =
        std::net::TcpStream::connect(("127.0.0.1", cfg.control_port))
    else {
        return false;
    };
    let _ = stream.set_read_timeout(Some(std::time::Duration::from_millis(800)));
    let line = json!({"cmd": cmd, "args": args}).to_string() + "\n";
    if stream.write_all(line.as_bytes()).is_err() {
        return false;
    }
    let mut resp = String::new();
    let _ = stream.read_to_string(&mut resp);
    resp.contains("\"ok\":true")
}

pub fn status(cfg: &Config) -> Value {
    std::fs::read_to_string(cfg.cache_dir.join("laplaya-status.json"))
        .ok()
        .and_then(|s| serde_json::from_str(&s).ok())
        .unwrap_or_else(|| json!({"ok": false, "daemon": false}))
}

pub fn run(cfg: &Config, args: &[String]) -> i32 {
    let verb = args.first().map(|s| s.as_str()).unwrap_or("help");
    match verb {
        "auth" => {
            // passcode from stdin, never argv (process list), never saved
            eprint!("la.playa passcode: ");
            let mut passcode = String::new();
            let _ = std::io::stdin().lock().read_line(&mut passcode);
            let (status, data) = api(
                cfg,
                "POST",
                "/api/player/auth",
                Some(json!({"passcode": passcode.trim()})),
            );
            if status == 200 {
                if let Some(token) = data["token"].as_str() {
                    cfg.write_ini("auth", "token", token);
                    println!("{}", json!({"ok": true}));
                    return 0;
                }
            }
            println!("{}", json!({"ok": false, "status": status}));
            2
        }
        "auth-status" => {
            println!("{}", json!({"ok": !cfg.token.is_empty()}));
            if cfg.token.is_empty() { 2 } else { 0 }
        }
        "now" => {
            println!("{}", status(cfg));
            0
        }
        "daemon-check" => {
            let fresh = std::fs::metadata(cfg.cache_dir.join("laplaya-status.json"))
                .and_then(|m| m.modified())
                .map(|t| t.elapsed().map(|e| e.as_secs() < 10).unwrap_or(false))
                .unwrap_or(false);
            println!("{}", json!({"ok": fresh, "daemon": fresh}));
            if fresh { 0 } else { 1 }
        }
        "command" => {
            let cmd = args.get(1).map(|s| s.as_str()).unwrap_or("");
            let extra: Value = args
                .get(2)
                .and_then(|s| serde_json::from_str(s).ok())
                .unwrap_or(json!({}));
            let ok = send_local(cfg, cmd, extra);
            println!("{}", json!({"ok": ok, "via": "local"}));
            if ok { 0 } else { 1 }
        }
        "play" | "queue" => {
            let id = args.get(1).map(|s| s.as_str()).unwrap_or("");
            let cmd = if verb == "play" { "play-track" } else { "queue" };
            let ok = send_local(cfg, cmd, json!({"track_id": id}));
            println!("{}", json!({"ok": ok}));
            if ok { 0 } else { 1 }
        }
        "eq" | "crossfade" => {
            // laplaya eq '<eqV2 json>' | laplaya crossfade '{"on":true,"secs":4}'
            let payload: Value = args.get(1)
                .and_then(|s| serde_json::from_str(s).ok())
                .unwrap_or(json!({}));
            let ok = send_local(cfg, verb, payload);
            println!("{}", json!({"ok": ok}));
            if ok { 0 } else { 1 }
        }
        "search" => {
            let query = args[1..].join(" ");
            let tracks = load_library(cfg, false);
            let results: Vec<Value> = filter_library(&tracks, &query, 50)
                .iter()
                .map(|t| json!({"id": t.id, "title": t.title, "artist": t.artist}))
                .collect();
            println!("{}", json!({"ok": true, "results": results}));
            0
        }
        _ => {
            eprintln!("laplaya daemon|ui|tui|auth|auth-status|now|command <cmd> [json]|play <id>|queue <id>|search <q>|daemon-check");
            2
        }
    }
}

pub fn tui(cfg: &Config) -> i32 {
    // minimal line tui: status + single-letter commands.
    // if this feels clumsy, the protocol is wrong (oz, dec 13).
    println!("laplaya tui -- p play/pause  n next  b prev  s stop  q quit  /query search");
    let stdin = std::io::stdin();
    for line in stdin.lock().lines() {
        let Ok(line) = line else { break };
        let line = line.trim();
        match line {
            "q" => break,
            "p" => { send_local(cfg, "toggle", json!({})); }
            "n" => { send_local(cfg, "next", json!({})); }
            "b" => { send_local(cfg, "prev", json!({})); }
            "s" => { send_local(cfg, "stop", json!({})); }
            _ if line.starts_with('/') => {
                let tracks = load_library(cfg, false);
                for t in filter_library(&tracks, &line[1..], 20) {
                    println!("{}  {} -- {}", t.id, t.title, t.artist);
                }
                continue;
            }
            _ => {}
        }
        let s = status(cfg);
        println!(
            "{} {} -- {} [{}/{}]",
            if s["is_playing"].as_bool().unwrap_or(false) { ">" } else { "||" },
            s["title"].as_str().unwrap_or(""),
            s["artist"].as_str().unwrap_or(""),
            s["queue_position"],
            s["queue_total"]
        );
    }
    0
}
