//! config: same ini + env keys as the powershell form, so an
//! existing laplaya-remote.ini just works. env wins, then ini
//! [config], then default. nothing deployment-specific hardcoded
//! beyond defaults; self-hosters fill in api_base_url (primary:
//! the base serving the la.playa api) or player_base_url (the web
//! installation; api derived as <web>/api/player) + token. they
//! differ when the api lives on a separate host from the web ui.

use std::collections::HashMap;
use std::path::PathBuf;

#[derive(Debug, Clone)]
pub struct Config {
    pub dir: PathBuf,
    pub base: String, // web base (data.json, links)
    pub api: String,  // api root, ends /api/player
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

/// resolve (web_base, api_root) from the two config forms.
/// api_base_url is primary: it names the base serving the api and
/// may be given as origin, origin/api, or origin/api/player.
/// player_base_url is the web installation; api is derived as
/// <web>/api/player. when only api_base_url is set, web base is
/// derived by stripping a trailing /api/player or /api.
pub fn derive_bases(api_base: &str, player_base: &str) -> (String, String) {
    let api_base = api_base.trim().trim_end_matches('/');
    let player_base = player_base.trim().trim_end_matches('/');
    if !api_base.is_empty() {
        let api = if api_base.ends_with("/player") {
            // already an api root: .../api/player or api-host form
            // like https://api.example/player (api-box migration)
            api_base.to_string()
        } else if api_base.ends_with("/api") {
            format!("{api_base}/player")
        } else {
            format!("{api_base}/api/player")
        };
        let web = if !player_base.is_empty() {
            player_base.to_string()
        } else {
            api.trim_end_matches("/api/player")
                .trim_end_matches("/player")
                .to_string()
        };
        (web, api)
    } else if player_base.is_empty() {
        // default instance: api on the api box, web shell on tunes
        // (dec 13 2026 api-box migration)
        (
            "https://tunes.casuconsulto.click".to_string(),
            "https://api.casuconsulto.click/player".to_string(),
        )
    } else {
        let web = player_base.to_string();
        let api = format!("{web}/api/player");
        (web, api)
    }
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
        let (base, api) = derive_bases(
            &get("LAPLAYA_API_BASE", "api_base_url", ""),
            &get("LAPLAYA_BASE", "player_base_url", ""),
        );
        Config {
            base,
            api,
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
    fn derive_api_from_web() {
        let (web, api) = derive_bases("", "https://x.example/");
        assert_eq!(web, "https://x.example");
        assert_eq!(api, "https://x.example/api/player");
    }
    #[test]
    fn api_base_primary_forms() {
        for given in ["https://api.example", "https://api.example/api", "https://api.example/api/player/"] {
            let (web, api) = derive_bases(given, "");
            assert_eq!(api, "https://api.example/api/player", "{given}");
            assert_eq!(web, "https://api.example", "{given}");
        }
        // api-box form: root is /player on the api host
        let (web, api) = derive_bases("https://api.example/player", "");
        assert_eq!(api, "https://api.example/player");
        assert_eq!(web, "https://api.example");
        // both set: api on separate host, web kept for data.json
        let (web, api) = derive_bases("https://api.example", "https://x.example");
        assert_eq!(web, "https://x.example");
        assert_eq!(api, "https://api.example/api/player");
        // neither: default instance
        let (web, api) = derive_bases("", "");
        assert_eq!(web, "https://tunes.casuconsulto.click");
        assert_eq!(api, "https://api.casuconsulto.click/player");
    }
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
