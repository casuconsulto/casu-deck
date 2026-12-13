//! eq chain: biquads realizing the player's eqV2 state shape
//! {v:2, mode, gain, graphic:{count,gains}, parametric:{filters}}
//! so a curve dialed in on the web pastes into config as-is.
//! graphic bands log-spaced around 632hz, span widening with
//! count, end shelves / inner peaking, q from spacing -- same
//! math as assets/audio-engine.js. defaults off.

use serde::{Deserialize, Serialize};
use std::sync::{Arc, Mutex};

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct FilterSpec {
    #[serde(rename = "type")]
    pub kind: String,
    pub freq: f64,
    pub q: f64,
    pub gain: f64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct EqState {
    pub v: u32,
    #[serde(default)]
    pub on: bool,
    pub mode: String,
    #[serde(default)]
    pub gain: f64,
    pub graphic: Graphic,
    pub parametric: Parametric,
}
#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Graphic {
    pub count: usize,
    pub gains: Vec<f64>,
}
#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct Parametric {
    pub filters: Vec<FilterSpec>,
}

impl Default for EqState {
    fn default() -> Self {
        EqState {
            v: 2,
            on: false,
            mode: "graphic".into(),
            gain: 0.0,
            graphic: Graphic { count: 10, gains: vec![0.0; 10] },
            parametric: Parametric {
                filters: vec![
                    FilterSpec { kind: "lowshelf".into(), freq: 200.0, q: 0.707, gain: 0.0 },
                    FilterSpec { kind: "peaking".into(), freq: 1000.0, q: 0.9, gain: 0.0 },
                    FilterSpec { kind: "highshelf".into(), freq: 4000.0, q: 0.707, gain: 0.0 },
                ],
            },
        }
    }
}

pub fn band_freqs(n: usize) -> Vec<f64> {
    let n = n.clamp(1, 64);
    if n == 1 {
        return vec![1000.0];
    }
    let center = (20.0f64 * 20000.0).sqrt();
    let decades = 3.0 * (1.0 - 1.0 / n as f64);
    let lo = center / 10f64.powf(decades / 2.0);
    (0..n)
        .map(|i| lo * 10f64.powf(decades * i as f64 / (n - 1) as f64))
        .collect()
}

pub fn band_q(n: usize) -> f64 {
    if n < 2 {
        return 0.9;
    }
    let bw = (3.0 * (1.0 - 1.0 / n as f64) / (n - 1) as f64) * 10f64.log2();
    let p = 2f64.powf(bw);
    (p.sqrt() / (p - 1.0)).clamp(0.3, 12.0)
}

impl EqState {
    pub fn sanitized(mut self) -> Self {
        self.mode = if self.mode == "parametric" { "parametric" } else { "graphic" }.into();
        self.gain = self.gain.clamp(-12.0, 12.0);
        self.graphic.count = self.graphic.count.clamp(1, 64);
        self.graphic.gains.resize(self.graphic.count, 0.0);
        for g in &mut self.graphic.gains {
            *g = g.clamp(-12.0, 12.0);
        }
        self.parametric.filters.truncate(32);
        for f in &mut self.parametric.filters {
            f.freq = f.freq.clamp(20.0, 20000.0);
            f.q = f.q.clamp(0.1, 18.0);
            f.gain = f.gain.clamp(-18.0, 18.0);
        }
        self
    }
    pub fn specs(&self) -> Vec<FilterSpec> {
        if !self.on {
            return Vec::new();
        }
        if self.mode == "parametric" {
            return self.parametric.filters.clone();
        }
        let freqs = band_freqs(self.graphic.count);
        let q = band_q(self.graphic.count);
        freqs
            .iter()
            .enumerate()
            .map(|(i, f)| {
                let kind = if self.graphic.count == 1 {
                    "peaking"
                } else if i == 0 {
                    "lowshelf"
                } else if i == freqs.len() - 1 {
                    "highshelf"
                } else {
                    "peaking"
                };
                FilterSpec {
                    kind: kind.into(),
                    freq: *f,
                    q: if kind == "peaking" { q } else { 0.707 },
                    gain: *self.graphic.gains.get(i).unwrap_or(&0.0),
                }
            })
            .collect()
    }
}

/// rbj biquad, direct form i, per-channel state.
#[derive(Clone, Copy)]
struct Biquad {
    b0: f64, b1: f64, b2: f64, a1: f64, a2: f64,
    x1: [f64; 2], x2: [f64; 2], y1: [f64; 2], y2: [f64; 2],
}

impl Biquad {
    fn new(spec: &FilterSpec, sample_rate: f64) -> Biquad {
        let a = 10f64.powf(spec.gain / 40.0);
        let w = 2.0 * std::f64::consts::PI * spec.freq / sample_rate;
        let (sin, cos) = (w.sin(), w.cos());
        let alpha = sin / (2.0 * spec.q);
        let (b0, b1, b2, a0, a1, a2) = match spec.kind.as_str() {
            "lowshelf" => {
                let t = 2.0 * a.sqrt() * alpha;
                (
                    a * ((a + 1.0) - (a - 1.0) * cos + t),
                    2.0 * a * ((a - 1.0) - (a + 1.0) * cos),
                    a * ((a + 1.0) - (a - 1.0) * cos - t),
                    (a + 1.0) + (a - 1.0) * cos + t,
                    -2.0 * ((a - 1.0) + (a + 1.0) * cos),
                    (a + 1.0) + (a - 1.0) * cos - t,
                )
            }
            "highshelf" => {
                let t = 2.0 * a.sqrt() * alpha;
                (
                    a * ((a + 1.0) + (a - 1.0) * cos + t),
                    -2.0 * a * ((a - 1.0) + (a + 1.0) * cos),
                    a * ((a + 1.0) + (a - 1.0) * cos - t),
                    (a + 1.0) - (a - 1.0) * cos + t,
                    2.0 * ((a - 1.0) - (a + 1.0) * cos),
                    (a + 1.0) - (a - 1.0) * cos - t,
                )
            }
            "lowpass" => (
                (1.0 - cos) / 2.0, 1.0 - cos, (1.0 - cos) / 2.0,
                1.0 + alpha, -2.0 * cos, 1.0 - alpha,
            ),
            "highpass" => (
                (1.0 + cos) / 2.0, -(1.0 + cos), (1.0 + cos) / 2.0,
                1.0 + alpha, -2.0 * cos, 1.0 - alpha,
            ),
            "bandpass" => (
                alpha, 0.0, -alpha,
                1.0 + alpha, -2.0 * cos, 1.0 - alpha,
            ),
            "notch" => (
                1.0, -2.0 * cos, 1.0,
                1.0 + alpha, -2.0 * cos, 1.0 - alpha,
            ),
            _ => (
                1.0 + alpha * a, -2.0 * cos, 1.0 - alpha * a,
                1.0 + alpha / a, -2.0 * cos, 1.0 - alpha / a,
            ),
        };
        Biquad {
            b0: b0 / a0, b1: b1 / a0, b2: b2 / a0,
            a1: a1 / a0, a2: a2 / a0,
            x1: [0.0; 2], x2: [0.0; 2], y1: [0.0; 2], y2: [0.0; 2],
        }
    }
    fn process(&mut self, x: f64, ch: usize) -> f64 {
        let y = self.b0 * x + self.b1 * self.x1[ch] + self.b2 * self.x2[ch]
            - self.a1 * self.y1[ch] - self.a2 * self.y2[ch];
        self.x2[ch] = self.x1[ch];
        self.x1[ch] = x;
        self.y2[ch] = self.y1[ch];
        self.y1[ch] = y;
        y
    }
}

/// rodio Source wrapper applying the live eq state.
pub struct EqSource<S> {
    inner: S,
    state: Arc<Mutex<EqState>>,
    chain: Vec<Biquad>,
    chain_key: String,
    channel: usize,
    preamp: f64,
}

impl<S> EqSource<S> {
    pub fn new(inner: S, state: Arc<Mutex<EqState>>) -> Self {
        EqSource { inner, state, chain: Vec::new(), chain_key: String::new(), channel: 0, preamp: 1.0 }
    }
}

impl<S> Iterator for EqSource<S>
where
    S: rodio::Source<Item = f32>,
{
    type Item = f32;
    fn next(&mut self) -> Option<f32> {
        let sample = self.inner.next()?;
        // rebuild chain when settings change (checked per sample
        // is a lock + string compare; cheap enough, keeps ui live)
        let (specs, gain_db, on) = {
            let st = self.state.lock().unwrap();
            (st.specs(), st.gain, st.on)
        };
        if !on {
            self.channel = (self.channel + 1) % self.inner.channels().max(1) as usize;
            return Some(sample);
        }
        let key = format!("{:?}|{}", specs.iter().map(|s| format!("{}{:.1}{:.3}{:.2}", s.kind, s.freq, s.q, s.gain)).collect::<Vec<_>>().join(","), gain_db);
        if key != self.chain_key {
            self.chain_key = key;
            let sr = self.inner.sample_rate() as f64;
            self.chain = specs.iter().map(|s| Biquad::new(s, sr)).collect();
            self.preamp = 10f64.powf(gain_db / 20.0);
        }
        let ch = self.channel.min(1);
        let mut x = sample as f64 * self.preamp;
        for b in &mut self.chain {
            x = b.process(x, ch);
        }
        self.channel = (self.channel + 1) % self.inner.channels().max(1) as usize;
        Some(x.clamp(-1.0, 1.0) as f32)
    }
}

impl<S> rodio::Source for EqSource<S>
where
    S: rodio::Source<Item = f32>,
{
    fn current_frame_len(&self) -> Option<usize> { self.inner.current_frame_len() }
    fn channels(&self) -> u16 { self.inner.channels() }
    fn sample_rate(&self) -> u32 { self.inner.sample_rate() }
    fn total_duration(&self) -> Option<std::time::Duration> { self.inner.total_duration() }
    fn try_seek(&mut self, pos: std::time::Duration) -> Result<(), rodio::source::SeekError> {
        self.inner.try_seek(pos)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn graphic_bands_match_web() {
        let f3 = band_freqs(3);
        assert!((f3[0] - 63.2).abs() < 1.0, "{f3:?}");
        assert!((f3[2] - 6324.0).abs() < 10.0);
        let f31 = band_freqs(31);
        assert!(f31[0] > 20.0 && f31[0] < 25.0);
        assert!(f31[30] > 17000.0 && f31[30] < 18500.0);
        assert!((band_q(10) - 1.42).abs() < 0.05);
    }
    #[test]
    fn eqv2_roundtrip_and_bypass() {
        let raw = r#"{"v":2,"on":true,"mode":"parametric","gain":-3,
          "graphic":{"count":10,"gains":[0,0,0,0,0,0,0,0,0,0]},
          "parametric":{"filters":[{"type":"peaking","freq":1000,"q":1,"gain":6}]}}"#;
        let st: EqState = serde_json::from_str(raw).unwrap();
        assert_eq!(st.specs().len(), 1);
        let mut off = st.clone();
        off.on = false;
        assert!(off.specs().is_empty());
    }
    #[test]
    fn peaking_boosts() {
        let spec = FilterSpec { kind: "peaking".into(), freq: 1000.0, q: 1.0, gain: 12.0 };
        let mut b = Biquad::new(&spec, 44100.0);
        let mut peak = 0.0f64;
        for i in 0..4410 {
            let x = (2.0 * std::f64::consts::PI * 1000.0 * i as f64 / 44100.0).sin();
            peak = peak.max(b.process(x, 0).abs());
        }
        assert!(peak > 2.0, "peak {peak}");
    }
}
