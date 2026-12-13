//! config: same ini + env keys as the powershell form, so an
//! existing laplaya-remote.ini just works. env wins, then ini
//! [config], then default. nothing deployment-specific hardcoded
//! beyond defaults; self-hosters fill in player_base_url + token.

use std::collections::HashMap;
use std::path::PathBuf;

#[derive(Debug, Clone)]
pub struct Config {
    pub dir: PathBuf,
    pub base: String,
    pub token: String,
    pub cache_dir: PathBuf,
    pub session_id: String,
    pub session_label: String,
    pub session_class: String,
    pub poll_ms: u64,
    pub heartbeat_ms: u64,
    pub cache_hours: u64,
    pub control_port: u16,
    ini: HashMap<(String, String), String>,
}

pub fn parse_ini(text: &str) -> HashMap<(String, String), String> {
    let mut out = HashMap::new();
    let mut section = String::new();
    for line in text.lines() {
        let t = line.trim();
        if t.is_empty() || t.starts_with(';') || t.starts_with('#') {
            continue;
        }
        if t.starts_with('[') && t.ends_with(']') {
            section = t[1..t.len() - 1].trim().to_string();
            continue;
        }
        if let Some((k, v)) = t.split_once('=') {
            out.insert(
                (section.clone(), k.trim().to_string()),
                v.trim().to_string(),
            );
        }
    }
    out
}

impl Config {
    pub fn load() -> Config {
        // ini lives beside the exe, or LAPLAYA_DIR, or cwd
        let dir = std::env::var("LAPLAYA_DIR")
            .map(PathBuf::from)
            .unwrap_or_else(|_| {
                std::env::current_exe()
                    .ok()
                    .and_then(|p| p.parent().map(|d| d.to_path_buf()))
                    .unwrap_or_else(|| PathBuf::from("."))
            });
        let ini_text =
            std::fs::read_to_string(dir.join("laplaya-remote.ini")).unwrap_or_default();
        let ini = parse_ini(&ini_text);
        let get = |env: &str, key: &str, default: &str| -> String {
            if let Ok(v) = std::env::var(env) {
                if !v.is_empty() {
                    return v;
                }
            }
            ini.get(&("config".into(), key.into()))
                .cloned()
                .filter(|v| !v.is_empty())
                .unwrap_or_else(|| default.to_string())
        };
        let get_int = |env: &str, key: &str, default: u64| -> u64 {
            get(env, key, "")
                .parse::<u64>()
                .ok()
                .filter(|n| *n > 0)
                .unwrap_or(default)
        };
        let cache_dir = {
            let c = get("LAPLAYA_CACHE_DIR", "cache_dir", "");
            if c.is_empty() {
                dir.clone()
            } else {
                PathBuf::from(c)
            }
        };
        Config {
            base: get(
                "LAPLAYA_BASE",
                "player_base_url",
                "https://tunes.casuconsulto.click",
            )
            .trim_end_matches('/')
            .to_string(),
            token: std::env::var("LAPLAYA_TOKEN").unwrap_or_else(|_| {
                ini.get(&("auth".into(), "token".into()))
                    .cloned()
                    .unwrap_or_default()
            }),
            session_id: get("LAPLAYA_SESSION_ID", "session_id", "desktop-daemon"),
            session_label: get("LAPLAYA_SESSION_LABEL", "session_label", "desktop-daemon"),
            session_class: get("LAPLAYA_SESSION_CLASS", "session_class", "desktop"),
            poll_ms: get_int("LAPLAYA_POLL_MS", "poll_ms", 2000),
            heartbeat_ms: get_int("LAPLAYA_HEARTBEAT_MS", "heartbeat_ms", 5000),
            cache_hours: get_int("LAPLAYA_CACHE_HOURS", "cache_hours", 24),
            control_port: get_int("LAPLAYA_CONTROL_PORT", "control_port", 47831) as u16,
            cache_dir,
            dir,
            ini,
        }
    }

    pub fn ini_value(&self, section: &str, key: &str) -> Option<String> {
        self.ini.get(&(section.into(), key.into())).cloned()
    }

    /// persist a value (auth token, first-run base url) preserving
    /// the rest of the file, same semantics as the ps1 writer.
    pub fn write_ini(&self, section: &str, key: &str, value: &str) {
        let path = self.dir.join("laplaya-remote.ini");
        let text = std::fs::read_to_string(&path).unwrap_or_default();
        let mut out: Vec<String> = Vec::new();
        let mut current = String::new();
        let mut done = false;
        for line in text.lines() {
            let t = line.trim();
            if t.starts_with('[') && t.ends_with(']') {
                if current == section && !done {
                    out.push(format!("{key}={value}"));
                    done = true;
                }
                current = t[1..t.len() - 1].trim().to_string();
                out.push(line.to_string());
                continue;
            }
            if current == section {
                if let Some((k, _)) = t.split_once('=') {
                    if k.trim() == key {
                        if !done {
                            out.push(format!("{key}={value}"));
                            done = true;
                        }
                        continue;
                    }
                }
            }
            out.push(line.to_string());
        }
        if !done {
            if current != section {
                out.push(format!("[{section}]"));
            }
            out.push(format!("{key}={value}"));
        }
        let _ = std::fs::write(path, out.join("\n") + "\n");
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn ini_parse() {
        let m = parse_ini("[config]\nplayer_base_url=https://x.example\n; comment\n[auth]\ntoken=abc\n");
        assert_eq!(
            m.get(&("config".into(), "player_base_url".into())).unwrap(),
            "https://x.example"
        );
        assert_eq!(m.get(&("auth".into(), "token".into())).unwrap(), "abc");
    }
}
