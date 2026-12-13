//! queue state + command semantics, pure where possible.
//! mirrors laplaya-daemon.ps1 Apply-Command exactly.

use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct Track {
    pub id: String,
    #[serde(default)]
    pub title: String,
    #[serde(default)]
    pub artist: String,
    #[serde(default)]
    pub audio_url: String,
    #[serde(default)]
    pub duration_ms: Option<f64>,
}

/// where "next" lands. None = stop. rand injected for tests.
pub fn resolve_next(
    count: usize,
    index: i64,
    repeat: &str,
    shuffle: bool,
    rand: f64,
) -> Option<usize> {
    if count == 0 {
        return None;
    }
    if repeat == "one" && index >= 0 {
        return Some(index as usize);
    }
    if shuffle && count > 1 {
        let mut n = (rand * count as f64).floor() as usize;
        if n >= count {
            n = count - 1;
        }
        if n as i64 == index {
            n = (n + 1) % count;
        }
        return Some(n);
    }
    if index + 1 < count as i64 {
        return Some((index + 1) as usize);
    }
    if repeat == "all" {
        return Some(0);
    }
    None
}

pub fn filter_library<'a>(tracks: &'a [Track], query: &str, cap: usize) -> Vec<&'a Track> {
    let terms: Vec<String> = query
        .to_lowercase()
        .split_whitespace()
        .map(|s| s.to_string())
        .collect();
    tracks
        .iter()
        .filter(|t| {
            let hay = format!("{} {}", t.title, t.artist).to_lowercase();
            terms.iter().all(|term| hay.contains(term))
        })
        .take(cap)
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn next_semantics() {
        assert_eq!(resolve_next(0, -1, "off", false, 0.5), None);
        assert_eq!(resolve_next(3, 0, "off", false, 0.5), Some(1));
        assert_eq!(resolve_next(3, 2, "off", false, 0.5), None);
        assert_eq!(resolve_next(3, 2, "all", false, 0.5), Some(0));
        assert_eq!(resolve_next(3, 1, "one", false, 0.5), Some(1));
        // shuffle avoids immediate repeat
        assert_eq!(resolve_next(3, 1, "off", true, 0.5), Some(2));
    }
    #[test]
    fn search_all_terms() {
        let tracks = vec![
            Track { id: "1".into(), title: "mvsk".into(), artist: "ozmos".into(), ..Default::default() },
            Track { id: "2".into(), title: "other".into(), artist: "ozmos".into(), ..Default::default() },
        ];
        assert_eq!(filter_library(&tracks, "mvsk ozmos", 50).len(), 1);
        assert_eq!(filter_library(&tracks, "ozmos", 50).len(), 2);
    }
}
