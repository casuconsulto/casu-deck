using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core.Pet;
using LaplayaWpf.Services;

namespace LaplayaWpf.Pet
{
    // la.pet slice 1 (docs/la-pet.md): desktop tacitus
    // pet overlay. transparent, topmost (explicit oz
    // exception dec 19 2026; passkey ceremony drop
    // enumerates Application.Current.Windows so this
    // window is dropped/restored with every other deck
    // window -- never covers the picker), never
    // activates, click-through outside the body ellipse
    // (per-pixel alpha), drag to move home, click =
    // poke / click ladder. glyph cloud + eye holes +
    // gaze, battery behaviour, follow modes
    // off/sometimes/wander/follow, idle acts, sampled
    // acts from the 38-entry registry. explode + jet
    // trail renderers are slice 2 (core math ported).
    public sealed class PetWindow : Window
    {
        private static readonly HttpClient Http =
            new() { Timeout = TimeSpan.FromSeconds(10) };

        private readonly AppServices _services;
        private readonly PetCanvas _canvas = new();
        private readonly DispatcherTimer _frame;
        private readonly DispatcherTimer _slow;
        private readonly Random _rng = new();
        private PetSettings _settings;
        private BatteryParams _batt = new();
        private DateTime _lastBatteryFetch =
            DateTime.MinValue;
        private bool _batteryFetching;

        // movement state (centre, dips, primary work
        // area coords offset by work-area origin)
        private double _cx, _cy, _vx, _vy;
        private double _homeX, _homeY;
        private bool _placed;
        private string _wanderState = "rest";
        private DateTime _wanderUntil = DateTime.MinValue;
        private double _desiredX, _desiredY;
        private DateTime _chaseUntil = DateTime.MinValue;
        private DateTime _lastChase = DateTime.MinValue;
        private bool _floating;

        private PetBehavior? _act;
        private DateTime _actStart;
        private readonly Dictionary<string, long> _lastRun =
            new();
        private string _lastActId = "";
        private DateTime _lastInteract = DateTime.UtcNow;
        private DateTime _lastIdleCheck = DateTime.UtcNow;
        private readonly List<DateTime> _recentPokes =
            new();
        private double _pokeAmp;
        private bool _hiddenForFullscreen;
        private bool _dragging;
        private Point _dragStart;
        private double _dragHomeX, _dragHomeY;
        private bool _dragMoved;
        private double _gazeX, _gazeY;
        private double _time;
        private DateTime _lastFrame = DateTime.UtcNow;

        public PetWindow(AppServices services)
        {
            _services = services;
            _settings = services.Config.Pet.Clone();
            Title = "la.pet";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Content = _canvas;
            ApplySize();
            _canvas.Pet = this;
            MouseLeftButtonDown += OnMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            _frame = new DispatcherTimer
            {
                Interval =
                    TimeSpan.FromMilliseconds(33),
            };
            _frame.Tick += (_, _) => Frame();
            _slow = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _slow.Tick += (_, _) => SlowTick();
        }

        public PetSettings Settings => _settings;
        public BatteryParams Batt => _batt;
        public double Time => _time;
        public double PokeAmp => _pokeAmp;
        public (double X, double Y) Gaze => (_gazeX, _gazeY);
        public PetBehavior? Act => _act;
        public double ActProgress => _act == null ? 0 :
            Math.Min(1, (DateTime.UtcNow - _actStart)
                .TotalMilliseconds / _act.DurMs);
        public bool Floating => _floating;

        public void ApplySettings(PetSettings settings)
        {
            var wasEnabled = _settings.Enabled;
            _settings = settings.Clone();
            ApplySize();
            if (!_settings.Enabled)
            {
                HidePet();
                return;
            }
            if (!wasEnabled && !IsVisible) ShowPet();
            _canvas.InvalidateVisual();
        }

        private void ApplySize()
        {
            var size = _settings.SizePx *
                (_floating
                    ? _settings.FloatSize / 100 : 1);
            Width = size;
            Height = size;
        }

        public void ShowPet()
        {
            if (!_placed) PlaceHome();
            Show();
            _frame.Start();
            _slow.Start();
            _ = FetchBatteryAsync(force: true);
            _canvas.InvalidateVisual();
        }

        public void HidePet()
        {
            _frame.Stop();
            _slow.Stop();
            Hide();
        }

        private Rect WorkArea()
        {
            // monitor containing the pet centre, in dips;
            // falls back to primary work area
            try
            {
                var screens =
                    System.Windows.Forms.Screen.AllScreens;
                var dpi = VisualTreeHelper.GetDpi(this);
                var px = (_cx + SystemParameters
                    .VirtualScreenLeft) * dpi.DpiScaleX;
                var py = (_cy + SystemParameters
                    .VirtualScreenTop) * dpi.DpiScaleY;
                foreach (var screen in screens)
                {
                    var wa = screen.WorkingArea;
                    if (px >= wa.Left && px < wa.Right &&
                        py >= wa.Top && py < wa.Bottom)
                        return new Rect(
                            wa.Left / dpi.DpiScaleX,
                            wa.Top / dpi.DpiScaleY,
                            wa.Width / dpi.DpiScaleX,
                            wa.Height / dpi.DpiScaleY);
                }
            }
            catch { /* primary below */ }
            return SystemParameters.WorkArea;
        }

        private void PlaceHome()
        {
            var wa = SystemParameters.WorkArea;
            _homeX = _settings.PosX ??
                wa.Right - _settings.SizePx * 0.8;
            _homeY = _settings.PosY ??
                wa.Bottom - _settings.SizePx * 0.8;
            _cx = _homeX;
            _cy = _homeY;
            _desiredX = _cx;
            _desiredY = _cy;
            _placed = true;
            SyncWindowPos();
        }

        private void SyncWindowPos()
        {
            Left = _cx - Width / 2;
            Top = _cy - Height / 2;
        }

        // ---- input: drag home, click = poke ----

        private void OnMouseDown(object sender,
            MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            var dx = p.X - Width / 2;
            var dy = p.Y - Height / 2;
            if (dx * dx + dy * dy >
                Math.Pow(Width * 0.46, 2)) return;
            _dragging = true;
            _dragMoved = false;
            _dragStart = PointToScreen(p);
            _dragHomeX = _cx;
            _dragHomeY = _cy;
            CaptureMouse();
            e.Handled = true;
        }

        private void OnMouseMove(object sender,
            MouseEventArgs e)
        {
            if (!_dragging) return;
            var p = PointToScreen(e.GetPosition(this));
            var dx = p.X - _dragStart.X;
            var dy = p.Y - _dragStart.Y;
            if (Math.Abs(dx) + Math.Abs(dy) > 6)
                _dragMoved = true;
            if (!_dragMoved) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            _cx = _dragHomeX + dx / dpi.DpiScaleX;
            _cy = _dragHomeY + dy / dpi.DpiScaleY;
            _vx = _vy = 0;
            SyncWindowPos();
        }

        private void OnMouseUp(object sender,
            MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            if (_dragMoved)
            {
                _homeX = _cx;
                _homeY = _cy;
                PersistHome();
                _lastInteract = DateTime.UtcNow;
            }
            else Poke();
            e.Handled = true;
        }

        private void PersistHome()
        {
            _ = _services.Ini.SetManyAsync(new[]
            {
                ("pet", "pos_x",
                    (string?)_homeX.ToString("0",
                        CultureInfo.InvariantCulture)),
                ("pet", "pos_y",
                    (string?)_homeY.ToString("0",
                        CultureInfo.InvariantCulture)),
            });
        }

        public void Poke()
        {
            _lastInteract = DateTime.UtcNow;
            _pokeAmp = 30;
            _settings.Clicks++;
            var now = DateTime.UtcNow;
            _recentPokes.RemoveAll(
                t => (now - t).TotalMilliseconds > 2500);
            _recentPokes.Add(now);
            PersistClicks();
            if (_recentPokes.Count >= 5)
            {
                _recentPokes.Clear();
                // five quick pokes: scatter at home;
                // floating explode is slice 2, sample
                // outclick set until then
                if (!_floating)
                {
                    StartAct(PetBehaviors.ById("scatter"));
                    return;
                }
            }
            var act = Sample(_floating
                ? "outclick" : "click");
            if (act != null) StartAct(act);
            else StartAct(PetBehaviors.ById("flinch"));
            MaybeChaseBurst();
            _canvas.InvalidateVisual();
        }

        private void PersistClicks()
        {
            _ = _services.Ini.SetManyAsync(new[]
            {
                ("pet", "clicks",
                    (string?)_settings.Clicks.ToString(
                        CultureInfo.InvariantCulture)),
                ("pet", "scars",
                    (string?)_settings.Scars.ToString(
                        CultureInfo.InvariantCulture)),
            });
        }

        private PetBehavior? Sample(string trigger,
            string[]? alsoInclude = null)
        {
            var disabled = PetBehaviors
                .DisabledBehaviors(_settings);
            // explode renderers land slice 2; never
            // sample an act the shell cannot show
            disabled.Add("explode-teleport");
            disabled.Add("explode-idle");
            disabled.Add("scroll-follow");
            var weights =
                new Dictionary<string, double>(
                    _settings.ActionWeights);
            // chase cooldown setting overrides registry
            // zoom-chase cooldown (web parity): emulate
            // via lastRun gate below in MaybeChaseBurst
            return PetBehaviors.Sample(
                new PetSampleContext
                {
                    Trigger = trigger,
                    Clicks = _settings.Clicks,
                    OutOfCage = _floating,
                    Batt = _batt,
                    LastRun = _lastRun,
                    NowMs = DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds(),
                    Exclude = _lastActId,
                    Disabled = disabled,
                    Weights = weights,
                    AlsoInclude = alsoInclude ??
                        Array.Empty<string>(),
                }, _rng.NextDouble);
        }

        private void StartAct(PetBehavior? act)
        {
            if (act == null) return;
            _act = act;
            _actStart = DateTime.UtcNow;
            _lastActId = act.Id;
            _lastRun[act.Id] = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            if (act.Kind == "scatter")
            {
                _settings.Scars = Math.Min(12,
                    _settings.Scars + 1);
                PersistClicks();
            }
            if (act.Kind == "chase" || act.Kind == "comet")
                BeginChase(TimeSpan.FromMilliseconds(
                    act.DurMs * 100 /
                    Math.Max(25, _settings.ChaseSpeed)));
            _canvas.InvalidateVisual();
        }

        // ---- follow / wander ----

        private void BeginChase(TimeSpan duration)
        {
            if (_settings.ReducedMotion) return;
            _floating = true;
            ApplySize();
            _chaseUntil = DateTime.UtcNow + duration;
            _lastChase = DateTime.UtcNow;
        }

        private void MaybeChaseBurst()
        {
            if (_settings.ChaseMode != "sometimes" ||
                _floating || _settings.ReducedMotion)
                return;
            if ((DateTime.UtcNow - _lastChase)
                    .TotalSeconds <
                _settings.ChaseCooldownSec) return;
            if (_rng.NextDouble() * 100 >
                _settings.ChaseProbability) return;
            BeginChase(TimeSpan.FromMilliseconds(4600 *
                100 / Math.Max(25, _settings.ChaseSpeed)));
        }

        private (double X, double Y) CursorDips()
        {
            if (!GetCursorPos(out var p))
                return (_cx, _cy);
            var dpi = VisualTreeHelper.GetDpi(this);
            return (p.X / dpi.DpiScaleX,
                p.Y / dpi.DpiScaleY);
        }

        private void Frame()
        {
            var now = DateTime.UtcNow;
            var dtMs = (now - _lastFrame).TotalMilliseconds;
            _lastFrame = now;
            if (_hiddenForFullscreen) return;
            var dtFrames = PetMath.Clamp(dtMs / 16.7,
                0.25, 3);
            _time += dtFrames * _batt.Speed;
            if (_pokeAmp > 0)
                _pokeAmp = Math.Max(0,
                    _pokeAmp - dtFrames * 1.4);

            // gaze: cursor, smoothed (toy is slice 2)
            var (mx, my) = CursorDips();
            var gdx = mx - _cx;
            var gdy = my - _cy;
            var glen = Math.Max(1,
                Math.Sqrt(gdx * gdx + gdy * gdy));
            var gx = PetMath.Clamp(gdx / glen, -1, 1);
            var gy = PetMath.Clamp(gdy / glen, -1, 1);
            _gazeX += (gx - _gazeX) * 0.12;
            _gazeY += (gy - _gazeY) * 0.12;
            if (Math.Abs(gdx) + Math.Abs(gdy) > 2 &&
                _lastCursorX != mx)
            {
                _lastCursorX = mx;
                // cursor motion alone does not reset
                // idle on desktop (web mousemove does;
                // global cursor moves constantly here)
            }

            if (_act != null && ActProgress >= 1)
                _act = null;

            if (!_settings.ReducedMotion && !_dragging)
                MoveStep(now, mx, my, dtFrames);
            _canvas.InvalidateVisual();
        }

        private double _lastCursorX;

        private void MoveStep(DateTime now, double mx,
            double my, double dtFrames)
        {
            var wa = WorkArea();
            var size = Width;
            var mode = _settings.ChaseMode;
            var wantFloat = mode is "wander" or "follow" ||
                now < _chaseUntil;
            if (wantFloat && !_floating)
            {
                _floating = true;
                ApplySize();
                size = Width;
            }
            if (!wantFloat && _floating)
            {
                // spring home, settle = dock
                var (hx, hy, hvx, hvy) =
                    PetMotion.FloatStep(_cx, _cy, _vx, _vy,
                        _homeX, _homeY,
                        Math.Max(95, _settings.ChaseSpeed),
                        dtFrames);
                _cx = hx; _cy = hy; _vx = hvx; _vy = hvy;
                if (Math.Abs(_cx - _homeX) < 7 &&
                    Math.Abs(_cy - _homeY) < 7)
                {
                    _floating = false;
                    _cx = _homeX; _cy = _homeY;
                    _vx = _vy = 0;
                    ApplySize();
                }
                SyncWindowPos();
                return;
            }
            if (!_floating) return;

            double desiredX, desiredY;
            var speed = _settings.ChaseSpeed;
            if (mode == "follow")
            {
                (desiredX, desiredY) = ChaseTarget(
                    mx, my, wa, size);
            }
            else if (mode == "wander")
            {
                if (now >= _wanderUntil)
                    WanderDecide(now, wa, size);
                if (_wanderState == "chase")
                    (desiredX, desiredY) = ChaseTarget(
                        mx, my, wa, size);
                else if (_wanderState == "rest")
                {
                    desiredX = _desiredX +
                        Math.Sin(_time / 26) * 14;
                    desiredY = _desiredY +
                        Math.Cos(_time / 31) * 10;
                    speed *= 0.3;
                }
                else
                {
                    desiredX = _desiredX;
                    desiredY = _desiredY;
                    speed *= 0.55;
                }
            }
            else
            {
                // sometimes: chase burst at cursor
                (desiredX, desiredY) = ChaseTarget(
                    mx, my, wa, size);
            }
            var (nx, ny, nvx, nvy) = PetMotion.FloatStep(
                _cx - wa.Left, _cy - wa.Top, _vx, _vy,
                desiredX - wa.Left, desiredY - wa.Top,
                speed, dtFrames);
            _cx = PetMath.Clamp(nx + wa.Left,
                wa.Left + size / 2 + 2,
                wa.Right - size / 2 - 2);
            _cy = PetMath.Clamp(ny + wa.Top,
                wa.Top + size / 2 + 2,
                wa.Bottom - size / 2 - 2);
            _vx = nvx; _vy = nvy;
            SyncWindowPos();
        }

        private (double X, double Y) ChaseTarget(
            double mx, double my, Rect wa, double size)
        {
            var (x, y) = PetMotion.ChaseDesired(
                mx - wa.Left, my - wa.Top, wa.Width,
                wa.Height, size);
            return (x + wa.Left, y + wa.Top);
        }

        private void WanderDecide(DateTime now, Rect wa,
            double size)
        {
            var decision = PetMotion.WanderDecision(
                _rng.NextDouble(), true, _batt);
            _wanderState = decision;
            var pace = Math.Min(2, 100 /
                Math.Max(40, _settings.IdleIntensity));
            var baseMs = decision switch
            {
                "chase" => 2400,
                "rest" => 3200,
                "play" => 2600,
                _ => 4200,
            };
            _wanderUntil = now + TimeSpan.FromMilliseconds(
                baseMs * (0.7 + _rng.NextDouble() * 0.8) *
                pace);
            if (decision is "roam" or "rest")
            {
                var (x, y) = PetMotion.WanderTarget(
                    _rng.NextDouble(), _rng.NextDouble(),
                    wa.Width, wa.Height, size,
                    _cx - wa.Left, _cy - wa.Top);
                _desiredX = x + wa.Left;
                _desiredY = y + wa.Top;
            }
            else if (decision == "play" && _act == null)
            {
                var act = Sample("outclick");
                if (act != null) StartAct(act);
            }
        }

        // ---- slow tick: idle acts, battery, fullscreen

        private void SlowTick()
        {
            var now = DateTime.UtcNow;
            if (_settings.HideOnFullscreen)
            {
                var fs = ForegroundIsFullscreen();
                if (fs && !_hiddenForFullscreen)
                {
                    _hiddenForFullscreen = true;
                    Hide();
                }
                else if (!fs && _hiddenForFullscreen)
                {
                    _hiddenForFullscreen = false;
                    if (_settings.Enabled) Show();
                }
            }
            if (_settings.Battery &&
                (now - _lastBatteryFetch).TotalMinutes >=
                    _settings.BatteryPollMins)
                _ = FetchBatteryAsync(force: false);

            if (!_settings.IdleActs ||
                _settings.ReducedMotion || _act != null)
                return;
            if ((now - _lastIdleCheck).TotalSeconds < 4)
                return;
            _lastIdleCheck = now;
            if ((now - _lastInteract).TotalSeconds < 20)
                return;
            var chance = (0.10 + 0.25 * _batt.Energy +
                0.15 * _batt.Pace) *
                _settings.IdleIntensity / 100;
            if (_rng.NextDouble() > chance) return;
            var act = Sample("idle");
            if (act != null) StartAct(act);
        }

        private async Task FetchBatteryAsync(bool force)
        {
            if (!_settings.Battery || _batteryFetching)
                return;
            if (!force && (DateTime.UtcNow -
                    _lastBatteryFetch).TotalMinutes <
                _settings.BatteryPollMins) return;
            _batteryFetching = true;
            _lastBatteryFetch = DateTime.UtcNow;
            try
            {
                var json = await Http.GetStringAsync(
                    _settings.BatteryUrl)
                    .ConfigureAwait(false);
                var (vector, ages) = PetBattery.Normalize(
                    json, DateTimeOffset.UtcNow);
                var batt = PetBattery.Behavior(vector,
                    ages);
                await Dispatcher.InvokeAsync(() =>
                {
                    _batt = batt;
                    _canvas.InvalidateVisual();
                });
            }
            catch (Exception ex)
            {
                // failure = keep previous (neutral if
                // never loaded); never fake, never block
                _services.Log.Write(
                    "pet battery fetch failed: " +
                    ex.Message);
            }
            finally { _batteryFetching = false; }
        }

        // ---- fullscreen probe (same shape as
        // approvals card respect-fullscreen) ----

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(
            IntPtr hWnd, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(
            IntPtr hWnd, uint flags);
        [DllImport("user32.dll",
            CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(
            IntPtr hMon, ref NativeMonitorInfo info);
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(
            out NativePoint point);

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left, Top, Right, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X, Y;
        }

        [StructLayout(LayoutKind.Sequential,
            CharSet = CharSet.Auto)]
        private struct NativeMonitorInfo
        {
            public int Size;
            public NativeRect Monitor;
            public NativeRect Work;
            public uint Flags;
        }

        private bool ForegroundIsFullscreen()
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;
                foreach (Window w in
                    Application.Current.Windows)
                {
                    var helper =
                        new WindowInteropHelper(w);
                    if (helper.Handle == fg) return false;
                }
                if (!GetWindowRect(fg, out var rect))
                    return false;
                var mon = MonitorFromWindow(fg, 2);
                var info = new NativeMonitorInfo
                {
                    Size = Marshal.SizeOf<
                        NativeMonitorInfo>(),
                };
                if (mon == IntPtr.Zero ||
                    !GetMonitorInfo(mon, ref info))
                    return false;
                return rect.Left <= info.Monitor.Left &&
                    rect.Top <= info.Monitor.Top &&
                    rect.Right >= info.Monitor.Right &&
                    rect.Bottom >= info.Monitor.Bottom;
            }
            catch { return false; }
        }
    }
}
