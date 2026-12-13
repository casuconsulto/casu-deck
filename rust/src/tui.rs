//! real tui: ratatui + crossterm, alternate screen, raw mode,
//! reactive redraw. weechat-shaped: header now-playing, queue
//! pane, library search pane, eq pane, footer keybinds. live
//! status from the daemon status file, commands over the local
//! control channel. line-mode verbs stay in driver.rs.

use crate::config::Config;
use crate::daemon::{api, load_library};
use crate::driver::{send_local, status};
use crate::eq::band_freqs;
use crate::player::{filter_library, Track};
use crossterm::event::{self, Event, KeyCode, KeyEventKind, KeyModifiers};
use crossterm::terminal::{
    disable_raw_mode, enable_raw_mode, EnterAlternateScreen, LeaveAlternateScreen,
};
use crossterm::ExecutableCommand;
use ratatui::layout::{Constraint, Direction, Layout};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span};
use ratatui::widgets::{Block, Borders, Gauge, List, ListItem, Paragraph};
use ratatui::{Frame, Terminal};
use serde_json::json;
use std::io::stdout;
use std::time::Duration;

const ACCENT: Color = Color::Rgb(0x7c, 0xfc, 0x9a);
const DIM: Color = Color::Rgb(0x8a, 0x8f, 0x98);
const BG: Color = Color::Rgb(0x0a, 0x0a, 0x0f);

#[derive(PartialEq, Clone, Copy)]
enum Mode {
    Normal,
    Search,
    Eq,
    Auth,
}

struct App {
    cfg: Config,
    mode: Mode,
    query: String,
    results: Vec<Track>,
    sel: usize,
    msg: String,
    passcode: String,
    eq_on: bool,
    eq_gains: [f32; 10],
    eq_sel: usize,
    volume: f32,
}

impl App {
    fn send_eq(&self) {
        send_local(
            &self.cfg,
            "eq",
            json!({"v":2,"on":self.eq_on,"mode":"graphic","gain":0,
                   "graphic":{"count":10,"gains":self.eq_gains},
                   "parametric":{"filters":[]}}),
        );
    }
    fn auth(&mut self) {
        let (status, data) = api(
            &self.cfg,
            "POST",
            "/api/player/auth",
            Some(json!({"passcode": self.passcode.trim()})),
        );
        match (status, data["token"].as_str()) {
            (200, Some(token)) => {
                self.cfg.write_ini("auth", "token", token);
                self.cfg.token = token.to_string();
                self.passcode.clear();
                self.mode = Mode::Normal;
                self.msg = "authed; token saved (passcode never is)".into();
            }
            (401, _) => self.msg = "auth: wrong passcode".into(),
            (0, _) => self.msg = format!("auth: could not reach {}", self.cfg.api),
            (n, _) => self.msg = format!("auth failed: http {n}"),
        }
    }
}

fn fmt_time(s: f64) -> String {
    format!("{}:{:02}", (s / 60.0) as u64, (s % 60.0) as u64)
}

fn draw(f: &mut Frame, app: &App) {
    let s = status(&app.cfg);
    let chunks = Layout::default()
        .direction(Direction::Vertical)
        .constraints([
            Constraint::Length(4),
            Constraint::Min(5),
            Constraint::Length(2),
        ])
        .split(f.area());
    // header: now playing + progress
    let playing = s["is_playing"].as_bool().unwrap_or(false);
    let pos = s["position"].as_f64().unwrap_or(0.0);
    let dur = s["duration"].as_f64().unwrap_or(0.0);
    let ratio = if dur > 0.0 { (pos / dur).clamp(0.0, 1.0) } else { 0.0 };
    let title = s["title"].as_str().unwrap_or("");
    let header = vec![
        Line::from(vec![
            Span::styled(
                if playing { "> " } else { "|| " },
                Style::default().fg(ACCENT).add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                if title.is_empty() { "nothing playing" } else { title },
                Style::default().fg(Color::White).add_modifier(Modifier::BOLD),
            ),
            Span::styled(
                format!("  -- {}", s["artist"].as_str().unwrap_or("")),
                Style::default().fg(DIM),
            ),
            Span::styled(
                format!(
                    "   [{}/{}] vol {:.0}%{} shuffle {} repeat {}",
                    s["queue_position"], s["queue_total"],
                    s["volume"].as_f64().unwrap_or(0.8) * 100.0,
                    if s["muted"].as_bool().unwrap_or(false) { " muted" } else { "" },
                    if s["shuffle"].as_bool().unwrap_or(false) { "on" } else { "off" },
                    s["repeat"].as_str().unwrap_or("off"),
                ),
                Style::default().fg(DIM),
            ),
        ]),
        Line::from(Span::styled(
            "· · · · · · · · · · · · · · · · · · · · · · · · · · · · · · · · · · ·",
            Style::default().fg(DIM),
        )),
    ];
    let head = Layout::default()
        .direction(Direction::Vertical)
        .constraints([Constraint::Length(2), Constraint::Length(1)])
        .split(chunks[0]);
    f.render_widget(Paragraph::new(header).style(Style::default().bg(BG)), head[0]);
    f.render_widget(
        Gauge::default()
            .ratio(ratio)
            .label(format!("{} / {}", fmt_time(pos), fmt_time(dur)))
            .gauge_style(Style::default().fg(ACCENT).bg(BG)),
        head[1],
    );
    // body: queue | search/eq/auth
    let body = Layout::default()
        .direction(Direction::Horizontal)
        .constraints([Constraint::Percentage(45), Constraint::Percentage(55)])
        .split(chunks[1]);
    let idx = s["index"].as_i64().unwrap_or(-1);
    let queue_items: Vec<ListItem> = s["queue"]
        .as_array()
        .map(|q| {
            q.iter()
                .enumerate()
                .map(|(i, t)| {
                    let cur = i as i64 == idx;
                    ListItem::new(Line::from(vec![
                        Span::styled(
                            if cur { "> " } else { "  " },
                            Style::default().fg(ACCENT),
                        ),
                        Span::styled(
                            format!(
                                "{} -- {}",
                                t["title"].as_str().unwrap_or(""),
                                t["artist"].as_str().unwrap_or("")
                            ),
                            Style::default().fg(if cur { Color::White } else { DIM }),
                        ),
                    ]))
                })
                .collect()
        })
        .unwrap_or_default();
    f.render_widget(
        List::new(queue_items)
            .block(Block::default().borders(Borders::ALL).title(" queue ")
                .border_style(Style::default().fg(DIM)))
            .style(Style::default().bg(BG)),
        body[0],
    );
    match app.mode {
        Mode::Auth => {
            let text = vec![
                Line::from("first run -- passcode (never saved; token is):"),
                Line::from(Span::styled(
                    "*".repeat(app.passcode.len()),
                    Style::default().fg(ACCENT),
                )),
                Line::from(Span::styled(app.msg.clone(), Style::default().fg(Color::Red))),
                Line::from(Span::styled(
                    format!("api: {}", app.cfg.api),
                    Style::default().fg(DIM),
                )),
            ];
            f.render_widget(
                Paragraph::new(text)
                    .block(Block::default().borders(Borders::ALL).title(" auth ")
                        .border_style(Style::default().fg(ACCENT)))
                    .style(Style::default().bg(BG)),
                body[1],
            );
        }
        Mode::Eq => {
            let freqs = band_freqs(10);
            let mut lines = vec![Line::from(Span::styled(
                format!("eq {}  (e toggle, h/l band, j/k gain, f flat)",
                    if app.eq_on { "ON" } else { "off" }),
                Style::default().fg(ACCENT),
            ))];
            for (i, g) in app.eq_gains.iter().enumerate() {
                let bars = ((g + 12.0) / 24.0 * 24.0) as usize;
                lines.push(Line::from(vec![
                    Span::styled(
                        format!("{:>6} ", if freqs[i] >= 1000.0 {
                            format!("{:.1}k", freqs[i] / 1000.0)
                        } else {
                            format!("{:.0}", freqs[i])
                        }),
                        Style::default().fg(DIM),
                    ),
                    Span::styled(
                        "#".repeat(bars),
                        Style::default().fg(if i == app.eq_sel { ACCENT } else { DIM }),
                    ),
                    Span::styled(
                        format!(" {:+.1}db", g),
                        Style::default().fg(Color::White),
                    ),
                ]));
            }
            f.render_widget(
                Paragraph::new(lines)
                    .block(Block::default().borders(Borders::ALL).title(" eq ")
                        .border_style(Style::default().fg(ACCENT)))
                    .style(Style::default().bg(BG)),
                body[1],
            );
        }
        _ => {
            let items: Vec<ListItem> = app
                .results
                .iter()
                .enumerate()
                .map(|(i, t)| {
                    ListItem::new(Line::from(Span::styled(
                        format!("{} -- {}", t.title, t.artist),
                        Style::default().fg(if i == app.sel {
                            ACCENT
                        } else {
                            Color::White
                        }),
                    )))
                })
                .collect();
            let title = if app.mode == Mode::Search {
                format!(" search: {}_ ", app.query)
            } else {
                " library (/ search) ".to_string()
            };
            f.render_widget(
                List::new(items)
                    .block(Block::default().borders(Borders::ALL).title(title)
                        .border_style(Style::default().fg(
                            if app.mode == Mode::Search { ACCENT } else { DIM })))
                    .style(Style::default().bg(BG)),
                body[1],
            );
        }
    }
    let footer = if app.msg.is_empty() {
        "space play/pause  n/b next/prev  s stop  m mute  +/- vol  / search  e eq  q quit"
            .to_string()
    } else {
        app.msg.clone()
    };
    f.render_widget(
        Paragraph::new(footer).style(Style::default().fg(DIM).bg(BG)),
        chunks[2],
    );
}

pub fn run(cfg: Config) -> i32 {
    let mut app = App {
        mode: if cfg.token.is_empty() { Mode::Auth } else { Mode::Normal },
        query: String::new(),
        results: Vec::new(),
        sel: 0,
        msg: String::new(),
        passcode: String::new(),
        eq_on: false,
        eq_gains: [0.0; 10],
        eq_sel: 0,
        volume: 0.8,
        cfg,
    };
    if enable_raw_mode().is_err() {
        eprintln!("tui needs a terminal");
        return 1;
    }
    let mut out = stdout();
    let _ = out.execute(EnterAlternateScreen);
    let backend = ratatui::backend::CrosstermBackend::new(out);
    let mut term = match Terminal::new(backend) {
        Ok(t) => t,
        Err(e) => {
            let _ = disable_raw_mode();
            eprintln!("tui: {e}");
            return 1;
        }
    };
    let code = loop {
        let _ = term.draw(|f| draw(f, &app));
        if !event::poll(Duration::from_millis(250)).unwrap_or(false) {
            continue;
        }
        let Ok(Event::Key(key)) = event::read() else { continue };
        if key.kind != KeyEventKind::Press {
            continue;
        }
        if key.modifiers.contains(KeyModifiers::CONTROL)
            && key.code == KeyCode::Char('c')
        {
            break 0;
        }
        match app.mode {
            Mode::Auth => match key.code {
                KeyCode::Enter => app.auth(),
                KeyCode::Backspace => { app.passcode.pop(); }
                KeyCode::Esc => break 0,
                KeyCode::Char(c) => app.passcode.push(c),
                _ => {}
            },
            Mode::Search => match key.code {
                KeyCode::Esc => app.mode = Mode::Normal,
                KeyCode::Enter => {
                    if let Some(t) = app.results.get(app.sel) {
                        send_local(&app.cfg, "play-track", json!({"track_id": t.id}));
                        app.msg = format!("playing {} -- {}", t.title, t.artist);
                    }
                    app.mode = Mode::Normal;
                }
                KeyCode::Down => {
                    app.sel = (app.sel + 1).min(app.results.len().saturating_sub(1))
                }
                KeyCode::Up => app.sel = app.sel.saturating_sub(1),
                KeyCode::Backspace => {
                    app.query.pop();
                    refresh(&mut app);
                }
                KeyCode::Char(c) => {
                    app.query.push(c);
                    refresh(&mut app);
                }
                _ => {}
            },
            Mode::Eq => match key.code {
                KeyCode::Esc | KeyCode::Char('e') => app.mode = Mode::Normal,
                KeyCode::Char('o') => { app.eq_on = !app.eq_on; app.send_eq(); }
                KeyCode::Char('h') | KeyCode::Left => {
                    app.eq_sel = app.eq_sel.saturating_sub(1)
                }
                KeyCode::Char('l') | KeyCode::Right => {
                    app.eq_sel = (app.eq_sel + 1).min(9)
                }
                KeyCode::Char('k') | KeyCode::Up => {
                    app.eq_gains[app.eq_sel] =
                        (app.eq_gains[app.eq_sel] + 0.5).min(12.0);
                    app.eq_on = true;
                    app.send_eq();
                }
                KeyCode::Char('j') | KeyCode::Down => {
                    app.eq_gains[app.eq_sel] =
                        (app.eq_gains[app.eq_sel] - 0.5).max(-12.0);
                    app.eq_on = true;
                    app.send_eq();
                }
                KeyCode::Char('f') => {
                    app.eq_gains = [0.0; 10];
                    app.send_eq();
                }
                KeyCode::Char('q') => break 0,
                _ => {}
            },
            Mode::Normal => match key.code {
                KeyCode::Char('q') => break 0,
                KeyCode::Char(' ') | KeyCode::Char('p') => {
                    send_local(&app.cfg, "toggle", json!({}));
                }
                KeyCode::Char('n') => { send_local(&app.cfg, "next", json!({})); }
                KeyCode::Char('b') => { send_local(&app.cfg, "prev", json!({})); }
                KeyCode::Char('s') => { send_local(&app.cfg, "stop", json!({})); }
                KeyCode::Char('m') => { send_local(&app.cfg, "mute", json!({})); }
                KeyCode::Char('z') => { send_local(&app.cfg, "shuffle", json!({})); }
                KeyCode::Char('r') => { send_local(&app.cfg, "repeat", json!({})); }
                KeyCode::Char('+') | KeyCode::Char('=') => {
                    app.volume = (app.volume + 0.05).min(1.0);
                    send_local(&app.cfg, "volume", json!({"level": app.volume}));
                }
                KeyCode::Char('-') => {
                    app.volume = (app.volume - 0.05).max(0.0);
                    send_local(&app.cfg, "volume", json!({"level": app.volume}));
                }
                KeyCode::Char('/') => app.mode = Mode::Search,
                KeyCode::Char('e') => app.mode = Mode::Eq,
                _ => {}
            },
        }
    };
    let _ = disable_raw_mode();
    let _ = term.backend_mut().execute(LeaveAlternateScreen);
    let _ = term.show_cursor();
    code
}

fn refresh(app: &mut App) {
    app.sel = 0;
    if app.query.len() >= 2 {
        let tracks = load_library(&app.cfg, false);
        app.results = filter_library(&tracks, &app.query, 30)
            .into_iter()
            .cloned()
            .collect();
    } else {
        app.results.clear();
    }
}
