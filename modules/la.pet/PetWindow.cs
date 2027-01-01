using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPet
{
    // la.pet slices 1-2 (docs/la-pet.md): desktop tacitus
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
    // acts from the 55-entry registry, stacked/
    // composing (oz dec 19). slice 2: explode actual-
    // frame-glyph renderer + jet trail + window-rect
    // panes in the shared click-through particle
    // window, stray-glyph toy (drag/throw/chase),
    // idle pool ungated by clicks (oz ruling).
    // toy follow-up (oz dec 19 14:26 cst): carry
    // state (seek/pickup/carry/drop near mouse, home,
    // or mid-wander; user grab always wins) + unused
    // shrink / used expand, core PetToyCarry.cs.
    // keyboard transform (oz dec 19 14:01 cst,
    // built 16:18 cst): opt-in glyph keyboard while
    // typing, core PetKeyboard.cs + shell raw-input
    // observer via contracts; privacy hard lines in
    // docs/la-pet.md.
    // mid-flight catch (oz dec 19 14:44 cst): ball
    // thrown directly at him may be caught before it
    // settles, core PetToyCatch.cs; miss bonks off.
    // hot-swap tier 2 (oz go dec 19 2026): this window
    // lives in the la.pet module assembly, loaded in a
    // collectible context; shell services arrive only
    // through IModuleHostContext (ini, log, window
    // registration). topmost/ceremony/fullscreen are
    // shell-owned via RegisterWindow -- the ceremony
    // drop clears registered module windows explicitly,
    // fullscreen arrives as a callback. behaviour is
    // unchanged from the compiled-in shape.
    public sealed class PetWindow : Window
    {
        // instance, not static: a static HttpClient's
        // handler timers can root the collectible load
        // context past unload (zombie generation).
        private readonly HttpClient _http =
            new() { Timeout = TimeSpan.FromSeconds(10) };

        private readonly IModuleHostContext _host;
        private IModuleWindowHandle? _windowHandle;
        private IModuleWindowHandle? _toyHandle;
        private IModuleWindowHandle? _particleHandle;
        private IModuleWindowHandle? _mirrorHandle;
        private IModuleWindowHandle? _toyMirrorHandle;
        private bool _closed;
        private readonly PetCanvas _canvas = new();
        // vsync frame loop (PetFrameClock): subscribed
        // only while shown, so hidden/fullscreen costs
        // nothing and unload holds no root
        private readonly PetFrameClock _clock = new();
        private bool _renderingHooked;
        private readonly PetBoundsCache
            _workAreaCache = new();
        private readonly PetBoundsCache
            _desktopBoundsCache = new();
        private DateTime _lastFrameErrorLog =
            DateTime.MinValue;
        private readonly DispatcherTimer _slow;
        private readonly Random _rng = new();
        private PetSettings _settings;
        // per-behaviour registry overrides (oz dec 20
        // 14:52): disabled set + cooldown/duration
        // params from [pet] behavior_disabled /
        // behavior_params; probability stays in
        // _settings.ActionWeights (existing editor)
        private PetBehaviorOverrides _behaviorOverrides =
            new PetBehaviorOverrides();
        public PetBehaviorOverrides BehaviorOverrides =>
            _behaviorOverrides;
        public void ApplyBehaviorConfig(
            Dictionary<string, double> weights,
            PetBehaviorOverrides overrides)
        {
            _settings.ActionWeights =
                new Dictionary<string, double>(weights);
            _behaviorOverrides = overrides;
            if (EditorWeight("toy-catch") <= 0)
                DisarmCatch();
            if (EditorWeight("keyboard-transform") <= 0)
                _keyboard.Reset();
            if (!_behaviorOverrides.IsEnabled(
                    PetPerch.BehaviorId) ||
                _behaviorOverrides.Param(
                    PetPerch.BehaviorId,
                    "probability") <= 0)
                EndPerch("editor");
            if (!_behaviorOverrides.IsEnabled(
                    PetExamine.BehaviorId) ||
                _behaviorOverrides.Param(
                    PetExamine.BehaviorId,
                    "probability") <= 0)
                EndExamine("editor");
            SyncKeyboardGates();
        }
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
        // eased float_size scale (PetFloatScale): grows
        // on the way out, shrinks on the way home, never
        // pops at behaviour start / dock.
        private double _floatScale = 1;
        // depth (slice 5): z in [-1,1], eased toward
        // act/whim target; scale/speed/horizon/
        // density couplings in PetDepth
        private double _z;
        private double _zTarget;
        private DateTime _zWhimUntil =
            DateTime.MinValue;

        private readonly PetActStack _stack = new();
        // slice 2 overlays + particle state
        private PetParticleWindow? _particles;
        private PetToyWindow? _toyWindow;
        private readonly PetToy _toy = new();
        private bool _toyPlaced;
        private bool _toyChasing;
        private DateTime _toyChaseUntil =
            DateTime.MinValue;
        // carry is state under the act stack, never a
        // stack slot; scale is shrink/expand progress
        private readonly PetToyCarry _carry = new();
        private readonly PetToyScale _toyScale = new();
        // mid-flight catch: armed by a user throw,
        // verdict rolled once at the first trajectory
        // read that crosses him, resolved on contact
        private bool _catchArmed;
        private PetToyCatchVerdict _catchVerdict =
            PetToyCatchVerdict.None;
        private DateTime _catchArmUntil =
            DateTime.MinValue;
        // cat acts (oz dec 19 14:46 cst): zoomies
        // dart target, knock-toy bat latch, poke
        // tap sparkle latch
        private double _zoomX, _zoomY;
        private DateTime _zoomUntil =
            DateTime.MinValue;
        // desktop-wide zoomies run (oz dec 20
        // 18:18/18:19): planned multi-leg path +
        // wall flips; orbit glyph epoch reshuffles
        // on acts (canvas reads both)
        private PetZoomiesRun? _zoomiesRun;
        private long _orbitEpoch;
        public long OrbitEpoch => _orbitEpoch;
        public double ZoomiesRotationDeg =>
            _zoomiesRun?.RotationDeg ?? 0;
        private double _frameDtSec = 1.0 / 60;
        // behaviour chain runner (parametric slice
        // 2): one chain at a time; step act instance
        // tracked for act-complete waits
        private PetChainRunner? _chain;
        private PetActInstance? _chainStepInst;
        private (double X, double Y)? _chainIntercept;
        private long _lastReactiveCheckMs;
        // wrap/wall modality (oz dec 28 slice 3,
        // PetWrap.cs): mirror windows alive only
        // while straddling; edge-contact episode +
        // override travel for parkour/run/cling;
        // explicit cat-wrap direction/forced flag
        private PetMirrorWindow? _mirror;
        private PetToyWindow? _toyMirror;
        private int _edgeEpisodeSide;
        private DateTime _edgeOverrideUntil =
            DateTime.MinValue;
        private double _edgeOverrideX, _edgeOverrideY;
        private int _edgeRunDir;
        private int _edgeSide;
        private PetEdgeOutcome _edgeOutcome =
            PetEdgeOutcome.Wrap;
        // room mode + gravity modality (oz dec 28
        // slice 4, PetRoom.cs / PetGravity.cs): room
        // is a domain swap over a terrarium window;
        // gravity body owns centre/velocity while the
        // modality is on; toy anchor rides outlines.
        private PetRoomWindow? _room;
        private IModuleWindowHandle? _roomHandle;
        private Rect _roomRect;
        private readonly PetGravityBody _gravity =
            new();
        private bool _gravityEngaged;
        private DateTime _gravityPreviewUntil =
            DateTime.MinValue;
        private readonly PetToyAnchor _toyAnchor =
            new();
        private (double X, double Y)? _roomAttract;
        private DateTime _roomAttractUntil =
            DateTime.MinValue;
        private long _climbActTargetId = -1;
        public bool RoomOpen => _room != null;
        public bool GravityOn =>
            !_settings.ReducedMotion &&
            (_room != null
                ? _settings.GravityRoom
                : _settings.GravityDesktop ||
                  DateTime.UtcNow <
                      _gravityPreviewUntil);
        // landing squash for the canvas (0..1)
        public double GravitySquash =>
            GravityOn ? _gravity.Squash : 0;
        public bool GravityGrounded =>
            GravityOn && _gravityEngaged &&
            _gravity.Grounded;
        private int _wrapActDir = 1;
        // emoji-form build monument anchor (slice 6):
        // world point beside him at act start; the
        // canvas offsets by anchor minus live centre
        // so the built emoji stays put while he moves
        // (resting-toy anchoring shape). surface
        // scroll ride is a named gap: the anchor is
        // the surface point at build time.
        private (double X, double Y)? _emojiBuildAnchor;
        public (double X, double Y) EmojiBuildOffset =>
            _emojiBuildAnchor is { } a
                ? (a.X - _cx, a.Y - _cy)
                : (0, 0);
        private bool _wrapActForced;
        private bool _wrapActCrossed;
        // contact bat state: instance start the paw
        // swing belongs to; whiff recorded at swing
        // end with no collision (oz dec 28)
        private long _batContactStart = -1;
        private bool _batContactDone;
        // slice 6 part 2 act state: anchors +
        // targets captured at StartAct (pounce /
        // bonk contact resolves against live toy,
        // mirror/chase-tail/hide-peek travel from
        // the anchor)
        private double _s6AnchorX, _s6AnchorY;
        private double _s6TargetX, _s6TargetY;
        private string _s6TargetKind = "";
        private bool _s6Missed;
        private bool _s6ContactDone;
        private long _s6ContactStart = -1;
        private double _mirrorCursorX, _mirrorCursorY;
        private double _mirrorSmoothX, _mirrorSmoothY;
        private long _mirrorLastMs;
        private string _hideEdge = "left";
        private bool _chaseTailCaught;
        private double _zVel;
        private double _batApproachPauseMs;
        // bat visibility counters + due-ness floor
        // (oz dec 30): sampled/contact/whiff in the
        // debug state line, so "never sees it" is
        // answerable from state, not vibes
        private DateTime _lastBatContactAt =
            DateTime.UtcNow;
        private int _batSampled, _batContacts,
            _batWhiffs, _batDueForced;
        private int _catPokeTap = -1;
        private readonly List<EmissionParticle> _trail =
            new();
        private readonly List<EmissionParticle>
            _sparkles = new();
        private double _emissionAcc;
        // gait phase at last trail step: footfall
        // crossing detection for paw puffs
        private double _trailPrevPhase;
        // centre/heading/amplitude at last trail step:
        // footfall puffs backdate to where the paw
        // landed inside the frame interval
        private double _trailPrevCx, _trailPrevCy;
        private double _trailPrevHeading;
        private double _trailPrevAmplitude;
        // width + rendered act transform at last
        // trail step (dec 31 z audit): contact
        // offset interpolates across z-ease resize
        // quanta and act hop/lean, both of which
        // scale with the z-sized body
        private double _trailPrevWidth;
        private double _trailPrevOx, _trailPrevOy;
        private double _trailPrevActScale = 1;
        private double _trailPrevRotDeg;
        private bool _trailPrevValid;
        // horizon offset last frame: gait distance
        // counts rendered vertical travel during
        // z movement, not locomotion y alone
        private double _prevHorizonY;
        private bool _prevDepthOn;
        // hysteresis particle-window bounds outside
        // explode (trail/sparkles); null when empty
        private PetRect? _particleBounds;
        private List<PhysicsRect> _panes = new();
        private DateTime _panesAt = DateTime.MinValue;
        // explode state: elapsed accumulates in Frame
        // so fullscreen-hide pauses instead of expiring
        private List<ExplodeParticle>? _explode;
        private double _explodeElapsed;
        private double _explodeDurSec;
        private double _explodeDestX, _explodeDestY;
        private bool _explodeFinalPainted;
        private bool _explodeReturnHome;
        // grow-only particle-window bounds while
        // exploding (dec 28 2026 rebuild shake:
        // per-frame resize/origin-shift during
        // converge); null outside the act
        private PetRect? _explodeBounds;
        private DateTime _lastDebugLog =
            DateTime.MinValue;
        private readonly Dictionary<string, long> _lastRun =
            new();
        private string _lastActId = "";
        private DateTime _lastInteract = DateTime.UtcNow;
        private DateTime _lastIdleCheck = DateTime.UtcNow;
        private readonly List<DateTime> _recentPokes =
            new();
        private double _pokeAmp;
        private bool _hiddenForFullscreen;
        // cursor-reactive bat rate limit (slice 1)
        private long _lastReactiveBatMs;
        // fullscreen app owns the screen (shell
        // probe), tracked even when hide_on_fullscreen
        // is off: keyboard transform auto-offs either
        // way (privacy gate, not just visibility)
        private bool _fullscreenNow;
        private bool _dragging;
        private Point _dragStart;
        private double _dragHomeX, _dragHomeY;
        private bool _dragMoved;
        // drag-select disambiguation (dec 30):
        // _dragging = press withheld, intent
        // pending; _dragGrabbed = carry engaged
        // (hold/alt/room). quick drag forwards
        // the press beneath for text selection.
        private bool _dragGrabbed;
        private DateTime _dragDownAt;
        private DispatcherTimer? _holdTimer;
        private double _gazeX, _gazeY;
        private double _time;
        // audio reactivity (oz dec 19 16:16 cst):
        // host publishes la.playa bands via contracts;
        // subscription lives only while shown +
        // enabled + audio_reactive, so analysis
        // polling stops with the last listener.
        private readonly PetAudioMapper _audio = new();
        private IDisposable? _audioSub;
        // keyboard transform (oz dec 19 14:01 cst,
        // built 16:18 cst): state machine in core
        // (PetKeyboard.cs), keycap events via host
        // contracts only while the opt-in setting is
        // on + pet shown + not fullscreen-hidden.
        // no subscription = shell observer
        // unregistered = no key observation at all.
        private readonly PetKeyboardTransform
            _keyboard = new();
        private IDisposable? _keycapSub;
        private readonly KeycapCoalescer
            _keycaps = new();
        private DateTime _lastAudioCheck =
            DateTime.MinValue;
        private double _audioSparkleAcc;
        private DateTime _previewVizUntil =
            DateTime.MinValue;
        // forms (oz dec 19 16:35 cst): blend 0 =
        // cloud, 1 = cat; target from preference /
        // cat acts / occasional sampled stretches.
        private double _formBlend;
        private DateTime _catFormUntil =
            DateTime.MinValue;
        public double FormBlend => _formBlend;
        public string CurrentForm => _formBlend > 0.5
            ? PetForms.Cat : PetForms.Cloud;
        // cat locomotion (oz dec 19 19:58 cst):
        // bounding paddle gait phase/amplitude +
        // facing (tail trails opposite travel)
        private double _gaitPhase;
        private double _gaitAmplitude;
        private double _facing = 1;
        // directional locomotion (oz dec 20
        // 13:48 cst): continuous heading, quad
        // field blends cardinal gaits; idle
        // keeps last heading, sitting faces it
        private double _heading;
        public double GaitPhase => _gaitPhase;
        public double GaitAmplitude =>
            _gaitAmplitude;
        // z-gait pose (slice 6 part 2): direction
        // vector (lateral velocity + z velocity in
        // dip/s equivalents) blends lateral /
        // toward / away gait sets; canvas applies
        // pitch/bob. still = identity-ish lateral.
        public (double ScaleX, double ScaleY,
            double BobFrac) GaitPose
        {
            get
            {
                var body = Width /
                    PetForms.FieldSpan;
                var w = PetZGait.Weights(
                    _vx * 60, _vy * 60,
                    _zVel * body);
                var amp = _gaitAmplitude;
                if (amp <= 0.02 &&
                    Math.Abs(_zVel) < 0.05)
                    return (1, 1, 0);
                var pose = PetZGait.Pose(
                    w.Lateral, w.Toward, w.Away,
                    _gaitPhase);
                var k = Math.Max(amp,
                    Math.Min(1,
                        Math.Abs(_zVel) * 2));
                return (1 + (pose.ScaleX - 1) * k,
                    1 + (pose.ScaleY - 1) * k,
                    pose.BobFrac * k);
            }
        }
        public double Facing => _facing;
        public double Heading => _heading;
        // quadruped stand blend (oz dec 19 20:19):
        // travel = standing/walking, idle = sit
        private double _standBlend;
        public double StandBlend => _standBlend;
        private readonly PetLocomotionState _loco =
            new();
        public bool Locomoting => _loco.Moving;
        private double _cursorVx, _cursorVy;
        private double _prevCursorX, _prevCursorY;
        private bool _performing;
        private readonly PetCursorWobble _wobble =
            new();
        private long _wobbleBatStart = -1;
        private bool _kbChipShown;
        // surface perching (oz dec 20 21:47 cst):
        // state under the act stack like toy-carry;
        // the cat-perch act instance owns duration,
        // this owns the seat. geometry only, dropped
        // on end -- never in ini or snapshot.
        private PetPerchConfig _perchConfig =
            new PetPerchConfig();
        private string _perchState = "none";
        private PetPerchCandidate? _perch;
        private bool _perchLoaf;
        private double _perchBlend;
        private double _perchLoafBlend;
        private int _perchTailSide = 1;
        private DateTime _perchRevalidateAt =
            DateTime.MinValue;
        private DateTime _lastPerchCheck =
            DateTime.MinValue;
        private bool _perchProbeInFlight;
        private int _perchUiaAbandoned;
        private DateTime _perchUiaBackoffUntil =
            DateTime.MinValue;
        private double _perchProbeMs;
        private int _perchProbeNodes;
        private int _perchCandidateCount;
        public PetPerchMode PerchMode =>
            _perchConfig.Mode;
        public string PerchState => _perchState;
        public double PerchTailBlend => _perchBlend;
        public int PerchTailSide => _perchTailSide;
        public double PerchLoafBlend =>
            _perchLoafBlend;
        public double PerchEdgeNy => _perchLoaf
            ? 0.40 : 0.44;
        public double PerchHangScale =>
            _behaviorOverrides.Param(
                PetPerch.BehaviorId, "tail") / 100;
        public void ApplyPerchMode(PetPerchMode mode)
        {
            _perchConfig.Mode = mode;
            if (mode == PetPerchMode.Off)
            {
                EndPerch("surface_perching=off");
                EndExamine("surface_perching=off");
            }
        }
        // examine-content (oz dec 21 00:45 cst):
        // state under the act stack like perch;
        // target geometry in memory only, dropped
        // on end -- never ini/snapshot/log.
        private string _examineState = "none";
        private PetExamineTarget? _examine;
        private PetExaminePhase _examinePhase =
            PetExaminePhase.Approach;
        private double _examinePhaseProgress;
        private bool _examineRub, _examineKnock;
        private int _examineTaps = 3;
        private DateTime _examineRevalidateAt =
            DateTime.MinValue;
        private DateTime _lastExamineCheck =
            DateTime.MinValue;
        private int _examineCandidateCount;
        public string ExamineState => _examineState;
        public string? ExaminePoseKind =>
            ExamineActive
                ? PetExamineSequence.PoseKind(
                    _examinePhase)
                : null;
        public double ExaminePoseProgress =>
            PetExamineSequence.PoseProgress(
                _examinePhase,
                _examinePhaseProgress,
                _examineTaps);
        private (double X, double Y) _wobbleLastSet;

        public PetWindow(IModuleHostContext host)
        {
            _host = host;
            _settings = ResolveSettings(host);
            _behaviorOverrides =
                PetBehaviorOverrides.Parse(
                    host.GetIniSection("pet"));
            _perchConfig = PetPerchConfig.Parse(
                host.GetIniSection("pet"));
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
            SourceInitialized += (_, _) =>
                ApplyClickThroughStyle();
            // outside the hit ellipse clicks pass
            // through even where glyph/orbit pixels
            // are painted: per-pixel alpha alone ate
            // clicks on every glyph outside the
            // ellipse (oz dec 30: "click should
            // passthrough la.pet and that still does
            // not seem to be happening"). inside the
            // ellipse poke/drag/menu unchanged;
            // click_through setting still passes
            // everything via WS_EX_TRANSPARENT.
            PetPassThrough.Install(this, p =>
                !_settings.ClickThrough &&
                InBody(p));
            _canvas.Pet = this;
            MouseLeftButtonDown += OnMouseDown;
            MouseRightButtonDown += OnRightMouseDown;
            MouseMove += OnMouseMove;
            MouseLeftButtonUp += OnMouseUp;
            // capture can be stolen (alt-tab, menu,
            // another window): a stuck _dragging made
            // right-click return early forever after.
            AddHandler(Mouse.LostMouseCaptureEvent,
                new MouseEventHandler((_, _) =>
                {
                    _dragging = false;
                    _dragGrabbed = false;
                    _holdTimer?.Stop();
                }));
            _slow = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1),
            };
            _slow.Tick += (_, _) => SlowTick();
            // shell owns topmost (named pet exception),
            // ceremony drop, fullscreen tracking
            _windowHandle = _host.RegisterWindow(this,
                new ModuleWindowDescriptor
                {
                    Key = "pet",
                    Title = "la.pet",
                    DefaultPinned = true,
                    HideOnFullscreen = true,
                    ClickThrough = true,
                }, OnFullscreenChanged);
        }

        internal static PetSettings ResolveSettings(
            IModuleHostContext host)
        {
            var warnings = new List<string>();
            var settings = PetSettingsResolver.Resolve(
                host.GetIniSection("pet"), warnings);
            // theme following: [ui] theme rides along so
            // glyph_palette=theme re-palettes live on
            // the config-change notification
            settings.ThemeId =
                host.GetIniValue("ui", "theme") ?? "hub";
            foreach (var w in warnings) host.Log(w);
            return settings;
        }

        private bool ShowDebug =>
            string.Equals(
                _host.GetIniValue("ui", "show_debug"),
                "true", StringComparison.OrdinalIgnoreCase)
            || _host.GetIniValue("ui", "show_debug") == "1";

        // right-click menu command routing, set by
        // PetModule to ExecuteCommand (oz dec 19)
        public System.Action<string>? CommandRouter;

        public PetSettings Settings => _settings;
        public BatteryParams Batt => _batt;
        public double Time => _time;
        public double PokeAmp => _pokeAmp;
        public (double X, double Y) Gaze => (_gazeX, _gazeY);
        public IReadOnlyList<PetActInstance> Acts =>
            _stack.Acts;
        public bool Exploding => _explode != null;
        public PetToy Toy => _toy;
        public PetToyCarry Carry => _carry;
        // current rendered toy size: config size times
        // shrink/expand scale (floor keeps ring +
        // sparkle, so it never gets lost)
        private double EffectiveToySizePx =>
            _settings.ToySizePx *
            _toyScale.Scale(_settings.ToyShrinkFloorPct) *
            PetDepth.Scale(DepthOn ? _toy.Z : 0,
                _settings.DepthIntensity);
        public int TrailCount => _trail.Count;
        public bool Floating => _floating;
        public double FloatScale => _floatScale;
        public bool DepthOn =>
            _settings.DepthEnabled &&
            !_settings.ReducedMotion;
        public double DepthZ => DepthOn ? _z : 0;
        public double DepthIntensity =>
            DepthOn ? _settings.DepthIntensity : 0;
        private double DepthScale =>
            PetDepth.Scale(DepthZ,
                _settings.DepthIntensity);
        private double ToyRenderY => _toy.Y +
            (DepthOn ? PetDepth.HorizonOffset(
                _toy.Z, DomainBounds().Height,
                _settings.DepthIntensity) : 0);
        public PetAudioMapper Audio => _audio;
        public PetKeyboardTransform Keyboard =>
            _keyboard;
        // indicator (app-bar chip) shows only
        // while actually
        // subscribed (observer live) and no
        // ceremony/fullscreen; it lives on the
        // app bar chip, not on the pet (oz dec
        // 19 20:23 cst)
        public bool KeyboardIndicatorVisible =>
            _keycapSub != null &&
            _keyboard.IndicatorVisible;
        public bool AudioActive =>
            _settings.AudioReactive &&
            _audio.Current.Active;

        public void ApplySettings(PetSettings settings)
        {
            // marshal (oz dec 21 2026 float-size
            // toast: "thread owns object" --
            // options apply reaches here off the
            // ui thread via ini SetAsync
            // ConfigureAwait(false) ->
            // RefreshFromConfig ->
            // NotifyConfigChanged; ApplySize
            // touches Width/Height). settings
            // apply is ui work, whoever calls.
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    () => ApplySettings(settings)));
                return;
            }
            var wasEnabled = _settings.Enabled;
            var gravityWas = GravityOn;
            _settings = settings.Clone();
            // gravity flip: re-engage fresh next frame
            // (on = drops from wherever he is)
            if (GravityOn != gravityWas)
                _gravityEngaged = false;
            ApplyClickThroughStyle();
            _behaviorOverrides =
                PetBehaviorOverrides.Parse(
                    _host.GetIniSection("pet"));
            _perchConfig = PetPerchConfig.Parse(
                _host.GetIniSection("pet"));
            if (_perchConfig.Mode ==
                    PetPerchMode.Off ||
                _settings.ReducedMotion ||
                !_settings.Enabled)
            {
                EndPerch("settings");
                EndExamine("settings");
            }
            _stack.Cap = _settings.ActStackCap;
            _toy.Radius = EffectiveToySizePx / 2;
            // live toggles end a carry sanely: toy off
            // or reduced motion drops it in place
            if (!_settings.ToyEnabled ||
                _settings.ReducedMotion)
            {
                DropToy("settings");
                DisarmCatch();
            }
            // editor 0 live-applied mid-flight ends
            // the catch act too (ball passes through)
            if (EditorWeight("toy-catch") <= 0)
                DisarmCatch();
            // keyboard opt-in off / editor 0 ends any
            // transform now and drops pressed caps;
            // subscription sync below unregisters the
            // shell observer when opt-in is off
            if (!_settings.KeyboardTransform ||
                EditorWeight("keyboard-transform") <= 0)
                _keyboard.Reset();
            SyncKeyboardGates();
            // float_size slider eases via Frame;
            // reduced motion snaps (no size animation)
            if (_settings.ReducedMotion)
                SnapFloatScale();
            else ApplySize();
            if (!_settings.HideOnFullscreen &&
                _hiddenForFullscreen)
            {
                // setting turned off mid-fullscreen-hide:
                // come back now, the callback will not
                // fire a restore we would honour
                _hiddenForFullscreen = false;
                if (_settings.Enabled && !IsVisible)
                    Show();
            }
            if (!_settings.Enabled)
            {
                HidePet();
                return;
            }
            if (!wasEnabled && !IsVisible) ShowPet();
            SyncAudioSubscription();
            SyncKeyboardSubscription();
            SyncToyWindow();
            SyncMirror();
            SyncToyMirror();
            _canvas.InvalidateVisual();
        }

        // click-through (oz dec 21 2026): ws_ex
        // transparent on the body window only -- the
        // toy stays grabbable, palette pet.poke still
        // pokes, toggle back via palette/context (when
        // off) / theme-window pet section. handler
        // guards below are belt to this brace (a click
        // already queued when the style flips).
        public bool ClickThroughStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd != IntPtr.Zero &&
                    (GetWindowLong(hwnd, GwlExStyle) &
                     WsExTransparent) != 0;
            }
        }

        private const int GwlExStyle = -20;
        private const int WsExTransparent = 0x20;

        // pass-click observer (oz dec 25 2026):
        // click-through clicks land underneath AND
        // count as pokes. WS_EX_TRANSPARENT sends
        // the click to the window below; a
        // WH_MOUSE_LL hook observes left-downs
        // without consuming them (always
        // CallNextHookEx, injected input ignored)
        // and pokes when the point is in the body
        // ellipse. installed only while
        // click-through is on and the pet visible.
        private IntPtr _passClickHook;
        private LowLevelMouseProc? _passClickProc;
        public bool PassClickHookInstalled =>
            _passClickHook != IntPtr.Zero;

        private delegate IntPtr LowLevelMouseProc(
            int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct MsllHookStruct
        {
            public int X;
            public int Y;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        private const int WhMouseLl = 14;
        private const int WmLButtonDown = 0x0201;
        private const uint LlMhfInjected = 0x01;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(
            int idHook, LowLevelMouseProc proc,
            IntPtr hMod, uint threadId);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(
            IntPtr hook);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(
            IntPtr hook, int nCode, IntPtr wParam,
            IntPtr lParam);
        [DllImport("kernel32.dll", CharSet =
            CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(
            string? name);

        private IntPtr PassClickCallback(int nCode,
            IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 &&
                    wParam.ToInt32() == WmLButtonDown &&
                    _settings.ClickThrough && IsVisible &&
                    !_closed)
                {
                    var info = Marshal
                        .PtrToStructure<MsllHookStruct>(
                            lParam);
                    if ((info.Flags &
                            LlMhfInjected) == 0)
                    {
                        var p = PointFromScreen(
                            new Point(info.X, info.Y));
                        // hit ellipse on both copies
                        // while split (slice 3)
                        var inMirror = false;
                        if (_mirror != null &&
                            _mirror.IsVisible)
                        {
                            var mp = _mirror
                                .PointFromScreen(
                                    new Point(info.X,
                                        info.Y));
                            inMirror =
                                _mirror.Canvas
                                    .HitRadiusX > 0
                                ? PetHitArea.Contains(
                                    mp.X, mp.Y,
                                    _mirror.Canvas
                                        .HitCentreX,
                                    _mirror.Canvas
                                        .HitCentreY,
                                    _mirror.Canvas
                                        .HitRadiusX,
                                    _mirror.Canvas
                                        .HitRadiusY)
                                : PetHitArea
                                    .ContainsWindowPoint(
                                        mp.X, mp.Y,
                                        _mirror.Width,
                                        _mirror.Height);
                        }
                        if (InBody(p) || inMirror)
                            Dispatcher.BeginInvoke(
                                new Action(() =>
                                {
                                    if (_settings
                                            .ClickThrough &&
                                        IsVisible &&
                                        !_closed)
                                        Poke();
                                }));
                    }
                }
            }
            catch { /* hook must never throw */ }
            return CallNextHookEx(_passClickHook,
                nCode, wParam, lParam);
        }

        private void SyncPassClickHook()
        {
            var want = _settings.ClickThrough &&
                IsVisible && !_closed;
            if (want && _passClickHook == IntPtr.Zero)
            {
                _passClickProc = PassClickCallback;
                _passClickHook = SetWindowsHookEx(
                    WhMouseLl, _passClickProc,
                    GetModuleHandle(null), 0);
                if (_passClickHook == IntPtr.Zero)
                    _host.Log("la.pet pass-click " +
                        "hook failed to install; " +
                        "clicks still pass through, " +
                        "pokes via pet.poke");
            }
            else if (!want &&
                     _passClickHook != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_passClickHook);
                _passClickHook = IntPtr.Zero;
                _passClickProc = null;
            }
        }

        // alt-tab hidden (oz dec 25 2026):
        // explicit toolwindow bits, appwindow
        // cleared -- ShowInTaskbar=false alone
        // left the pet/toy/bar in alt-tab.
        public bool ToolWindowStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                return hwnd != IntPtr.Zero &&
                    WindowChromeStyle.IsToolWindow(
                        GetWindowLong(hwnd,
                            GwlExStyle));
            }
        }

        private void ApplyToolWindowStyle()
        {
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLong(hwnd,
                GwlExStyle);
            var want = WindowChromeStyle
                .ToolWindow(style);
            if (want != style)
                SetWindowLong(hwnd, GwlExStyle, want);
        }

        private void ApplyClickThroughStyle()
        {
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero) return;
            var style = GetWindowLong(hwnd,
                GwlExStyle);
            var want = WindowChromeStyle.ToolWindow(
                _settings.ClickThrough
                    ? style | WsExTransparent
                    : style & ~WsExTransparent);
            if (want != style)
                SetWindowLong(hwnd, GwlExStyle, want);
            SyncPassClickHook();
            if (_settings.ClickThrough)
            {
                _dragging = false;
                if (_menu != null) _menu.IsOpen = false;
            }
        }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);

        private DateTime _lastSizeApply =
            DateTime.MinValue;
        private int _placedPx = int.MinValue;
        private int _placedPy = int.MinValue;
        private const uint SwpNoSize = 0x0001;
        private const uint SwpNoZOrder = 0x0004;
        private const uint SwpNoActivate = 0x0010;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy,
            uint uFlags);

        private void ApplySize()
        {
            // _floatScale eases toward the float_size
            // target in Frame (PetFloatScale); ApplySize
            // only renders the current scale, so a
            // behaviour starting/stopping never pops the
            // window size in one frame.
            var size = _settings.SizePx *
                _floatScale * DepthScale;
            // unclipped field margin (oz dec 19
            // 20:18): window = body x FieldSpan,
            // body px unchanged, click ellipse
            // stays body-sized below. quantized
            // (dec 29): z ease resized the layered
            // window every frame = surface realloc
            // + freeze frames; skip unchanged size
            var w = PetWindowGeometry
                .QuantizeSize(size *
                    PetForms.FieldSpan);
            if (Math.Abs(Width - w) < 0.01 &&
                Math.Abs(Height - w) < 0.01)
                return;
            // rate-limit continuous-ease resizes
            // (dec 29 z freeze: lateral movement +
            // glyph shuffle froze, only scale
            // changed -- layered resize blocked
            // the ui thread, dwm scaled the stale
            // bitmap). big jumps apply now; ease
            // steps at most ~8/s, animation and
            // shuffle compose through z travel.
            var now = DateTime.UtcNow;
            if (Math.Abs(Width - w) < 24 &&
                (now - _lastSizeApply)
                    .TotalMilliseconds < 120)
                return;
            _lastSizeApply = now;
            Width = w;
            Height = w;
        }

        // anything currently keeping him out of cage.
        // shared by MoveStep (spring home when false)
        // and the float-scale target (shrink on the
        // return leg, not at dock).
        private bool WantFloat(DateTime now) =>
            // room / gravity: he is out on the floor,
            // never docked home mid-terrarium
            _room != null || GravityOn ||
            _settings.ChaseMode is "wander" or "follow" ||
            PerchActive ||
            now < _chaseUntil || _toyChasing ||
            _carry.Active ||
            (_catchArmed && _catchVerdict ==
                PetToyCatchVerdict.Catch) ||
            _stack.Acts.Any(a => a.Behavior.Kind
                .StartsWith("cat-"));

        private void StepFloatScale(DateTime now,
            double dtFrames)
        {
            // explode freezes position/scale (web
            // parity): glyphs reassemble at the size
            // they left. viz/keyboard anchor holds
            // float state/size the same way MoveStep
            // holds position.
            if (Exploding ||
                PetVizField.Anchors(_stack.Acts
                    .Select(a => a.Behavior.Kind)) ||
                _keyboard.Envelope > 0.001)
                return;
            var target = PetFloatScale.Target(
                _floating, WantFloat(now),
                _settings.FloatSize);
            var next = PetFloatScale.Step(_floatScale,
                target, dtFrames,
                _settings.ReducedMotion);
            if (next == _floatScale) return;
            _floatScale = next;
            ApplySize();
            SyncWindowPos();
        }

        // snap with no visible pop: restore / show /
        // reduced-motion settings apply.
        private void SnapFloatScale()
        {
            _floatScale = PetFloatScale.Target(
                _floating, WantFloat(DateTime.UtcNow),
                _settings.FloatSize);
            ApplySize();
        }

        private void SyncAudioSubscription()
        {
            var want = _settings.Enabled &&
                _settings.AudioReactive && IsVisible &&
                !_closed;
            if (want && _audioSub == null)
                _audioSub = _host.SubscribeAudio(f =>
                    _audio.Push(f, DateTime.UtcNow));
            else if (!want && _audioSub != null)
            {
                _audioSub.Dispose();
                _audioSub = null;
            }
        }

        private PetKeyboardConfig KeyboardConfig =>
            new(_settings.KeyboardProbability,
                _settings.KeyboardCooldownSec,
                _settings.KeyboardIdleSec,
                _settings.KeyboardMaxSec,
                _settings.KeyboardBurstKeys,
                _settings.KeyboardBurstWindowMs,
                _settings.KeyboardMorphMs,
                _settings.KeyboardPressMs);

        private void SyncKeyboardGates()
        {
            _keyboard.OptIn =
                _settings.KeyboardTransform &&
                _settings.Enabled;
            _keyboard.Ceremony = _host.CeremonyActive;
            _keyboard.Fullscreen =
                _hiddenForFullscreen || _fullscreenNow;
            _keyboard.ExclusiveAct =
                _stack.HasExclusive || Exploding ||
                _carry.Active;
            _keyboard.ReducedMotion =
                _settings.ReducedMotion;
            var chip = KeyboardIndicatorVisible;
            if (chip != _kbChipShown)
            {
                _kbChipShown = chip;
                _host.SetStatusChip("pet.keyboard",
                    chip ? "⌨ pet" : null,
                    "keyboard transform observing" +
                    " -- click for pet settings",
                    "pet");
            }
            _keyboard.EditorWeightPct =
                EditorWeight("keyboard-transform");
            _keyboard.Batt = _batt;
        }

        private void SyncKeyboardSubscription()
        {
            var want = _settings.Enabled &&
                _settings.KeyboardTransform &&
                IsVisible && !_hiddenForFullscreen &&
                !_fullscreenNow && !_closed;
            if (want && _keycapSub == null)
            {
                _keycapSub = _host.SubscribeKeycaps(
                    OnKeycap, OnCeremonyChanged);
                _host.Log("la.pet keyboard transform " +
                    "observing (opt-in on; badge " +
                    "shown; no key data logged/" +
                    "stored)");
            }
            else if (!want && _keycapSub != null)
            {
                _keycapSub.Dispose();
                _keycapSub = null;
                _keyboard.Reset();
            }
            SyncKeyboardGates();
        }

        // keycap event: identity lights that cap
        // this frame and is dropped by the state
        // machine on key-up/press-tail/end. nothing
        // here logs or persists key data; transition
        // strings are fixed vocabulary.
        private void OnKeycap(KeycapEvent ev)
        {
            // coalesce only (oz dec 20 14:28 cst
            // pause): no gates/feed/render on the
            // raw-input path; frame drains latest
            // state per cap once per tick
            if (_closed) return;
            var scan = ev.ScanCode;
            var extended = ev.Extended;
            if (scan == 0)
            {
                var fallback = PetKeyboardLayouts
                    .ScanForVirtualKey(ev.VirtualKey);
                if (fallback == null) return;
                scan = fallback.Value.Scan;
                extended = fallback.Value.Extended;
            }
            _keycaps.Enqueue(scan, extended,
                ev.Down);
        }

        public void DrainKeycaps()
        {
            if (_keycaps.Pending == 0) return;
            SyncKeyboardGates();
            _keycaps.Drain(64,
                (scan, extended, down) =>
            {
                var transition =
                    _keyboard.FeedKeycap(
                        scan, extended, down,
                        DateTimeOffset.UtcNow
                            .ToUnixTimeMilliseconds(),
                        KeyboardConfig,
                        _rng.NextDouble);
                if (transition == null) return;
                if (_keyboard.Active)
                {
                    foreach (var inst in _stack.Acts
                                 .ToList())
                        if (inst.Behavior.Kind
                                .StartsWith("viz-") ||
                            inst.Behavior.Kind ==
                                "shape")
                            _stack.Remove(
                                inst.Behavior.Id);
                    _lastActId =
                        "keyboard-transform";
                    _lastRun["keyboard-transform"] =
                        DateTimeOffset.UtcNow
                            .ToUnixTimeMilliseconds();
                }
                DebugLog(transition);
            });
        }

        private void OnCeremonyChanged(bool active)
        {
            // shell already stopped forwarding; end
            // the form immediately, drop pressed caps
            _keyboard.Ceremony = active;
            if (active) _keycaps.Clear();
            if (active && _keyboard.Active)
            {
                _keyboard.Reset();
                DebugLog("keyboard transform off " +
                    "(passkey ceremony)");
            }
            _canvas.InvalidateVisual();
        }

        public void ShowPet()
        {
            if (!_placed) PlaceHome();
            SnapFloatScale();
            SyncWindowPos();
            Show();
            ApplyToolWindowStyle();
            SyncPassClickHook();
            SyncToyWindow();
            HookRendering();
            _slow.Start();
            SyncAudioSubscription();
            SyncKeyboardSubscription();
            _ = FetchBatteryAsync(force: true);
            _canvas.InvalidateVisual();
        }

        public void HidePet()
        {
            // hiding the pet closes the terrarium too;
            // fullscreen hide uses Hide() directly and
            // leaves the room standing
            if (_room != null) ToggleRoom();
            EndPerch("hidden");
            EndExamine("hidden");
            if (_menu != null) _menu.IsOpen = false;
            UnhookRendering();
            _slow.Stop();
            _audioSub?.Dispose();
            _audioSub = null;
            _keycapSub?.Dispose();
            _keycapSub = null;
            _keyboard.Reset();
            Hide();
            SyncPassClickHook();
            _toyWindow?.Hide();
            _particles?.Hide();
            _mirror?.Hide();
            _toyMirror?.Hide();
        }

        // generation drain (tier 2): stop timers, close
        // every window, unregister from the shell, drop
        // the http client. after this the module holds
        // no root the shell can see; unload verifies.
        public void ClosePet()
        {
            if (_closed) return;
            _closed = true;
            SyncPassClickHook();
            UnhookRendering();
            _slow.Stop();
            _audioSub?.Dispose();
            _audioSub = null;
            _keycapSub?.Dispose();
            _keycapSub = null;
            _keyboard.Reset();
            try { _room?.Close(); } catch { }
            _room = null;
            _roomHandle?.Dispose();
            _roomHandle = null;
            try { _toyWindow?.Close(); } catch { }
            try { _particles?.Close(); } catch { }
            try { _mirror?.Close(); } catch { }
            try { _toyMirror?.Close(); } catch { }
            try { Close(); } catch { }
            _toyHandle?.Dispose();
            _particleHandle?.Dispose();
            _mirrorHandle?.Dispose();
            _toyMirrorHandle?.Dispose();
            _windowHandle?.Dispose();
            _toyHandle = null;
            _particleHandle = null;
            _mirrorHandle = null;
            _toyMirrorHandle = null;
            _windowHandle = null;
            _http.Dispose();
        }

        // snapshot handoff state (tier 2): live bits ini
        // does not carry -- toy position/placed, floating,
        // visibility. clicks/scars/home ride ini already
        // and are re-read by the new generation; they are
        // included so a swap mid-poke loses nothing.
        public (double HomeX, double HomeY, bool Placed,
            bool ToyPlaced) SnapshotState =>
            (_homeX, _homeY, _placed, _toyPlaced);

        public void RestoreState(double homeX, double homeY,
            bool floating, bool toyPlaced,
            double toyX, double toyY)
        {
            _homeX = homeX;
            _homeY = homeY;
            _cx = homeX;
            _cy = homeY;
            _desiredX = homeX;
            _desiredY = homeY;
            _placed = true;
            _floating = floating;
            // generation swap mid-float: land at float
            // size, do not re-grow from normal
            _floatScale = floating
                ? Math.Max(0.1,
                    _settings.FloatSize / 100)
                : 1;
            _toyPlaced = toyPlaced;
            if (toyPlaced)
            {
                _toy.X = toyX;
                _toy.Y = toyY;
                _toy.Vx = 0;
                _toy.Vy = 0;
            }
            ApplySize();
            SyncWindowPos();
        }

        private Rect WorkArea()
        {
            // room mode: the terrarium client rect is
            // the work area (domain swap, slice 4) --
            // every clamp/wander/target already keys
            // off WorkArea, so the room inherits them
            if (_room != null)
                return _room.ClientRectScreen();
            // cached per centre cell (PetBoundsCache):
            // AllScreens enumeration per call, many
            // calls per frame, froze the ui thread
            var now = DateTime.UtcNow;
            var cellX = PetBoundsCache.Cell(_cx);
            var cellY = PetBoundsCache.Cell(_cy);
            if (_workAreaCache.TryGet(now, cellX,
                    cellY, out var cachedWork))
                return cachedWork;
            var work = ComputeWorkArea();
            _workAreaCache.Store(now, cellX, cellY,
                work);
            return work;
        }

        private Rect ComputeWorkArea()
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

        // union of every monitor's work area, dips
        // (zoomies legs cross monitors; the
        // per-monitor WorkArea clamp would pin him
        // at the seam). same coordinate shape as
        // WorkArea().
        private Rect DesktopWorkBounds()
        {
            var now = DateTime.UtcNow;
            if (_desktopBoundsCache.TryGet(now, 0, 0,
                    out var cachedBounds))
                return cachedBounds;
            var bounds = ComputeDesktopWorkBounds();
            _desktopBoundsCache.Store(now, 0, 0,
                bounds);
            return bounds;
        }

        private Rect ComputeDesktopWorkBounds()
        {
            try
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                var union = Rect.Empty;
                foreach (var screen in System.Windows
                    .Forms.Screen.AllScreens)
                {
                    var wa = screen.WorkingArea;
                    var r = new Rect(
                        wa.Left / dpi.DpiScaleX,
                        wa.Top / dpi.DpiScaleY,
                        wa.Width / dpi.DpiScaleX,
                        wa.Height / dpi.DpiScaleY);
                    union = union.IsEmpty
                        ? r : Rect.Union(union, r);
                }
                if (!union.IsEmpty) return union;
            }
            catch { /* primary below */ }
            return SystemParameters.WorkArea;
        }

        // travel domain: room client rect while the
        // room is open (wrap within the room), else
        // the desktop work-area union (slice 3)
        private Rect DomainBounds() =>
            _room != null
                ? _room.ClientRectScreen()
                : DesktopWorkBounds();

        // wrap modality gates (slice 3): setting
        // on + not reduced motion. reduced motion
        // = clamp/bounce exactly as before.
        private bool WrapOn =>
            (_settings.WrapEnabled ||
             // explicit preview/dispatch of cat-wrap
             // performs forced even with the toggle
             // off (spec: forced only there)
             (_wrapActForced && _stack.Acts.Any(a =>
                 a.Behavior.Kind == "cat-wrap"))) &&
            !_settings.ReducedMotion;
        private bool ToyWrapOn => WrapOn &&
            _settings.ToyWrap;
        // toroidal domain width, 0 when wrap off
        private double WrapWidth => WrapOn
            ? DomainBounds().Width : 0;

        private double ToroidalDist(double ax,
            double ay, double bx, double by) =>
            PetWrapMath.Distance(ax, ay, bx, by,
                WrapWidth);

        // split-body mirror sync: alive only while
        // the body straddles a domain edge; fixed
        // size = primary, offset exactly one
        // domain width, same y. hidden on
        // fullscreen/explode/reduced/wrap-off --
        // ceremony/overlay hide covers it via host
        // registration like the particle window.
        private void SyncMirror()
        {
            var show = WrapOn && IsVisible &&
                !_hiddenForFullscreen && !Exploding &&
                !_closed;
            double? mirrorX = null;
            var domain = show
                ? DomainBounds() : Rect.Empty;
            if (show)
            {
                // body extent, not window half: the
                // 1.6x field margin mirroring read
                // as a second partial cat (oz
                // dec 30). act offset shifts the
                // rendered body inside the window.
                var bodyPx = Width /
                    PetForms.FieldSpan;
                var bodyOffsetX =
                    _canvas.HitRadiusX > 0
                        ? _canvas.HitCentreX -
                            Width / 2
                        : 0;
                mirrorX = PetWrapMath
                    .BodyStraddleMirrorCentre(
                        _cx, bodyOffsetX,
                        bodyPx * PetWrapMath
                            .BodyExtentHalfBody,
                        domain.Left, domain.Width);
            }
            if (mirrorX == null)
            {
                _mirror?.Hide();
                return;
            }
            if (_mirror == null)
            {
                _mirror = new PetMirrorWindow();
                _mirror.Canvas.Pet = this;
                _mirrorHandle = _host.RegisterWindow(
                    _mirror,
                    new ModuleWindowDescriptor
                    {
                        Key = "pet-mirror",
                        Title = "la.pet mirror",
                        DefaultPinned = true,
                        HideOnFullscreen = true,
                        ClickThrough = true,
                    });
                _mirror.Closed += (_, _) =>
                {
                    _mirror = null;
                    _mirrorHandle?.Dispose();
                    _mirrorHandle = null;
                };
                // poke/menu on the mirror copy too;
                // click-through passes the click and
                // the pass-click hook tests both
                _mirror.Poked += () =>
                {
                    if (!_settings.ClickThrough)
                        Poke();
                };
                _mirror.PressDown += (screen, scruff) =>
                {
                    if (!_settings.ClickThrough)
                        BeginPress(screen, scruff);
                };
                _mirror.PressMove += screen =>
                    MovePress(screen);
                _mirror.PressUp += () => EndPress();
                _mirror.RightClicked += () =>
                {
                    if (!_settings.ClickThrough &&
                        _mirror != null)
                        ShowContextMenu(_mirror);
                };
            }
            _mirror.Place(mirrorX.Value, _cy +
                (DepthOn ? PetDepth.HorizonOffset(
                    _z, DomainBounds().Height,
                    _settings.DepthIntensity) : 0),
                Width, Height);
            if (!_mirror.IsVisible) _mirror.Show();
            _mirror.Canvas.InvalidateVisual();
        }

        // toy split rendering (slice 3): mirror
        // copy offset one domain width while the
        // toy straddles; click-through always
        // (grab the primary; the mirror is the
        // entering sliver). primary may sit
        // partially offscreen -- same scoped
        // exception as the body.
        private void SyncToyMirror()
        {
            var show = ToyWrapOn && _toy.Visible &&
                IsVisible && !_hiddenForFullscreen &&
                !_toy.Dragging && !_closed;
            double? mirrorX = null;
            if (show)
            {
                var domain = DomainBounds();
                mirrorX = PetWrapMath.MirrorCentreX(
                    _toy.X, EffectiveToySizePx / 2,
                    domain.Left, domain.Width);
            }
            if (mirrorX == null)
            {
                _toyMirror?.Hide();
                return;
            }
            if (_toyMirror == null)
            {
                _toyMirror = new PetToyWindow();
                _toyMirror.IsHitTestVisible = false;
                // IsHitTestVisible alone does not pass
                // OS clicks on a layered window; the
                // mirror sliver needs the transparent
                // ex-style like the particle window
                _toyMirror.ClickThroughMirror = true;
                _toyMirrorHandle = _host
                    .RegisterWindow(_toyMirror,
                    new ModuleWindowDescriptor
                    {
                        Key = "pet-toy-mirror",
                        Title = "la.pet toy mirror",
                        DefaultPinned = true,
                        HideOnFullscreen = true,
                        ClickThrough = true,
                    });
                _toyMirror.Closed += (_, _) =>
                {
                    _toyMirror = null;
                    _toyMirrorHandle?.Dispose();
                    _toyMirrorHandle = null;
                };
            }
            _toyMirror.Place(mirrorX.Value, ToyRenderY,
                EffectiveToySizePx);
            if (_toyWindow != null)
            {
                _toyMirror.Canvas.Glyph =
                    _toyWindow.Canvas.Glyph;
                _toyMirror.Canvas.Hue =
                    _toyWindow.Canvas.Hue;
                _toyMirror.Canvas.Time =
                    _toyWindow.Canvas.Time;
                _toyMirror.Canvas.Carried =
                    _toyWindow.Canvas.Carried;
                _toyMirror.Canvas.Settled =
                    _toyWindow.Canvas.Settled;
            }
            if (!_toyMirror.IsVisible)
                _toyMirror.Show();
            _toyMirror.Canvas.InvalidateVisual();
        }


        // ---- room mode + gravity (slice 4) ----

        // open/close the terrarium. open: fresh room
        // (knocked-off things reset on reopen --
        // session persistence default, oz open
        // question), pet + toy move in, gravity per
        // gravity_room. close: back home on the
        // desktop, toy beside him.
        public string ToggleRoom()
        {
            if (_room != null)
            {
                var room = _room;
                _room = null;
                _roomHandle?.Dispose();
                _roomHandle = null;
                _gravityEngaged = false;
                _toyAnchor.Clear();
                try { room.Close(); } catch { }
                _cx = _homeX; _cy = _homeY;
                _desiredX = _cx; _desiredY = _cy;
                _vx = _vy = 0;
                _floating = false;
                if (_toy.Visible) RecallToy();
                SyncWindowPos();
                _canvas.InvalidateVisual();
                DebugLog("room closed");
                return "la.pet room closed";
            }
            EndPerch("room");
            EndExamine("room");
            var wa = SystemParameters.WorkArea;
            _room = new PetRoomWindow
            {
                Left = wa.Left + Math.Max(0,
                    (wa.Width - 880) / 2),
                Top = wa.Top + Math.Max(0,
                    (wa.Height - 620) / 2),
            };
            _room.CommandRouter = CommandRouter;
            _roomHandle = _host.RegisterWindow(_room,
                new ModuleWindowDescriptor
                {
                    Key = "pet-room",
                    Title = "la.pet room",
                    DefaultPinned = false,
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _room.RoomMoved += OnRoomMoved;
            _room.ClickedAt += (x, y) =>
            {
                if (_room == null) return;
                var rect = _room.ClientRectScreen();
                _roomAttract = (rect.Left + x,
                    rect.Top + y);
                _roomAttractUntil = DateTime.UtcNow +
                    TimeSpan.FromSeconds(6);
                _lastInteract = DateTime.UtcNow;
            };
            _room.Closed += (_, _) =>
            {
                // user closed the window itself: same
                // exit as the command, no double-close
                if (_room == null) return;
                _room = null;
                _roomHandle?.Dispose();
                _roomHandle = null;
                _gravityEngaged = false;
                _toyAnchor.Clear();
                _cx = _homeX; _cy = _homeY;
                _desiredX = _cx; _desiredY = _cy;
                _vx = _vy = 0;
                _floating = false;
                if (_toy.Visible) RecallToy();
                SyncWindowPos();
                DebugLog("room closed (window)");
            };
            _room.Show();
            _room.Activate();
            var client = _room.ClientRectScreen();
            _roomRect = client;
            _floating = true;
            _cx = client.Left + client.Width / 2;
            _cy = client.Bottom - Width * 0.55;
            _desiredX = _cx; _desiredY = _cy;
            _vx = _vy = 0;
            _gravityEngaged = false;
            if (!_toy.Visible && _settings.ToyEnabled)
                SyncToyWindow();
            if (_toy.Visible)
            {
                _toy.X = client.Left +
                    client.Width * 0.72;
                _toy.Y = client.Bottom - 80;
                _toy.Vx = _toy.Vy = 0;
                _toyAnchor.Clear();
                SyncToyWindow();
            }
            SyncWindowPos();
            _canvas.InvalidateVisual();
            DebugLog("room open gravity=" +
                (_settings.GravityRoom ? "on" : "off"));
            return "la.pet room open" +
                (_settings.GravityRoom
                    ? " (gravity on)" : "");
        }

        public string ResetRoom()
        {
            if (_room == null) return "no room open";
            _room.Layout.ResetKnockables();
            _room.InvalidateRoom();
            return "shelf things reset";
        }

        // room window dragged/resized: everything
        // inside rides the delta (terrarium contents
        // are anchored to the room, not the screen)
        private void OnRoomMoved()
        {
            if (_room == null) return;
            var rect = _room.ClientRectScreen();
            var dx = rect.Left - _roomRect.Left;
            var dy = rect.Top - _roomRect.Top;
            _roomRect = rect;
            if (dx == 0 && dy == 0) return;
            _cx += dx; _cy += dy;
            _desiredX += dx; _desiredY += dy;
            if (_roomAttract is { } at)
                _roomAttract = (at.X + dx, at.Y + dy);
            _gravity.ShiftBy(dx, dy);
            if (_toy.Visible && !_toy.Dragging)
            {
                _toy.X += dx; _toy.Y += dy;
                _toyAnchor.ShiftBy(dx, dy);
                SyncToyWindow();
            }
            SyncWindowPos();
        }

        // live platform list for the modality: room
        // furniture, or desktop floor + window tops
        // (sides climbable) + reluctant bare edges.
        // the anchored surface's rect refreshes every
        // frame so a dragged window carries him
        // delta-for-delta between pane samples.
        private List<PetPlatform> CurrentPlatforms()
        {
            if (_room != null)
            {
                var rect = _room.ClientRectScreen();
                return _room.Layout.PlatformsAt(
                    rect.Left, rect.Top);
            }
            var wa = WorkArea();
            var dom = DomainBounds();
            var platforms = new List<PetPlatform>
            {
                PetPlatform.FloorAt(dom.Left,
                    dom.Right, wa.Bottom),
                new()
                {
                    Id = -101, Left = dom.Left - 30,
                    Right = dom.Left, Top = wa.Top,
                    Bottom = wa.Bottom,
                    Kind = PetPlatformKind.Edge,
                    ClimbableSides = false,
                    Reluctant = true,
                },
                new()
                {
                    Id = -102, Left = dom.Right,
                    Right = dom.Right + 30,
                    Top = wa.Top, Bottom = wa.Bottom,
                    Kind = PetPlatformKind.Edge,
                    ClimbableSides = false,
                    Reluctant = true,
                },
            };
            foreach (var pane in SamplePanes(
                         forGravity: true))
            {
                var left = pane.X;
                var top = pane.Y;
                var right = pane.X + pane.W;
                var bottom = pane.Y + pane.H;
                if (pane.Id == _gravity.SupportId ||
                    pane.Id == _toyAnchor.SurfaceId)
                {
                    // anchored window: fresh rect now,
                    // not at the 600ms pane cadence
                    if (GetWindowRect(
                            new IntPtr(pane.Id),
                            out var r))
                    {
                        var dpi = VisualTreeHelper
                            .GetDpi(this);
                        left = r.Left / dpi.DpiScaleX;
                        top = r.Top / dpi.DpiScaleY;
                        right = r.Right / dpi.DpiScaleX;
                        bottom = r.Bottom /
                            dpi.DpiScaleY;
                    }
                }
                platforms.Add(new PetPlatform
                {
                    Id = pane.Id,
                    Left = left, Top = top,
                    Right = right, Bottom = bottom,
                    Kind = PetPlatformKind.WindowTop,
                });
            }
            return platforms;
        }

        // gravity travel: desired centre reinterpreted
        // as a surface + x on it. zoomies sprint the
        // floor, rally intercept lands on a surface,
        // loaf stays where grounded (shelf included),
        // follow climbs toward the cursor's height.
        private void GravityMoveStep(DateTime now,
            double desiredX, double desiredY,
            double cap, double dtFrames,
            bool zooming)
        {
            var body = Width / PetForms.FieldSpan;
            var feetOffset = body * 0.44;
            var bodyMargin = body * 0.30;
            var platforms = CurrentPlatforms();
            var dom = DomainBounds();
            var wa = WorkArea();
            if (!_gravityEngaged ||
                Math.Abs(_gravity.X - _cx) > 240 ||
                Math.Abs(_gravity.Y - _cy) > 240)
            {
                // engage (or re-engage after drag /
                // explode / teleport): airborne from
                // here, spring velocity converted --
                // flipping gravity on mid-air drops
                // him, that is a feature
                _gravity.Engage(_cx, _cy,
                    _vx * 60, _vy * 60);
                _gravityEngaged = true;
                EndPerch("gravity");
                EndExamine("gravity");
                DebugLog("gravity engaged (" +
                    (_room != null ? "room" :
                        "desktop") + ")");
            }
            var desiredFeetY = desiredY + feetOffset;
            if (zooming)
                // zoomies sprint the floor
                desiredFeetY = platforms
                    .First(p => p.Kind ==
                        PetPlatformKind.Floor).Top;
            _gravity.PreferClimb = _stack.Acts.Any(
                a => a.Behavior.Kind == "cat-climb");
            if (_climbActTargetId >= 0 &&
                _gravity.PreferClimb)
            {
                var dest = platforms.FirstOrDefault(
                    p => p.Id == _climbActTargetId);
                if (dest != null)
                {
                    desiredX = dest.CentreX;
                    desiredFeetY = dest.Top;
                }
            }
            if (_room != null &&
                now < _roomAttractUntil &&
                _roomAttract is { } attract)
            {
                desiredX = attract.X;
                desiredFeetY = attract.Y + feetOffset;
            }
            if (WrapOn)
                desiredX = PetWrapMath.UnwrapNear(
                    desiredX, _gravity.X, dom.Width);
            var dt = dtFrames / 60;
            // substep so landing crossing tests stay
            // honest at hitchy frame rates
            var steps = Math.Max(1,
                (int)Math.Ceiling(dtFrames));
            for (var i = 0; i < steps; i++)
                _gravity.Step(dt / steps, platforms,
                    desiredX, desiredFeetY, cap,
                    feetOffset, bodyMargin,
                    dom.Left, dom.Right, wa.Top,
                    wrapX: WrapOn);
            _cx = _gravity.X;
            _cy = _gravity.Y;
            _vx = _gravity.Vx / 60;
            _vy = _gravity.Vy / 60;
            if (_gravity.JustLanded &&
                _gravity.LastLandImpact > 420)
            {
                SpawnImpactSparkle(_cx,
                    _cy + feetOffset);
                DebugLog("gravity landed impact=" +
                    (int)_gravity.LastLandImpact +
                    " squash=" +
                    _gravity.Squash.ToString("0.00"));
            }
            if (_gravity.AnchorBroke)
                DebugLog("gravity anchor broke: " +
                    "surface vanished, falling");
            SyncWindowPos();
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
            // horizon coupling: far rises, near sinks
            // (render offset; locomotion owns _cy)
            var horizon = DepthOn
                ? PetDepth.HorizonOffset(_z,
                    DomainBounds().Height,
                    _settings.DepthIntensity)
                : 0;
            var left = _cx - Width / 2;
            var top = _cy + horizon - Height / 2;
            // one atomic SetWindowPos, skip only
            // when the rounded physical pixel is
            // unchanged (oz dec 30 walk jitter:
            // Left= then Top= presented intermediate
            // geometry on diagonal travel, and the
            // dec 29 sub-dip skip stair-stepped
            // slow movement -- placed position held
            // then jumped 0.5dip+ every other frame
            // under ~30 dip/s)
            var hwnd = new WindowInteropHelper(this)
                .Handle;
            if (hwnd == IntPtr.Zero)
            {
                Left = left;
                Top = top;
                return;
            }
            var dpi = VisualTreeHelper.GetDpi(this);
            var px = (int)Math.Round(
                left * dpi.DpiScaleX);
            var py = (int)Math.Round(
                top * dpi.DpiScaleY);
            if (px == _placedPx && py == _placedPy)
                return;
            _placedPx = px;
            _placedPy = py;
            SetWindowPos(hwnd, IntPtr.Zero, px, py,
                0, 0, SwpNoSize | SwpNoZOrder |
                SwpNoActivate);
            Left = left;
            Top = top;
        }

        // depth step (slice 5): act opinion wins
        // (declared depth param, else kind target),
        // else whim drift to a new plane every
        // ~18-35s while out; docked/reduced-motion/
        // disabled eases back to neutral. grounded
        // on a platform: surface z is the target.
        private void StepDepth(DateTime now,
            double dtSec)
        {
            if (!DepthOn)
            {
                if (_z != 0)
                {
                    _z = PetDepth.Step(_z, 0, dtSec,
                        1.2);
                    ApplySize();
                    SyncWindowPos();
                }
                return;
            }
            double? target = null;
            foreach (var a in _stack.Acts)
            {
                // contact plane (dec 29): bat-toy's
                // depth param is the TOY impulse z,
                // not the cat's plane -- taking it
                // as cat target moved him off the
                // toy plane before the swing and
                // the paw whiffed past in z. knock
                // matches the toy plane, bat matches
                // the cursor plane (neutral).
                if (a.Behavior.Kind == "cat-knock" &&
                    _toy.Visible)
                {
                    target = _toy.Z;
                    continue;
                }
                if (a.Behavior.Kind == "cat-bat")
                {
                    target = 0;
                    continue;
                }
                var t = PetDepth.ActTarget(
                    a.Behavior.Kind,
                    a.Params.ContainsKey("depth")
                        ? a.Param("depth", 0)
                        : null);
                if (t != null) target = t;
            }
            // stationary/display lock (dec 29):
            // sleep/nap/loaf/keyboard/viz/examine/
            // perch hold current z; whim and kind
            // opinions do not preempt
            if (_keyboard.FormVisible ||
                ExamineActive || PerchActive ||
                _stack.Acts.Any(a =>
                    PetDepth.LocksZ(
                        a.Behavior.Kind)))
                target = _z;
            // rally/intercept: match toy plane so
            // contact can land (3d intercept)
            if (target == null && _chain != null &&
                _toy.Visible)
                target = _toy.Z;
            if (target == null)
            {
                // whim drift docked too (dec 29: z
                // never seen -- docked eased to
                // neutral, so in sometimes mode
                // excursions only lived inside
                // brief float windows). docked
                // amplitude smaller, still obvious:
                // scale 0.76..1.32 at intensity 100.
                if (now >= _zWhimUntil)
                {
                    var amp = _floating ||
                        _room != null ? 0.9 : 0.55;
                    _zTarget = (_rng.NextDouble() *
                        2 - 1) * amp;
                    _zWhimUntil = now.AddSeconds(
                        12 + _rng.NextDouble() * 12);
                    target = _zTarget;
                }
                else target = _zTarget;
            }
            var next = PetDepth.Step(_z,
                target.Value, dtSec);
            _zVel = dtSec > 0
                ? (next - _z) / dtSec : 0;
            if (next == _z) return;
            _z = next;
            ApplySize();
            SyncWindowPos();
            _canvas.InvalidateVisual();
        }

        // ---- right-click menu (oz dec 19 2026) ----
        // body ellipse only, same hit area as poke;
        // right-click never pokes, never drops a carry.
        // items route through pet command actions.
        // menu is a popup, not a deck window: it closes
        // on any click elsewhere (StaysOpen false) and
        // on fullscreen hide, so it cannot sit over a
        // passkey picker; ceremony drop still covers
        // the pet window itself.
        private ContextMenu? _menu;

        // one hit shape for poke + menu: the ellipse
        // the canvas paints alpha-1 (PetHitArea),
        // following act offset/scale. before first
        // render, the centred fallback.
        private bool InBody(Point p) =>
            _canvas.HitRadiusX > 0
                ? PetHitArea.Contains(p.X, p.Y,
                    _canvas.HitCentreX,
                    _canvas.HitCentreY,
                    _canvas.HitRadiusX,
                    _canvas.HitRadiusY)
                : PetHitArea.ContainsWindowPoint(
                    p.X, p.Y, Width, Height);

        private void OnRightMouseDown(object sender,
            MouseButtonEventArgs e)
        {
            if (_settings.ClickThrough || _dragging ||
                !InBody(e.GetPosition(this)))
                return;
            e.Handled = true;
            ShowContextMenu(this);
        }

        internal void ShowContextMenu(
            FrameworkElement target)
        {
            _menu?.SetValue(
                ContextMenu.IsOpenProperty, false);
            var menu = new ContextMenu
            {
                PlacementTarget = target,
                // pin to the click point: the pet keeps
                // moving under an open menu, the menu
                // must not chase the window
                Placement = System.Windows.Controls
                    .Primitives.PlacementMode.MousePoint,
                StaysOpen = false,
            };
            foreach (var item in PetContextMenu.Build(
                         _settings.ChaseMode,
                         _settings.ClickThrough,
                         _settings.WrapEnabled,
                         roomOpen: RoomOpen,
                         gravityOn: GravityOn,
                         depthOn: DepthOn))
                menu.Items.Add(MenuItemFor(item));
            _menu = menu;
            menu.IsOpen = true;
        }

        private MenuItem MenuItemFor(PetMenuItem item)
        {
            var mi = new MenuItem
            {
                Header = item.Label,
                IsChecked = item.Checked,
            };
            if (item.Children.Count > 0)
            {
                foreach (var child in item.Children)
                    mi.Items.Add(MenuItemFor(child));
            }
            else
            {
                var action = item.Action;
                mi.Click += (_, _) =>
                    CommandRouter?.Invoke(action);
            }
            return mi;
        }

        // ---- input: click = poke, quick drag =
        // drag-select beneath, hold/scruff/alt
        // drag = carry home (oz dec 30 2026
        // drag-select; jan 1 2027 carry made
        // visible + reliable; PetDragGesture
        // holds the decision). primary body and
        // wrap mirror copy share this state
        // machine -- mirror carry was poke/forward
        // only, so at the wrap edge most of him
        // could not be dragged at all. ----

        // normalized y in the hit ellipse:
        // -1 top, +1 bottom. scruff band test.
        private static double NormalizedY(
            Point p, PetCanvas canvas, double height)
        {
            if (canvas.HitRadiusY > 0)
                return (p.Y - canvas.HitCentreY) /
                    canvas.HitRadiusY;
            return height > 0
                ? (p.Y - height / 2) / (height / 2)
                : 0;
        }

        private void OnMouseDown(object sender,
            MouseButtonEventArgs e)
        {
            var p = e.GetPosition(this);
            if (_settings.ClickThrough || !InBody(p))
                return;
            e.Handled = true;
            CaptureMouse();
            BeginPress(PointToScreen(p),
                PetDragGesture.IsScruff(
                    NormalizedY(p, _canvas, Height)));
        }

        internal void BeginPress(
            Point screen, bool scruff)
        {
            if (_menu != null) _menu.IsOpen = false;
            _dragging = true;
            _dragMoved = false;
            _dragGrabbed = false;
            _dragDownAt = DateTime.UtcNow;
            _dragStart = screen;
            _dragHomeX = _cx;
            _dragHomeY = _cy;
            var decision = PetDragGesture.Decide(
                0, 0,
                alt: (System.Windows.Input.Keyboard.Modifiers
                    & ModifierKeys.Alt) != 0,
                inRoom: _room != null,
                released: false,
                scruff: scruff);
            if (decision == PetDragDecision.GrabCat)
                EngageGrab();
            else
            {
                // hold still = scruff grab engages
                // even before the first move; the
                // frame loop ramps the squash cue
                // over the hold so it is visible
                // building, not a secret timer
                _holdTimer ??= new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(
                        PetDragGesture.HoldMs),
                };
                _holdTimer.Tick -= OnHoldTick;
                _holdTimer.Tick += OnHoldTick;
                _holdTimer.Stop();
                _holdTimer.Start();
            }
        }

        private void OnHoldTick(
            object? sender, EventArgs e)
        {
            _holdTimer?.Stop();
            if (_dragging && !_dragGrabbed)
                EngageGrab();
        }

        private void EngageGrab()
        {
            _dragGrabbed = true;
            EndPerch("drag");
            EndExamine("drag");
            // visible engage: full flinch + move
            // cursor, unmistakable next to the
            // hold-progress squash ramp
            _pokeAmp = 30;
            Cursor = System.Windows.Input.Cursors.SizeAll;
            if (_mirror != null)
                _mirror.Cursor =
                    System.Windows.Input.Cursors.SizeAll;
        }

        private void EndGrabCursor()
        {
            Cursor = null;
            if (_mirror != null) _mirror.Cursor = null;
        }

        private void OnMouseMove(object sender,
            MouseEventArgs e)
        {
            if (!_dragging) return;
            e.Handled = true;
            MovePress(PointToScreen(
                e.GetPosition(this)));
        }

        // returns true when the press forwarded
        // as drag-select (caller releases its
        // capture; the app beneath owns it now)
        internal bool MovePress(Point p)
        {
            if (!_dragging) return false;
            var dx = p.X - _dragStart.X;
            var dy = p.Y - _dragStart.Y;
            var dpi = VisualTreeHelper.GetDpi(this);
            if (!_dragGrabbed)
            {
                var movedDip = Math.Sqrt(
                    Math.Pow(dx / dpi.DpiScaleX, 2) +
                    Math.Pow(dy / dpi.DpiScaleY, 2));
                var decision = PetDragGesture.Decide(
                    (DateTime.UtcNow - _dragDownAt)
                        .TotalMilliseconds,
                    movedDip, alt: false,
                    inRoom: false, released: false);
                if (decision ==
                    PetDragDecision.ForwardSelect)
                {
                    // drag-select: hand the press
                    // to the app beneath at the
                    // original point; the cat is
                    // untouched, no poke, no carry
                    _holdTimer?.Stop();
                    _dragging = false;
                    EndGrabCursor();
                    ReleaseMouseCapture();
                    if (!PetDragForward.Forward(
                            _dragStart, p))
                        _host.Log("la.pet drag-select " +
                            "forward blocked " +
                            "(SendInput delivered " +
                            "nothing)");
                    return true;
                }
                if (decision ==
                    PetDragDecision.GrabCat)
                    EngageGrab();
                else return false;
            }
            if (Math.Abs(dx) + Math.Abs(dy) > 6)
                _dragMoved = true;
            if (_dragMoved)
                _chain?.Cancel("drag",
                    immediate: false);
            if (!_dragMoved) return false;
            _cx = _dragHomeX + dx / dpi.DpiScaleX;
            _cy = _dragHomeY + dy / dpi.DpiScaleY;
            _vx = _vy = 0;
            SyncWindowPos();
            return false;
        }

        private void OnMouseUp(object sender,
            MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            e.Handled = true;
            ReleaseMouseCapture();
            EndPress();
        }

        internal void EndPress()
        {
            if (!_dragging) return;
            _holdTimer?.Stop();
            _dragging = false;
            EndGrabCursor();
            if (_dragGrabbed && _dragMoved)
            {
                if (WrapOn)
                {
                    var dom = DomainBounds();
                    _cx = PetWrapMath.Canonical(
                        _cx, dom.Left, dom.Width);
                    SyncWindowPos();
                }
                if (_room != null)
                {
                    // drag inside the terrarium places
                    // him, it does not move his desktop
                    // home into room coordinates; gravity
                    // re-engages and he drops from here
                    var rect = _room.ClientRectScreen();
                    _cx = PetMath.Clamp(_cx,
                        rect.Left + 30, rect.Right - 30);
                    _cy = PetMath.Clamp(_cy,
                        rect.Top + 30, rect.Bottom - 30);
                    _gravityEngaged = false;
                    SyncWindowPos();
                }
                else
                {
                    _homeX = _cx;
                    _homeY = _cy;
                    PersistHome();
                }
                _lastInteract = DateTime.UtcNow;
            }
            else if (!_dragGrabbed) Poke();
            // grabbed but never moved = held him,
            // released: no poke, no home change
            _dragGrabbed = false;
        }

        private void PersistHome()
        {
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet", Key = "pos_x",
                    Value = _homeX.ToString("0",
                        CultureInfo.InvariantCulture),
                },
                new ModuleIniWrite
                {
                    Section = "pet", Key = "pos_y",
                    Value = _homeY.ToString("0",
                        CultureInfo.InvariantCulture),
                },
            });
        }

        // manual=true is the explicit palette/keybind
        // pet.poke trigger: the one path the action
        // editor's 0 does not disable (web manual api
        // parity). body clicks are not manual.
        public void Poke(bool manual = false)
        {
            if (Exploding) return; // he is glyphs now
            // user wins: poke cancels a chain at the
            // next step boundary (slice 2)
            _chain?.Cancel("poke", immediate: false);
            EndPerch("poke");
            EndExamine("poke");
            WakeFromLoaf();
            _lastInteract = DateTime.UtcNow;
            // poke while carrying may make him drop it
            // (sampled, config %); the poke itself and
            // any act it samples still proceed
            if (_carry.Carrying && _rng.NextDouble() <
                PetToyCarry.PokeDropChance(
                    _settings
                        .ToyCarryPokeDropProbability))
                DropToy("poke");
            // flinch impulse layers over any stack,
            // never cancels a running act (oz dec 19)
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
                if (_floating &&
                    !_settings.ReducedMotion)
                {
                    // five quick pokes floating =
                    // explode-teleport guaranteed (web),
                    // unless editor-zeroed (manual wins)
                    StartAct(PetBehaviors.ById(
                        "explode-teleport"), manual);
                    return;
                }
                if (!_floating)
                {
                    StartAct(PetBehaviors.ById(
                        "scatter"), manual);
                    return;
                }
            }
            var act = Sample(_floating
                ? "outclick" : "click");
            if (act != null) StartAct(act, manual);
            else StartAct(PetBehaviors.ById("flinch"),
                manual);
            MaybeChaseBurst();
            _canvas.InvalidateVisual();
        }

        // registry preview dispatch (oz dec 19 16:19
        // cst): manual trigger from palette sub-mode.
        // bypasses editor 0 / cooldown / minClicks /
        // probability (labelled in palette); enter
        // replaces the stack, shift+enter stacks.
        // props: toy acts recall the toy beside him,
        // cursor acts target the live cursor,
        // visualizer forms get synthetic bands when
        // no music is playing. reduced-motion and
        // toy-disabled guards still refuse by name.
        public string PreviewAct(string actId, bool stack,
            IReadOnlyDictionary<string, double>?
                explicitParams = null,
            IReadOnlyDictionary<string, string>?
                explicitStrings = null)
        {
            // module-declared cat-perch previews
            // through the same registry window path;
            // surface_perching=off still previews on
            // window edges (explicit ask, geometry
            // already probed for the trail), but uia
            // probing is never started without the
            // opt-in
            if (actId == PetPerch.BehaviorId)
            {
                if (Exploding)
                    return "pet is glyphs right now; " +
                        "preview after reassembly";
                if (_settings.ReducedMotion)
                    return actId + " unavailable " +
                        "under reduced motion";
                if (_host.CeremonyActive ||
                    _fullscreenNow)
                    return actId + " unavailable " +
                        "during passkey ceremony / " +
                        "fullscreen";
                if (!stack) _stack.Clear();
                _lastInteract = DateTime.UtcNow;
                BeginPerch(manual: true);
                DebugLog("preview " + actId);
                return "previewing " + actId +
                    (_perchConfig.Mode ==
                        PetPerchMode.Uia
                        ? " (probing surfaces)"
                        : _perchConfig.Mode ==
                            PetPerchMode.Off
                        ? " (window edges; " +
                          "surface_perching=off)"
                        : "");
            }
            // module-declared examine-content, same
            // preview shape as cat-perch (window
            // edges when surface_perching=off, uia
            // only under the opt-in)
            if (actId == PetExamine.BehaviorId)
            {
                if (Exploding)
                    return "pet is glyphs right now; " +
                        "preview after reassembly";
                if (_settings.ReducedMotion)
                    return actId + " unavailable " +
                        "under reduced motion";
                if (_host.CeremonyActive ||
                    _fullscreenNow)
                    return actId + " unavailable " +
                        "during passkey ceremony / " +
                        "fullscreen";
                if (!stack) _stack.Clear();
                _lastInteract = DateTime.UtcNow;
                BeginExamine(manual: true);
                DebugLog("preview " + actId);
                return "previewing " + actId +
                    " (approach/stare/tap/rub/" +
                    "knock at a content block " +
                    "edge)" +
                    (_perchConfig.Mode ==
                        PetPerchMode.Uia
                        ? " (probing surfaces)"
                        : _perchConfig.Mode ==
                            PetPerchMode.Off
                        ? " (window edges; " +
                          "surface_perching=off)"
                        : "");
            }
            // chain dispatch (slice 2): explicit
            // preview bypasses cooldown/editor-zero
            // like acts; params are chain params
            // (e.g. exchanges=4)
            var chainDef =
                PetRegistryAdapter.ChainById(actId);
            if (chainDef != null)
            {
                if (Exploding)
                    return "pet is glyphs right now; " +
                        "preview after reassembly";
                if (_settings.ReducedMotion)
                    return actId + " unavailable " +
                        "under reduced motion";
                if (chainDef.Steps.Any(st =>
                        st.ActId == "bat-toy") &&
                    !_settings.ToyEnabled)
                    return actId + " needs the toy " +
                        "(toy_enabled is off)";
                if (!stack) _stack.Clear();
                if (chainDef.Steps.Any(st =>
                        st.ActId == "bat-toy") &&
                    !_toy.Visible)
                    RecallToy();
                _lastInteract = DateTime.UtcNow;
                StartChain(chainDef, explicitParams,
                    manual: true);
                DebugLog("preview chain " + actId);
                return "previewing chain " + actId;
            }
            var act = PetBehaviors.ById(actId);
            if (act == null)
                return "unknown act " + actId;
            // emoji-form pinned emoji (slice 6): an
            // unrenderable pin refuses by name, never
            // faked with a substitute shape
            if (act.Id == PetEmojiRegistry.ActId &&
                explicitStrings != null &&
                explicitStrings.TryGetValue("emoji",
                    out var emojiPin))
            {
                var entry = PetEmojiRegistry
                    .ResolvePinned(
                        PetRegistryAdapter
                            .EmojiEntries, emojiPin);
                if (entry == null)
                    return "emoji " + emojiPin +
                        " is not in the emoji registry";
                var render = PetEmojiBitmap.Get(entry);
                if (!render.Renderable)
                    return "emoji " +
                        entry.CodepointHex +
                        " unrenderable on this host (" +
                        render.Reason + ")";
            }
            if (Exploding)
                return "pet is glyphs right now; " +
                    "preview after reassembly";
            if (act.Kind == "keyboard" &&
                (_host.CeremonyActive ||
                 _fullscreenNow))
                return actId + " unavailable during " +
                    "passkey ceremony / fullscreen";
            bool needsToy = act.Kind is "toy"
                or "toy-carry" or "cat-knock" ||
                (act.Kind is "cat-pounce" or
                     "cat-bonk" &&
                 explicitStrings != null &&
                 explicitStrings.TryGetValue(
                     "target", out var tgt) &&
                 tgt == "toy");
            if (needsToy && !_settings.ToyEnabled)
                return actId + " needs the toy " +
                    "(toy_enabled is off)";
            if (!stack) _stack.Clear();
            if (needsToy && !_toy.Visible)
                RecallToy();
            if (act.Kind.StartsWith("viz-"))
                // synthetic bands cover the whole
                // sampled stay (oz dec 21 long viz
                // durations), not the old 8s DurMs
                _previewVizUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(
                        PetVizDurations.Range(act.Id,
                            _behaviorOverrides)
                            .MaxSec * 1000 *
                        _behaviorOverrides
                            .DurationScale(act.Id) +
                        500);
            _lastInteract = DateTime.UtcNow;
            StartAct(act, manual: true,
                explicitParams,
                explicitStrings: explicitStrings);
            DebugLog("preview " + actId +
                (stack ? " stacked" : ""));
            return "previewing " + actId +
                (PetVizDurations.IsViz(act.Id)
                    ? " (" + PetVizDurations
                        .RangeLabel(act.Id,
                            _behaviorOverrides) +
                      " sampled)"
                    : "") +
                (stack ? " (stacked)" : "");
        }

        private void PersistClicks()
        {
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "pet", Key = "clicks",
                    Value = _settings.Clicks.ToString(
                        CultureInfo.InvariantCulture),
                },
                new ModuleIniWrite
                {
                    Section = "pet", Key = "scars",
                    Value = _settings.Scars.ToString(
                        CultureInfo.InvariantCulture),
                },
            });
        }

        private PetBehavior? Sample(string trigger,
            string[]? alsoInclude = null,
            string[]? extraDisabled = null)
        {
            var disabled = PetBehaviors
                .DisabledBehaviors(_settings);
            // registry window checkboxes + extended
            // cooldowns (oz dec 20 14:52)
            disabled.AddRange(
                _behaviorOverrides.Disabled);
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            foreach (var b in PetBehaviors.All)
                if (_lastRun.TryGetValue(b.Id,
                        out var last) &&
                    _behaviorOverrides.CooldownHeld(
                        b, last, nowMs))
                    disabled.Add(b.Id);
            disabled.Add("scroll-follow");
            if (_settings.ReducedMotion)
            {
                // reduced motion = no explode, no trail,
                // no throw motion (web still frame)
                disabled.Add("explode-teleport");
                disabled.Add("explode-idle");
            }
            // stacked acts: sample something not already
            // running so clicks add variety, not dupes
            foreach (var inst in _stack.Acts)
                disabled.Add(inst.Behavior.Id);
            // carry cannot start without the toy, under
            // reduced motion, mid-carry/seek, while the
            // user holds the toy, or under an exclusive
            // act; do not waste the sample on it
            if (!_settings.ToyEnabled ||
                _settings.ReducedMotion || _carry.Active ||
                _toy.Dragging || _stack.HasExclusive ||
                Exploding)
                disabled.Add("toy-carry");
            // bat-toy needs a toy he is not
            // holding/seeking/chasing and the user
            // is not holding: carry-seek and toy
            // chase own movement ahead of the
            // contact centre, so a bat sampled
            // into them whiffs in place (dec 30)
            if (!_settings.ToyEnabled ||
                _settings.ReducedMotion ||
                _carry.Active || _toyChasing ||
                _toy.Dragging || !_toy.Visible)
                disabled.Add("bat-toy");
            // wrap bit needs the modality: no wrap
            // setting / reduced motion = not sampled
            if (!WrapOn)
                disabled.Add("cat-wrap");
            // gravity acts sample only under gravity
            // (room or desktop); preview forces it
            if (!GravityOn)
            {
                disabled.Add("cat-fall");
                disabled.Add("cat-climb");
            }
            if (_settings.ReducedMotion)
            {
                disabled.Add("cat-fall");
                disabled.Add("cat-climb");
            }
            if (_settings.ReducedMotion)
                foreach (var id in new[]
                    { "cat-rub-cursor",
                      "cat-poke-cursor", "cat-curious",
                      "cat-zoomies", "bat-toy",
                      "cat-ear-twitch",
                      "cat-bat-cursor",
                      // slice 6 part 2 travel acts;
                      // hide-peek holds a static
                      // peek instead of skipping
                      "cat-pounce", "cat-bonk",
                      "cat-mirror",
                      "cat-chase-tail" })
                    disabled.Add(id);
            // ear twitch frequency config (oz dec
            // 19 20:17 cst): config cooldown gates
            // on top of the registry cooldown
            if (_lastRun.TryGetValue(
                    "cat-ear-twitch", out var earLast) &&
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds() - earLast <
                    _settings.EarTwitchCooldownSecs *
                        1000)
                disabled.Add("cat-ear-twitch");
            // keyboard form owns the morph while
            // typing: viz/shape/glyph morphs yield,
            // other acts still stack/compose over it
            if (_keyboard.FormVisible)
                foreach (var b in PetBehaviors.All)
                    if (b.Kind.StartsWith("viz-") ||
                        b.Kind is "shape" or "glyph" or
                            "emoji-form")
                        disabled.Add(b.Id);
            if (extraDisabled != null)
                disabled.AddRange(extraDisabled);
            // chains (slice 2): one at a time; rally
            // needs the toy free; reduced motion
            // already returns before idle sampling
            var chainPool = new List<PetBehavior>();
            if (trigger == "idle" &&
                (_chain == null || !_chain.Running))
                foreach (var def in
                    PetRegistryAdapter.Chains)
                {
                    if (def.Steps.Any(st =>
                            st.ActId == "bat-toy") &&
                        (!_settings.ToyEnabled ||
                         _carry.Active || _toyChasing ||
                         _toy.Dragging ||
                         !_toy.Visible))
                        continue;
                    // a step act editor-disabled
                    // disables the chain entry
                    if (def.Steps.Any(st =>
                            !_behaviorOverrides
                                .IsEnabled(st.ActId)))
                        continue;
                    chainPool.Add(def.AsBehavior());
                }
            // oz dec 19 ruling: idle/wander/autonomous
            // pools ignore minClicks entirely; the
            // click ladder gates click-triggered acts.
            var autonomous = trigger == "idle" ||
                trigger == "audio" ||
                alsoInclude != null;
            var weights = new Dictionary<string,
                double>(_settings.ActionWeights);
            // chain probability lives in
            // behavior_params (module-declared ids)
            foreach (var def in
                PetRegistryAdapter.Chains)
                weights[def.Id] =
                    _behaviorOverrides.Param(
                        def.Id, "probability");
            return PetBehaviors.Sample(
                new PetSampleContext
                {
                    Trigger = trigger,
                    Clicks = _settings.Clicks,
                    // desktop scope = "hub" (tacitus
                    // call, spec-labeled): makes
                    // hub-toy-showoff eligible now the
                    // toy exists; it is the only hub-
                    // scoped entry in the registry
                    Page = "hub",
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
                    IgnoreMinClicks = autonomous,
                    Form = CurrentForm,
                }, _rng.NextDouble, chainPool);
        }

        private void StartAct(PetBehavior? act,
            bool manual = false,
            IReadOnlyDictionary<string, double>?
                explicitParams = null,
            bool fromChain = false,
            IReadOnlyDictionary<string, string>?
                explicitStrings = null)
        {
            if (act == null) return;
            // chain sampled/dispatch entry (slice 2)
            if (act.Kind == "chain")
            {
                var def = PetRegistryAdapter
                    .ChainById(act.Id);
                if (def != null)
                    StartChain(def, explicitParams,
                        manual);
                return;
            }
            // editor zero disables everywhere except
            // explicit manual trigger (web startAct)
            // chain steps: cooldowns/editor-zero
            // gate sampling entry only (oz dec 28);
            // a running chain's steps never re-check
            if (!manual && !fromChain &&
                (!_behaviorOverrides
                    .IsEnabled(act.Id) ||
                (_settings.ActionWeights.TryGetValue(
                    act.Id, out var w) && w == 0)))
                return;
            if (act.Id == PetPerch.BehaviorId)
            {
                BeginPerch(manual);
                return;
            }
            if (act.Id == PetExamine.BehaviorId)
            {
                BeginExamine(manual);
                return;
            }
            // params resolve before kind handling
            // (slice 6 part 2): zoomies/explode/
            // cat-fall/new acts read sampled/pinned
            // values, not only explicit dispatch
            // instance params (slice 1): sampled,
            // editor-pinned beats sampled,
            // explicit preview/dispatch beats both
            var pinned = new Dictionary<string,
                double>();
            foreach (var ps in act.Params)
                if (_behaviorOverrides.Params
                        .TryGetValue(
                            act.Id + "." + ps.Key,
                            out var pv))
                    pinned[ps.Key] = pv;
            var actParams = PetActParams.Resolve(
                act, pinned, explicitParams,
                _rng.NextDouble);
            // string params (slice 6): editor pins
            // ride behavior_params as slider indices
            // (weighted choice/emoji: 0 = sampled
            // sentinel, stored only when pinned;
            // default-rule choice: option index)
            var pinnedStrings = new Dictionary<
                string, string>();
            foreach (var ps in act.Params)
            {
                if (!ps.IsString) continue;
                if (!_behaviorOverrides.Params
                        .TryGetValue(
                            act.Id + "." + ps.Key,
                            out var pv))
                    continue;
                var idx = (int)Math.Round(pv);
                if (ps.Kind == "emoji")
                {
                    var entries = PetRegistryAdapter
                        .EmojiEntries;
                    if (idx >= 1 &&
                        idx <= entries.Count)
                        pinnedStrings[ps.Key] =
                            entries[idx - 1]
                                .CodepointHex;
                }
                else if (ps.SampleRule == "weighted")
                {
                    if (idx >= 1 &&
                        idx <= ps.Options.Length)
                        pinnedStrings[ps.Key] =
                            ps.Options[idx - 1].Value;
                }
                else if (idx >= 0 &&
                         idx < ps.Options.Length)
                    pinnedStrings[ps.Key] =
                        ps.Options[idx].Value;
            }
            Dictionary<string, string> stringParams;
            try
            {
                stringParams = PetActParams
                    .ResolveStrings(act,
                        pinnedStrings,
                        explicitStrings,
                        _rng.NextDouble);
            }
            catch (InvalidOperationException ex)
            {
                DebugLog("act " + act.Id +
                    " refused: " + ex.Message);
                return;
            }
            if (act.Kind is "cat-zoomies" or "chase" or
                    "comet" or "cat-pounce" or
                    "cat-bonk" or "cat-mirror" or
                    "cat-chase-tail" ||
                PetContact.IsContact(act.Kind))
            {
                // contact acts own travel to paw
                // range: sampled into a perch/examine
                // they whiffed in place while the
                // seat owned movement (oz dec 30:
                // never sees bat-toy; perch+examine
                // held movement ~half the session)
                EndPerch(act.Kind);
                EndExamine(act.Kind);
            }
            if (act.Id == "bat-toy") _batSampled++;
            if (act.Kind == "cat-wrap")
            {
                // reduced motion never wraps; wrap
                // setting off gates sampling, but an
                // explicit preview/dispatch still
                // performs it forced (spec: forced
                // outcomes only there)
                if (_settings.ReducedMotion ||
                    Exploding ||
                    (!_settings.WrapEnabled &&
                     !manual))
                    return;
                EndPerch(act.Kind);
                EndExamine(act.Kind);
                var dom = DomainBounds();
                _wrapActDir =
                    _cx - dom.Left < dom.Right - _cx
                        ? -1 : 1;
                _wrapActForced = manual;
                _wrapActCrossed = false;
                _edgeEpisodeSide = 0;
            }
            if (act.Kind is "cat-fall" or "cat-climb")
            {
                // gravity acts (slice 4): sampled only
                // under gravity; explicit preview
                // forces gravity for the act (cat-wrap
                // precedent), reduced motion never
                if (_settings.ReducedMotion ||
                    Exploding ||
                    (!GravityOn && !manual))
                    return;
                if (!GravityOn)
                    _gravityPreviewUntil =
                        DateTime.UtcNow +
                        TimeSpan.FromMilliseconds(
                            act.DurMs + 2500);
                EndPerch(act.Kind);
                EndExamine(act.Kind);
                _floating = true;
                var body = Width /
                    PetForms.FieldSpan;
                var feetOffset = body * 0.44;
                if (!_gravityEngaged)
                {
                    _gravity.Engage(_cx, _cy,
                        _vx * 60, _vy * 60);
                    _gravityEngaged = true;
                }
                if (act.Kind == "cat-fall")
                {
                    // performed drop: hop out over
                    // the nearest lower surface (or
                    // straight up off the floor) and
                    // let gravity have him, bounces
                    // per the act parameter
                    var platforms = CurrentPlatforms();
                    var below = PetGravityMath
                        .SurfaceBelow(platforms,
                            _cx, _cy + feetOffset + 30,
                            body * 0.3);
                    var landFeet = below?.Top ??
                        WorkArea().Bottom;
                    var dir = _rng.NextDouble() < 0.5
                        ? -1 : 1;
                    var dom = DomainBounds();
                    var landX = PetMath.Clamp(
                        _cx + dir * body * 1.1,
                        dom.Left + body * 0.4,
                        dom.Right - body * 0.4);
                    // sampled/pinned bounces apply,
                    // not only explicit (slice 6
                    // part 2; was explicit-only)
                    _gravity.BouncesLeft =
                        (int)Math.Round(actParams
                            .TryGetValue("bounces",
                                out var bv)
                            ? bv : 1);
                    _gravity.JumpToward(landX,
                        landFeet, feetOffset,
                        arcRise: 150);
                    DebugLog("cat-fall bounces=" +
                        _gravity.BouncesLeft);
                }
                else
                {
                    // deliberate ascent: highest
                    // platform above him he is not
                    // already on; travel reinterprets
                    // through jump/climb planning
                    var platforms = CurrentPlatforms();
                    var feetY = _cy + feetOffset;
                    var dest = platforms
                        .Where(pl => pl.Kind !=
                                PetPlatformKind.Edge &&
                            pl.Top < feetY - 40)
                        .OrderBy(pl => pl.Top)
                        .FirstOrDefault();
                    _climbActTargetId = dest?.Id ?? -1;
                    DebugLog("cat-climb target=" +
                        _climbActTargetId);
                }
            }
            if (act.Kind == "explode")
            {
                if (_settings.ReducedMotion ||
                    Exploding) return;
                EndPerch("explode");
                DropToy("explode");
                if (_keyboard.Active)
                {
                    _keyboard.Reset();
                    DebugLog("keyboard transform " +
                        "off (explode)");
                }
                StartExplode(act, actParams,
                    stringParams);
                return;
            }
            // exclusive acts own the body: keyboard
            // form ends first (named interaction);
            // viz/shape morphs yield while typing
            if (PetActStack.IsExclusive(act) &&
                _keyboard.Active)
            {
                _keyboard.Reset();
                DebugLog("keyboard transform off " +
                    "(exclusive act)");
            }
            if (_keyboard.FormVisible &&
                (act.Kind.StartsWith("viz-") ||
                 act.Kind is "shape" or "glyph" or
                     "emoji-form"))
                return;
            if (act.Kind == "keyboard")
            {
                // manual preview only (never sampled):
                // board by explicit trigger, no key
                // observation; ceremony/fullscreen
                // refuse inside ForcePreview
                if (!manual) return;
                SyncKeyboardGates();
                var preview = _keyboard.ForcePreview(
                    DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds(),
                    KeyboardConfig, act.DurMs);
                if (preview != null)
                {
                    _lastActId = act.Id;
                    _lastRun[act.Id] =
                        DateTimeOffset.UtcNow
                            .ToUnixTimeMilliseconds();
                    DebugLog(preview);
                    _canvas.InvalidateVisual();
                }
                return;
            }
            if (act.Kind == "toy-carry")
            {
                // state, not a stack slot: seek + carry
                // ride under whatever acts stack later
                BeginToySeek(act);
                return;
            }
            // exclusive kinds own the body: drop first
            if (PetToyCarry.ShouldDropFor(act))
                DropToy(act.Id);
            _orbitEpoch++;
            // viz forms stay longer (oz dec 21
            // 00:44 cst): module sampled range
            // 25-60s / spectrogram 35-90s defaults
            // (tacitus inference, registry
            // duration_min/max), generic duration
            // % scales on top
            var dur = PetVizDurations.IsViz(act.Id)
                ? (int)(PetVizDurations.SampleMs(
                        act.Id, _behaviorOverrides,
                        _rng.NextDouble) *
                    _behaviorOverrides.DurationScale(
                        act.Id))
                : (int)(PetBehaviors
                    .SampleDuration(act,
                        _rng.NextDouble) *
                    _behaviorOverrides.DurationScale(
                        act.Id));
            if (act.Kind == "cat-zoomies")
            {
                // plan the desktop-wide path now;
                // duration derives from path length
                // + wall flips at the speed param
                var zp = PetZoomiesParams
                    .FromOverrides(
                        _behaviorOverrides);
                // declared params (slice 6 part 2):
                // sampled speed/legs/path; editor
                // pins ride the pinned layer (same
                // behavior_params keys), distance
                // stays editor-only
                if (actParams.TryGetValue("speed",
                        out var zSpeed))
                    zp.SpeedPct = zSpeed;
                if (actParams.TryGetValue("legs",
                        out var zLegs))
                    zp.Legs = (int)Math.Round(
                        zLegs);
                zp.Path = stringParams
                    .TryGetValue("path", out var zpPath)
                    ? zpPath : "zigzag";
                var bounds = DomainBounds();
                var plan = PetZoomiesPlanner.Plan(
                    _cx, _cy, bounds.Left,
                    bounds.Top, bounds.Right,
                    bounds.Bottom, Width / 2 + 2,
                    zp, _rng.NextDouble);
                _zoomiesRun = new PetZoomiesRun(
                    plan, zp, Width);
                dur = (int)(plan.EstimatedDurMs(
                    zp.SpeedDipSec) *
                    _behaviorOverrides.DurationScale(
                        act.Id));
                DebugLog("zoomies legs=" +
                    plan.Legs.Count + " walls=" +
                    plan.WallCount + " dist=" +
                    (int)plan.TotalLength +
                    " diag=" + (int)plan.Diagonal +
                    " dur=" + dur);
            }
            if (act.Kind is "chase" or "comet")
                dur = (int)(act.DurMs * 100 /
                    Math.Max(25, _settings.ChaseSpeed));
            if (act.Kind is "cat-pounce" or
                    "cat-hide-peek" or "cat-mirror" or
                    "cat-chase-tail" or "cat-bonk")
            {
                // slice 6 part 2 acts: capture anchor
                // + target now; movement/contact read
                // live cursor/toy from there. reduced
                // motion: travel acts refuse, peek
                // holds static (sample gate mirrors)
                if (_settings.ReducedMotion &&
                    act.Kind != "cat-hide-peek")
                    return;
                if (Exploding) return;
                EndPerch(act.Kind);
                EndExamine(act.Kind);
                _s6AnchorX = _cx;
                _s6AnchorY = _cy;
                _s6ContactDone = false;
                _s6ContactStart = -1;
                var (cmx, cmy) = CursorDips();
                var targetKind = stringParams
                    .TryGetValue("target", out var tk)
                    ? tk : "cursor";
                if (targetKind == "toy" &&
                    (!_settings.ToyEnabled ||
                     !_toy.Visible || _toy.Dragging ||
                     _carry.Carrying))
                {
                    // toy unavailable: fall back to
                    // cursor, named in the log --
                    // never pounce a phantom toy
                    DebugLog(act.Id + " target toy " +
                        "unavailable, cursor instead");
                    targetKind = "cursor";
                }
                _s6TargetKind = targetKind;
                var dom6 = DomainBounds();
                var body6 = Width /
                    PetForms.FieldSpan;
                if (targetKind == "toy")
                {
                    _s6TargetX = _toy.X;
                    _s6TargetY = _toy.Y;
                }
                else if (targetKind == "point")
                {
                    _s6TargetX = PetMath.Clamp(
                        _cx + (_rng.NextDouble() -
                            0.5) * body6 * 5,
                        dom6.Left + body6 * 0.4,
                        dom6.Right - body6 * 0.4);
                    _s6TargetY = PetMath.Clamp(
                        _cy + (_rng.NextDouble() -
                            0.5) * body6 * 3,
                        dom6.Top + body6 * 0.4,
                        dom6.Bottom - body6 * 0.4);
                }
                else
                {
                    _s6TargetX = cmx;
                    _s6TargetY = cmy;
                }
                _s6Missed = act.Kind == "cat-pounce" &&
                    PetPounce.Misses(
                        actParams.TryGetValue("miss",
                            out var missPct)
                            ? missPct : 20,
                        _rng.NextDouble());
                if (_s6Missed)
                {
                    var (mox, moy) =
                        PetPounce.MissOffset(body6,
                            _rng.NextDouble(),
                            _rng.NextDouble());
                    _s6TargetX += mox;
                    _s6TargetY += moy;
                }
                _mirrorCursorX = cmx;
                _mirrorCursorY = cmy;
                _mirrorSmoothX = _cx;
                _mirrorSmoothY = _cy;
                _mirrorLastMs = DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds();
                var edgeParam = stringParams
                    .TryGetValue("edge", out var ep)
                    ? ep : "nearest";
                _hideEdge = edgeParam == "nearest"
                    ? PetHidePeek.NearestEdge(_cx,
                        _cy, dom6.Left, dom6.Top,
                        dom6.Right, dom6.Bottom)
                    : edgeParam;
                // compose reads edge from params;
                // resolved nearest rides along
                if (act.Kind == "cat-hide-peek")
                    stringParams["edge"] = _hideEdge;
                _chaseTailCaught =
                    act.Kind == "cat-chase-tail" &&
                    PetChaseTail.Catches(
                        actParams.TryGetValue("catch",
                            out var catchPct)
                            ? catchPct : 25,
                        _rng.NextDouble());
                DebugLog(act.Id + " target=" +
                    _s6TargetKind +
                    (_s6Missed ? " (miss rolled)"
                        : "") +
                    (act.Kind == "cat-hide-peek"
                        ? " edge=" + _hideEdge : "") +
                    (act.Kind == "cat-chase-tail"
                        ? " catch=" +
                          _chaseTailCaught : ""));
            }
            if (act.Id == PetEmojiRegistry.ActId)
            {
                // emoji-form (slice 6): probe the
                // host font once, sample only from
                // renderable entries; duration is
                // morph-in + hold + morph-out
                // (reduced motion: static hold)
                var entries = PetRegistryAdapter
                    .EmojiEntries;
                var pool = PetEmojiBitmap
                    .RenderablePool(entries);
                PetEmojiForm? form;
                try
                {
                    form = PetEmojiResolve.Resolve(
                        act, pinnedStrings,
                        explicitStrings,
                        _rng.NextDouble, pool,
                        entries);
                }
                catch (InvalidOperationException ex)
                {
                    DebugLog("emoji-form refused: " +
                        ex.Message);
                    return;
                }
                if (form == null)
                {
                    DebugLog("emoji-form refused: " +
                        "no renderable emoji on " +
                        "this host");
                    return;
                }
                if (!PetEmojiBitmap.IsRenderable(
                        form.Entry))
                {
                    DebugLog("emoji-form refused: " +
                        form.Entry.CodepointHex +
                        " unrenderable (" +
                        PetEmojiBitmap.Get(form.Entry)
                            .Reason + ")");
                    return;
                }
                stringParams["emoji"] =
                    form.Entry.CodepointHex;
                stringParams["mode"] = form.Mode;
                stringParams["fill"] = form.Fill;
                var hold = actParams.TryGetValue(
                    "hold", out var hv)
                    ? (int)hv : 2600;
                dur = (int)((hold +
                    (_settings.ReducedMotion
                        ? 400
                        : PetEmojiPhase.MorphMs * 2)) *
                    _behaviorOverrides.DurationScale(
                        act.Id));
                if (form.Mode == "build")
                {
                    // monument anchor: beside him,
                    // away from the nearest edge;
                    // under gravity its feet rest on
                    // the surface below that point
                    var body = Width /
                        PetForms.FieldSpan;
                    var dom = DomainBounds();
                    var side = _cx - dom.Left <
                            dom.Right - _cx ? 1 : -1;
                    var ax = PetMath.Clamp(
                        _cx + side * body * 0.95,
                        dom.Left + body * 0.45,
                        dom.Right - body * 0.45);
                    var ay = _cy;
                    if (GravityOn)
                    {
                        var below = PetGravityMath
                            .SurfaceBelow(
                                CurrentPlatforms(), ax,
                                _cy + body * 0.44,
                                body * 0.3);
                        var feet = below?.Top ??
                            WorkArea().Bottom;
                        ay = feet - body * 0.44;
                    }
                    _emojiBuildAnchor = (ax, ay);
                }
                DebugLog("emoji-form " +
                    form.Entry.CodepointHex + " " +
                    form.Mode + "/" + form.Fill +
                    " hold=" + hold +
                    " pool=" + pool.Count + "/" +
                    entries.Count + " color=" +
                    PetEmojiBitmap.ColorPath);
            }
            var inst = _stack.Add(act,
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds(), dur,
                actParams, stringParams);
            if (inst == null) return; // exclusive owns
            _lastActId = act.Id;
            // chain steps do not consume individual
            // act cooldowns (oz dec 28)
            if (!fromChain)
                _lastRun[act.Id] = DateTimeOffset
                    .UtcNow
                    .ToUnixTimeMilliseconds();
            if (fromChain)
                _chainStepInst = inst;
            if (act.Kind == "scatter")
            {
                _settings.Scars = Math.Min(12,
                    _settings.Scars + 1);
                PersistClicks();
            }
            if (act.Kind is "chase" or "comet")
                BeginChase(TimeSpan.FromMilliseconds(
                    dur));
            if (act.Kind == "toy") FlingToyFromAct();
            if (act.Form == PetForms.Cat)
                _catFormUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(dur) +
                    TimeSpan.FromSeconds(
                        _settings.FormPreference ==
                            "cloud"
                            ? 0
                            : _settings.FormLingerSecs);
            if (act.Kind.StartsWith("cat-"))
            {
                // cat acts play out where they happen
                // (cursor/toy/in place), then he drifts
                // home in sometimes/off modes
                _floating = true;
                ApplySize();
                _chaseUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(dur + 1200);
                _catPokeTap = -1;
                _zoomUntil = DateTime.MinValue;
            }
            DebugLog("act " + act.Id + " stack=" +
                _stack.Count);
            _canvas.InvalidateVisual();
        }


        // ---- behaviour chains (parametric slice 2)
        // chain = steps (act, params, wait) sampled
        // like an act; steps bypass individual act
        // cooldowns, chain cooldown stamps on
        // completion/cancel. travel=intercept steps
        // move him to the predicted toy intercept --
        // the seam wrap (slice 3) substitutes.
        private void StartChain(PetChainDef def,
            IReadOnlyDictionary<string, double>?
                explicitParams, bool manual)
        {
            if (_settings.ReducedMotion || Exploding)
                return;
            _chain?.Cancel("replaced",
                immediate: true);
            var pinned = new Dictionary<string,
                double>();
            foreach (var ps in def.Params)
                if (_behaviorOverrides.Params
                        .TryGetValue(
                            def.Id + "." + ps.Key,
                            out var pv))
                    pinned[ps.Key] = pv;
            Dictionary<string, double> chainParams;
            try
            {
                chainParams = PetActParams.Resolve(
                    def.AsBehavior(), pinned,
                    explicitParams, _rng.NextDouble);
            }
            catch (InvalidOperationException ex)
            {
                DebugLog("chain " + def.Id +
                    " refused: " + ex.Message);
                return;
            }
            _chain = new PetChainRunner(def,
                chainParams);
            var entry = def.Id == "wind-down"
                ? PetChains.WindDownEntry(_batt)
                : 0;
            _chain.Start(DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds(), entry);
            _floating = true;
            ApplySize();
            DebugLog("chain " + def.Id + " start" +
                (manual ? " (manual)" : ""));
            StartChainStep();
        }

        private void StartChainStep()
        {
            if (_chain?.Current is not { } step)
                return;
            var act = PetBehaviors.ById(step.ActId);
            if (act == null)
            {
                EndChain("unknown act " + step.ActId);
                return;
            }
            _chainStepInst = null;
            _chainIntercept = null;
            StartAct(act,
                explicitParams: _chain.StepParams(
                    step, _rng.NextDouble),
                fromChain: true,
                explicitStrings:
                    step.StringParams.Count > 0
                        ? step.StringParams
                        : null);
            DebugLog("chain " + _chain.Def.Id +
                " step " + _chain.StepIndex + " " +
                step.ActId + " wait " + step.Wait);
        }

        private void EndChain(string why)
        {
            if (_chain == null) return;
            // chain cooldown applies after completion
            _lastRun[_chain.Def.Id] = DateTimeOffset
                .UtcNow.ToUnixTimeMilliseconds();
            DebugLog("chain " + _chain.Def.Id +
                " end: " + why);
            _chain = null;
            _chainStepInst = null;
            _chainIntercept = null;
        }

        private void ChainTick(DateTime now)
        {
            if (_chain == null) return;
            if (!_chain.Running)
            {
                EndChain(_chain.CancelReason == ""
                    ? "cancelled"
                    : _chain.CancelReason);
                return;
            }
            if (_host.CeremonyActive ||
                _fullscreenNow ||
                _settings.ReducedMotion)
            {
                _chain.Cancel("gate",
                    immediate: true);
                EndChain("gate");
                return;
            }
            var step = _chain.Current;
            if (step == null)
            {
                EndChain("done");
                return;
            }
            // intercept prediction refreshes while
            // travelling: toy physics is deterministic
            if (step.Travel == "intercept" &&
                _toy.Visible)
            {
                // intercept travel routes through
                // the wall when shorter (slice 3):
                // prediction wraps the toy, scoring
                // distance is toroidal, chain
                // definition unchanged
                var wa = WorkArea();
                var dom = ToyWrapOn
                    ? DomainBounds() : wa;
                var bounds = new PetRect(dom.Left,
                    wa.Top, dom.Width, wa.Height);
                var points = PetToyTrajectory
                    .Predict(_toy.X, _toy.Y,
                        _toy.Vx, _toy.Vy,
                        _toy.Radius, bounds,
                        wrap: ToyWrapOn);
                var (ix, iy, _) = PetToyTrajectory
                    .Intercept(_cx, _cy,
                        PetLocomotion
                            .ChaseCapDipSec,
                        points,
                        ToyWrapOn ? dom.Width : 0);
                _chainIntercept = (ix, iy);
            }
            var (mx, my) = CursorDips();
            var ctx = new PetChainContext
            {
                NowMs = DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds(),
                StepActRunning = _chainStepInst !=
                    null && _stack.Acts.Contains(
                        _chainStepInst),
                ToyX = _toy.X, ToyY = _toy.Y,
                ToyVx = _toy.Vx, ToyVy = _toy.Vy,
                ToyVisible = _toy.Visible,
                ToySettled = _toy.Visible &&
                    !_toy.Moving &&
                    !_toy.Dragging,
                PetX = _cx, PetY = _cy,
                HasIntercept =
                    _chainIntercept != null,
                InterceptX =
                    _chainIntercept?.X ?? _cx,
                InterceptY =
                    _chainIntercept?.Y ?? _cy,
                CursorDistDip = ToroidalDist(
                    _cx, _cy, mx, my),
                PetSizeDip = Width,
                WrapWidth = WrapWidth,
            };
            var tick = _chain.Tick(ctx);
            if (tick == PetChainTick.StartStep)
                StartChainStep();
            else if (tick == PetChainTick.Done)
                EndChain("done");
            else if (tick ==
                    PetChainTick.Cancelled)
                EndChain(_chain.CancelReason);
        }

        // ---- surface perching (oz dec 20 21:47) ----
        // choose a real edge (window/taskbar, plus
        // opt-in uia text/bubble/image bounds), travel
        // to the seat, sit/loaf aligned on the edge
        // with the tail draped over it, leave when
        // the cursor/caret arrives or the surface
        // goes away. geometry only throughout
        // (PetPerchProbe privacy lines).
        private bool PerchActive =>
            _perch != null && _perchState is
                "seeking" or "perched";

        private List<IntPtr> PerchExcludeHandles()
        {
            var list = new List<IntPtr>();
            void Add(Window? w)
            {
                if (w == null) return;
                var h = new WindowInteropHelper(w)
                    .Handle;
                if (h != IntPtr.Zero) list.Add(h);
            }
            Add(this);
            Add(_toyWindow);
            Add(_particles);
            return list;
        }

        private void BeginPerch(bool manual)
        {
            if (_perchProbeInFlight || Exploding ||
                _settings.ReducedMotion ||
                !_settings.Enabled ||
                _host.CeremonyActive || _fullscreenNow)
                return;
            if (!manual &&
                (_perchConfig.Mode == PetPerchMode.Off ||
                 !_behaviorOverrides.IsEnabled(
                     PetPerch.BehaviorId) ||
                 _behaviorOverrides.Param(
                     PetPerch.BehaviorId,
                     "probability") <= 0 ||
                 _stack.HasExclusive || _carry.Active ||
                 _toyChasing || _dragging))
                return;
            EndPerch("replace");
            EndExamine("replace");
            if (_carry.Carrying) DropToy("cat-perch");
            _floating = true;
            ApplySize();
            ProbeSurfaces(probe =>
                ContinuePerch(probe, manual));
        }

        // shared surface probe (perch + examine,
        // oz dec 21): window geometry now, uia
        // bounds on a background thread under the
        // opt-in with the same wait budget/backoff.
        // geometry only, local only throughout
        // (PetPerchProbe privacy lines).
        private void ProbeSurfaces(
            Action<PetPerchProbeResult> finish)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var probe = PetPerchProbe.ProbeWindows(
                PerchExcludeHandles(), dpi.DpiScaleX,
                dpi.DpiScaleY);
            _perchProbeMs = probe.Ms;
            _perchProbeNodes = 0;
            var wantUia = _perchConfig.Mode ==
                    PetPerchMode.Uia &&
                DateTime.UtcNow >=
                    _perchUiaBackoffUntil &&
                _perchUiaAbandoned < 2;
            if (!wantUia)
            {
                finish(probe);
                return;
            }
            // uia on a background thread with a wait
            // budget: slow/hung accessibility tree =
            // window edges this time, back off,
            // never freeze the pet
            _perchProbeInFlight = true;
            var fg = probe.Foreground;
            var fgZ = probe.ForegroundZ;
            var sx = dpi.DpiScaleX;
            var sy = dpi.DpiScaleY;
            _ = Task.Run(async () =>
            {
                var uiaTask = Task.Run(() =>
                    PetPerchProbe.ProbeUia(fg, fgZ,
                        sx, sy));
                var done = await Task.WhenAny(uiaTask,
                    Task.Delay(350))
                    .ConfigureAwait(false);
                PetPerchProbeResult? uia = null;
                var abandoned = done != uiaTask;
                if (!abandoned)
                {
                    try { uia = await uiaTask
                        .ConfigureAwait(false); }
                    catch { uia = null; }
                }
                await Dispatcher.InvokeAsync(() =>
                {
                    _perchProbeInFlight = false;
                    if (_closed) return;
                    if (abandoned)
                    {
                        _perchUiaAbandoned++;
                        _perchUiaBackoffUntil =
                            DateTime.UtcNow +
                            TimeSpan.FromSeconds(60);
                        DebugLog(PetPerch
                            .DescribeForAudit(
                                _perchConfig.Mode,
                                "uia-timeout", null,
                                0, 350, 0));
                    }
                    else if (uia != null)
                    {
                        _perchProbeMs = uia.Ms;
                        _perchProbeNodes = uia.Nodes;
                        probe.UiaSegments =
                            uia.UiaSegments;
                        if (probe.Caret == null)
                            probe.Caret = uia.Caret;
                        if (uia.Slow)
                            _perchUiaBackoffUntil =
                                DateTime.UtcNow +
                                TimeSpan.FromSeconds(
                                    30);
                    }
                    finish(probe);
                });
            });
        }

        private void ContinuePerch(
            PetPerchProbeResult probe, bool manual)
        {
            if (_closed || Exploding ||
                _host.CeremonyActive || _fullscreenNow)
                return;
            var wa = WorkArea();
            var segments = PetPerch
                .SegmentsFromWindows(probe.Windows,
                    new PetRectD(wa.Left, wa.Top,
                        wa.Width, wa.Height));
            segments.AddRange(probe.UiaSegments);
            var (mx, my) = CursorDips();
            var loaf = _rng.NextDouble() * 100 <
                _behaviorOverrides.Param(
                    PetPerch.BehaviorId, "loaf", 35);
            var body = Width / PetForms.FieldSpan;
            var candidates = PetPerch.Score(segments,
                new PetPerchContext
                {
                    PetX = _cx, PetY = _cy,
                    Body = body,
                    Loaf = loaf,
                    CursorX = mx, CursorY = my,
                    Caret = probe.Caret,
                    Focus = probe.Focus,
                    WorkArea = new PetRectD(wa.Left,
                        wa.Top, wa.Width, wa.Height),
                    Occluders = probe.Windows,
                }, _rng.NextDouble);
            _perchCandidateCount = candidates.Count;
            if (candidates.Count == 0)
            {
                DebugLog(PetPerch.DescribeForAudit(
                    _perchConfig.Mode, "no-surface",
                    null, 0, _perchProbeMs,
                    _perchProbeNodes));
                return;
            }
            var pick = candidates[0];
            var dur = (int)(PetBehaviors
                .SampleDuration(PetPerch.Behavior,
                    _rng.NextDouble) *
                _behaviorOverrides.DurationScale(
                    PetPerch.BehaviorId));
            var inst = _stack.Add(PetPerch.Behavior,
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds(), dur);
            if (inst == null) return;
            _perch = pick;
            _perchLoaf = loaf;
            _perchTailSide = pick.TailSide;
            _perchState = "seeking";
            _perchRevalidateAt = DateTime.UtcNow +
                TimeSpan.FromSeconds(1.5);
            _lastActId = PetPerch.BehaviorId;
            _lastRun[PetPerch.BehaviorId] =
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds();
            _orbitEpoch++;
            _floating = true;
            ApplySize();
            _chaseUntil = DateTime.UtcNow +
                TimeSpan.FromMilliseconds(dur + 1200);
            _catFormUntil = DateTime.UtcNow +
                TimeSpan.FromMilliseconds(dur) +
                TimeSpan.FromSeconds(
                    _settings.FormPreference == "cloud"
                        ? 0 : _settings.FormLingerSecs);
            DebugLog(PetPerch.DescribeForAudit(
                _perchConfig.Mode,
                manual ? "seeking-manual" : "seeking",
                pick.Segment.Kind, candidates.Count,
                _perchProbeMs, _perchProbeNodes));
            _canvas.InvalidateVisual();
        }

        private void EndPerch(string reason)
        {
            if (_perchState == "none" &&
                _perch == null)
                return;
            DebugLog(PetPerch.DescribeForAudit(
                _perchConfig.Mode, "end-" + reason,
                _perch?.Segment.Kind,
                _perchCandidateCount, _perchProbeMs,
                _perchProbeNodes));
            _perch = null;
            _perchState = "none";
            _stack.Remove(PetPerch.BehaviorId);
            // drift off the edge, then home by the
            // ordinary sometimes/off rule
            if (_floating)
                _chaseUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(1100);
        }

        // per-frame perch upkeep: arrival, tail/loaf
        // blends, cursor intrusion, act expiry,
        // ceremony gate. revalidation (surface still
        // there / caret arrived) rides the slow tick.
        private void PerchFrame(DateTime now,
            double dtSec, double mx, double my)
        {
            var blendTarget = _perchState == "perched"
                ? 1.0 : 0.0;
            var step = dtSec / 0.45;
            _perchBlend = PetMath.Clamp(
                _perchBlend + PetMath.Clamp(
                    blendTarget - _perchBlend,
                    -step, step), 0, 1);
            var loafTarget = _perchState ==
                    "perched" && _perchLoaf ? 1.0 : 0.0;
            _perchLoafBlend = PetMath.Clamp(
                _perchLoafBlend + PetMath.Clamp(
                    loafTarget - _perchLoafBlend,
                    -step, step), 0, 1);
            if (!PerchActive) return;
            if (_toyChasing || _carry.Active)
            {
                EndPerch("toy");
                return;
            }
            if (_host.CeremonyActive)
            {
                EndPerch("ceremony");
                return;
            }
            if (!_stack.Acts.Any(a => a.Behavior.Id ==
                    PetPerch.BehaviorId))
            {
                EndPerch("done");
                return;
            }
            var body = Width / PetForms.FieldSpan;
            var dx = _perch!.SeatX - _cx;
            var dy = _perch.SeatY - _cy;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            if (_perchState == "seeking" &&
                dist < Math.Max(16, body * 0.10))
            {
                _perchState = "perched";
                _vx *= 0.3; _vy *= 0.3;
                DebugLog(PetPerch.DescribeForAudit(
                    _perchConfig.Mode, "perched",
                    _perch.Segment.Kind,
                    _perchCandidateCount,
                    _perchProbeMs, _perchProbeNodes));
            }
            if (_perchState == "perched")
            {
                // sit facing the viewer, aligned on
                // the edge; tail side owns the drape
                _heading = PetDirectional.TurnToward(
                    _heading, Math.PI / 2, dtSec);
                // cursor arriving at the body ends
                // the perch: hop off away from it
                if (_perch.BodyRect.Inflate(6)
                        .Contains(mx, my))
                {
                    var away = mx <= _cx ? 1 : -1;
                    EndPerch("cursor");
                    _vx = away * 7;
                    _vy = -6;
                }
            }
        }

        // slow-tick revalidation: surface still
        // exists (follow small window movement),
        // caret has not arrived under the body.
        // window geometry every pass; uia refresh
        // only for uia seats, same budgets/backoff.
        private void PerchRevalidate(DateTime now)
        {
            if (!PerchActive ||
                now < _perchRevalidateAt ||
                _perchProbeInFlight)
                return;
            _perchRevalidateAt = now +
                TimeSpan.FromSeconds(1.5);
            var dpi = VisualTreeHelper.GetDpi(this);
            var probe = PetPerchProbe.ProbeWindows(
                PerchExcludeHandles(), dpi.DpiScaleX,
                dpi.DpiScaleY);
            var uiaSeat = _perch!.Segment.Kind is
                PetEdgeKind.UiaTextLine or
                PetEdgeKind.UiaElementTop or
                PetEdgeKind.UiaElementBottom or
                PetEdgeKind.UiaImageTop or
                PetEdgeKind.UiaImageBottom;
            if (uiaSeat &&
                _perchConfig.Mode == PetPerchMode.Uia &&
                now >= _perchUiaBackoffUntil &&
                _perchUiaAbandoned < 2)
            {
                _perchProbeInFlight = true;
                var fg = probe.Foreground;
                var fgZ = probe.ForegroundZ;
                var sx = dpi.DpiScaleX;
                var sy = dpi.DpiScaleY;
                _ = Task.Run(async () =>
                {
                    var uiaTask = Task.Run(() =>
                        PetPerchProbe.ProbeUia(fg, fgZ,
                            sx, sy));
                    var done = await Task.WhenAny(
                        uiaTask, Task.Delay(350))
                        .ConfigureAwait(false);
                    PetPerchProbeResult? uia = null;
                    if (done == uiaTask)
                    {
                        try { uia = await uiaTask
                            .ConfigureAwait(false); }
                        catch { uia = null; }
                    }
                    await Dispatcher.InvokeAsync(() =>
                    {
                        _perchProbeInFlight = false;
                        if (_closed || !PerchActive)
                            return;
                        if (uia == null)
                        {
                            _perchUiaAbandoned++;
                            _perchUiaBackoffUntil =
                                DateTime.UtcNow +
                                TimeSpan.FromSeconds(
                                    60);
                            return;
                        }
                        _perchProbeMs = uia.Ms;
                        _perchProbeNodes = uia.Nodes;
                        probe.UiaSegments =
                            uia.UiaSegments;
                        if (probe.Caret == null)
                            probe.Caret = uia.Caret;
                        if (uia.Slow)
                            _perchUiaBackoffUntil =
                                DateTime.UtcNow +
                                TimeSpan.FromSeconds(
                                    30);
                        PerchFollow(probe);
                    });
                });
                return;
            }
            PerchFollow(probe);
        }

        private void PerchFollow(
            PetPerchProbeResult probe)
        {
            if (!PerchActive) return;
            // typing caret arrived under the body:
            // vacate before covering the input
            if (probe.Caret is { } caret &&
                _perch!.BodyRect.Inflate(14)
                    .Intersects(caret))
            {
                EndPerch("caret");
                _vy = -6;
                return;
            }
            var wa = WorkArea();
            var segments = PetPerch
                .SegmentsFromWindows(probe.Windows,
                    new PetRectD(wa.Left, wa.Top,
                        wa.Width, wa.Height));
            segments.AddRange(probe.UiaSegments);
            var body = Width / PetForms.FieldSpan;
            var followed = PetPerch.Follow(_perch!,
                segments, body, _perchLoaf);
            if (followed == null)
            {
                EndPerch("surface-lost");
                return;
            }
            _perch = followed;
            _perchTailSide = followed.TailSide;
        }

        // idle perch sampler: own 4s gate so follow/
        // wander modes perch too; probability param
        // scales the share of idle checks, registry
        // cooldown (extended by its param) gates
        // repeats. returns true when a perch began
        // (or is probing) so the idle act stands down
        // that check.
        private bool MaybePerch(DateTime now)
        {
            if (_perchConfig.Mode == PetPerchMode.Off ||
                _room != null || GravityOn ||
                !_settings.IdleActs ||
                _settings.ReducedMotion || Exploding ||
                PerchActive || ExamineActive || _perchProbeInFlight ||
                _stack.HasExclusive || _carry.Active ||
                _toyChasing || _dragging ||
                _host.CeremonyActive ||
                _fullscreenNow)
                return false;
            if ((now - _lastPerchCheck)
                    .TotalSeconds < 4)
                return false;
            _lastPerchCheck = now;
            if ((now - _lastInteract).TotalSeconds <
                    15)
                return false;
            if (!_behaviorOverrides.IsEnabled(
                    PetPerch.BehaviorId))
                return false;
            var probability = _behaviorOverrides
                .Param(PetPerch.BehaviorId,
                    "probability");
            if (probability <= 0) return false;
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            if (_lastRun.TryGetValue(
                    PetPerch.BehaviorId, out var last) &&
                nowMs - last < PetPerch.Behavior
                    .CooldownMs *
                    _behaviorOverrides.Param(
                        PetPerch.BehaviorId,
                        "cooldown") / 100.0)
                return false;
            var chance = PetMotion.IdleChance(_batt,
                    _settings.IdleIntensity) *
                0.55 * probability / 100;
            if (_rng.NextDouble() >
                    Math.Min(0.65, chance))
                return false;
            BeginPerch(manual: false);
            return true;
        }

        // ---- examine-content (oz dec 21 00:45) ----
        // approach a content block edge, stare,
        // paw tap/bat, rub, knock attempt. same
        // surface geometry + probe as perch
        // (geometry only, local only); active
        // input / caret / cursor hard-avoided in
        // scoring and re-checked while examining.
        private bool ExamineActive =>
            _examine != null && _examineState is
                "seeking" or "examining";

        private void BeginExamine(bool manual)
        {
            if (_perchProbeInFlight || Exploding ||
                _settings.ReducedMotion ||
                !_settings.Enabled ||
                _host.CeremonyActive || _fullscreenNow)
                return;
            if (!manual &&
                (_perchConfig.Mode ==
                     PetPerchMode.Off ||
                 !_behaviorOverrides.IsEnabled(
                     PetExamine.BehaviorId) ||
                 _behaviorOverrides.Param(
                     PetExamine.BehaviorId,
                     "probability") <= 0 ||
                 _stack.HasExclusive || _carry.Active ||
                 _toyChasing || _dragging))
                return;
            EndExamine("replace");
            EndPerch("replace");
            if (_carry.Carrying)
                DropToy("examine-content");
            _floating = true;
            ApplySize();
            ProbeSurfaces(probe =>
                ContinueExamine(probe, manual));
        }

        private void ContinueExamine(
            PetPerchProbeResult probe, bool manual)
        {
            if (_closed || Exploding ||
                _host.CeremonyActive || _fullscreenNow)
                return;
            var wa = WorkArea();
            var segments = PetPerch
                .SegmentsFromWindows(probe.Windows,
                    new PetRectD(wa.Left, wa.Top,
                        wa.Width, wa.Height));
            segments.AddRange(probe.UiaSegments);
            var (mx, my) = CursorDips();
            var body = Width / PetForms.FieldSpan;
            var candidates = PetExamine.Score(
                segments, new PetPerchContext
                {
                    PetX = _cx, PetY = _cy,
                    Body = body,
                    CursorX = mx, CursorY = my,
                    Caret = probe.Caret,
                    Focus = probe.Focus,
                    WorkArea = new PetRectD(wa.Left,
                        wa.Top, wa.Width, wa.Height),
                    Occluders = probe.Windows,
                }, _rng.NextDouble);
            _examineCandidateCount =
                candidates.Count;
            if (candidates.Count == 0)
            {
                DebugLog(PetExamine
                    .DescribeForAudit(
                        _perchConfig.Mode,
                        "no-block", null, null, 0,
                        _perchProbeMs,
                        _perchProbeNodes));
                return;
            }
            var pick = candidates[0];
            var dur = (int)(PetBehaviors
                .SampleDuration(PetExamine.Behavior,
                    _rng.NextDouble) *
                _behaviorOverrides.DurationScale(
                    PetExamine.BehaviorId));
            var inst = _stack.Add(
                PetExamine.Behavior,
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds(), dur);
            if (inst == null) return;
            _examine = pick;
            _examineState = "seeking";
            _examinePhase =
                PetExaminePhase.Approach;
            _examinePhaseProgress = 0;
            _examineTaps = (int)Math.Round(
                _behaviorOverrides.Param(
                    PetExamine.BehaviorId,
                    "taps", 3));
            _examineRub = _rng.NextDouble() * 100 <
                _behaviorOverrides.Param(
                    PetExamine.BehaviorId,
                    "rub", 60);
            _examineKnock = _rng.NextDouble() * 100 <
                _behaviorOverrides.Param(
                    PetExamine.BehaviorId,
                    "knock", 35);
            _examineRevalidateAt = DateTime.UtcNow +
                TimeSpan.FromSeconds(1.5);
            _lastActId = PetExamine.BehaviorId;
            _lastRun[PetExamine.BehaviorId] =
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds();
            _orbitEpoch++;
            _floating = true;
            ApplySize();
            _chaseUntil = DateTime.UtcNow +
                TimeSpan.FromMilliseconds(dur + 1200);
            _catFormUntil = DateTime.UtcNow +
                TimeSpan.FromMilliseconds(dur) +
                TimeSpan.FromSeconds(
                    _settings.FormPreference == "cloud"
                        ? 0 : _settings.FormLingerSecs);
            DebugLog(PetExamine.DescribeForAudit(
                _perchConfig.Mode,
                manual ? "seeking-manual" : "seeking",
                pick.Segment.Kind,
                PetExaminePhase.Approach,
                candidates.Count, _perchProbeMs,
                _perchProbeNodes));
            _canvas.InvalidateVisual();
        }

        private void EndExamine(string reason)
        {
            if (_examineState == "none" &&
                _examine == null)
                return;
            DebugLog(PetExamine.DescribeForAudit(
                _perchConfig.Mode, "end-" + reason,
                _examine?.Segment.Kind,
                ExamineActive ? _examinePhase : null,
                _examineCandidateCount,
                _perchProbeMs, _perchProbeNodes));
            _examine = null;
            _examineState = "none";
            _stack.Remove(PetExamine.BehaviorId);
            if (_floating)
                _chaseUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(1100);
        }

        // per-frame examine upkeep: phase clock
        // from act progress, arrival, facing the
        // block, cursor intrusion, act expiry,
        // ceremony gate. surface revalidation
        // rides the slow tick.
        private void ExamineFrame(DateTime now,
            double dtSec, double mx, double my)
        {
            if (!ExamineActive) return;
            if (_toyChasing || _carry.Active)
            {
                EndExamine("toy");
                return;
            }
            if (_host.CeremonyActive)
            {
                EndExamine("ceremony");
                return;
            }
            var inst = _stack.Acts.FirstOrDefault(
                a => a.Behavior.Id ==
                    PetExamine.BehaviorId);
            if (inst == null)
            {
                EndExamine("done");
                return;
            }
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            var (phase, phaseProgress) =
                PetExamineSequence.PhaseAt(
                    inst.Progress(nowMs),
                    _examineRub, _examineKnock);
            if (phase != _examinePhase)
                DebugLog(PetExamine
                    .DescribeForAudit(
                        _perchConfig.Mode,
                        _examineState,
                        _examine!.Segment.Kind,
                        phase,
                        _examineCandidateCount,
                        _perchProbeMs,
                        _perchProbeNodes));
            _examinePhase = phase;
            _examinePhaseProgress = phaseProgress;
            var body = Width / PetForms.FieldSpan;
            var dx = _examine!.CentreX - _cx;
            var dy = _examine.CentreY - _cy;
            var dist = Math.Sqrt(dx * dx + dy * dy);
            if (_examineState == "seeking" &&
                (dist < Math.Max(20, body * 0.16) ||
                 phase >= PetExaminePhase.Stare))
                _examineState = "examining";
            if (_examineState == "examining")
            {
                // face the block (SE/SW sitting):
                // paw side toward the edge so the
                // tap lands on it
                _heading = PetDirectional.TurnToward(
                    _heading,
                    _examine.Facing > 0
                        ? Math.PI / 4
                        : 3 * Math.PI / 4,
                    dtSec);
                _facing = _examine.Facing;
                // cursor arriving at the body or
                // the paw point ends it: hop off
                // away from the hand
                var pdx = mx - _examine.EdgeX;
                var pdy = my - _examine.EdgeY;
                if (_examine.BodyRect.Inflate(6)
                        .Contains(mx, my) ||
                    Math.Sqrt(pdx * pdx + pdy * pdy) <
                        body * 0.4)
                {
                    var away = mx <= _cx ? 1 : -1;
                    EndExamine("cursor");
                    _vx = away * 7;
                    _vy = -6;
                }
            }
        }

        // slow-tick revalidation: caret/focus has
        // not arrived at the block, window-edge
        // targets follow small movement. uia
        // targets are not re-probed mid-act (act
        // is 10-20s; caret check still runs) --
        // no extra accessibility-tree cost.
        private void ExamineRevalidate(DateTime now)
        {
            if (!ExamineActive ||
                now < _examineRevalidateAt ||
                _perchProbeInFlight)
                return;
            _examineRevalidateAt = now +
                TimeSpan.FromSeconds(1.5);
            var dpi = VisualTreeHelper.GetDpi(this);
            var probe = PetPerchProbe.ProbeWindows(
                PerchExcludeHandles(), dpi.DpiScaleX,
                dpi.DpiScaleY);
            var body = Width / PetForms.FieldSpan;
            if (probe.Caret is { } caret &&
                (_examine!.BodyRect.Inflate(14)
                    .Intersects(caret) ||
                 caret.Inflate(body * 0.3).Contains(
                     _examine.EdgeX,
                     _examine.EdgeY)))
            {
                EndExamine("caret");
                _vy = -6;
                return;
            }
            if (probe.Focus is { } focus &&
                !focus.IsEmpty &&
                focus.Inflate(12).Contains(
                    _examine!.EdgeX,
                    _examine.EdgeY))
            {
                EndExamine("focus");
                _vy = -6;
                return;
            }
            var kind = _examine!.Segment.Kind;
            if (kind is PetEdgeKind.WindowTop or
                    PetEdgeKind.WindowBottom)
            {
                var wa = WorkArea();
                var segments = PetPerch
                    .SegmentsFromWindows(
                        probe.Windows,
                        new PetRectD(wa.Left, wa.Top,
                            wa.Width, wa.Height));
                var followed = PetExamine.Follow(
                    _examine, segments, body);
                if (followed == null)
                {
                    EndExamine("block-lost");
                    return;
                }
                _examine = followed;
            }
        }

        // idle examine sampler: own 4s gate like
        // perch, probability param scales the
        // share, registry cooldown (extended by
        // its param) gates repeats. perch and
        // examine never run together.
        private bool MaybeExamine(DateTime now)
        {
            if (_perchConfig.Mode ==
                    PetPerchMode.Off ||
                _room != null || GravityOn ||
                !_settings.IdleActs ||
                _settings.ReducedMotion || Exploding ||
                ExamineActive || PerchActive ||
                _perchProbeInFlight ||
                _stack.HasExclusive || _carry.Active ||
                _toyChasing || _dragging ||
                _host.CeremonyActive ||
                _fullscreenNow)
                return false;
            if ((now - _lastExamineCheck)
                    .TotalSeconds < 4)
                return false;
            _lastExamineCheck = now;
            if ((now - _lastInteract).TotalSeconds <
                    15)
                return false;
            if (!_behaviorOverrides.IsEnabled(
                    PetExamine.BehaviorId))
                return false;
            var probability = _behaviorOverrides
                .Param(PetExamine.BehaviorId,
                    "probability");
            if (probability <= 0) return false;
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            if (_lastRun.TryGetValue(
                    PetExamine.BehaviorId,
                    out var last) &&
                nowMs - last < PetExamine.Behavior
                    .CooldownMs *
                    _behaviorOverrides.Param(
                        PetExamine.BehaviorId,
                        "cooldown") / 100.0)
                return false;
            var chance = PetMotion.IdleChance(_batt,
                    _settings.IdleIntensity) *
                0.45 * probability / 100;
            if (_rng.NextDouble() >
                    Math.Min(0.65, chance))
                return false;
            BeginExamine(manual: false);
            return true;
        }

        // ---- explode (slice 2) ----

        private PetParticleWindow EnsureParticles()
        {
            if (_particles == null)
            {
                _particles = new PetParticleWindow();
                _particleHandle = _host.RegisterWindow(
                    _particles,
                    new ModuleWindowDescriptor
                    {
                        Key = "pet-particles",
                        Title = "la.pet particles",
                        DefaultPinned = true,
                        HideOnFullscreen = false,
                        ClickThrough = true,
                    });
                _particles.Closed += (_, _) =>
                {
                    _particles = null;
                    _particleHandle?.Dispose();
                    _particleHandle = null;
                };
            }
            return _particles;
        }

        // particle window = bounding box of live
        // particles, hidden the frame none live
        // (dec 21 2026 dnd fix: never a monitor-
        // covering topmost window; see core
        // PetParticleBounds). explode glyphs
        // count while exploding. returns the
        // window when shown, null when hidden.
        private PetParticleWindow? SyncParticleWindow()
        {
            var points =
                new List<(double, double, double)>();
            if (_explode != null)
                foreach (var g in _explode)
                    points.Add((g.X, g.Y, g.FontPx));
            foreach (var t in _trail)
                points.Add((t.X, t.Y, t.FontPx));
            foreach (var sp in _sparkles)
                points.Add((sp.X, sp.Y, sp.FontPx));
            var bounds = PetParticleBounds
                .Compute(points);
            if (bounds != null && _explode != null)
            {
                _explodeBounds = PetParticleBounds
                    .GrowOnly(_explodeBounds,
                        bounds.Value);
                bounds = _explodeBounds;
                _particleBounds = bounds;
            }
            else if (bounds != null)
            {
                // trail/sparkles: hysteresis, not
                // per-frame follow (dec 28 desync)
                _particleBounds = PetParticleBounds
                    .Hold(_particleBounds, bounds.Value);
                bounds = _particleBounds;
            }
            if (bounds == null)
            {
                _particleBounds = null;
                _particles?.Hide();
                return null;
            }
            var win = EnsureParticles();
            win.Canvas.Trail = _trail;
            win.Canvas.Sparkles = _sparkles;
            if (_explode != null)
                win.Canvas.Explode = _explode;
            win.PlaceOver(bounds.Value);
            if (!win.IsVisible &&
                !_hiddenForFullscreen)
                win.Show();
            win.Canvas.InvalidateVisual();
            return win;
        }

        private void StartExplode(PetBehavior act,
            IReadOnlyDictionary<string, double>?
                actParams = null,
            IReadOnlyDictionary<string, string>?
                stringParams = null)
        {
            var wa = WorkArea();
            var view = new PetRect(wa.Left, wa.Top,
                wa.Width, wa.Height);
            var glyphs = _canvas.FrameGlyphs;
            if (glyphs.Count == 0)
            {
                // never rendered yet: force a frame so
                // the burst is still his actual glyphs
                _canvas.InvalidateVisual();
                UpdateLayout();
                glyphs = _canvas.FrameGlyphs;
            }
            if (glyphs.Count == 0) return;
            // reassemble param (slice 6 part 2):
            // elsewhere = classic teleport, home =
            // glyphs reform at home, origin = reform
            // where he burst
            var reassemble = stringParams != null &&
                    stringParams.TryGetValue(
                        "reassemble", out var ra)
                ? ra : "elsewhere";
            var (destX, destY) = reassemble switch
            {
                "home" => (_homeX, _homeY),
                "origin" => (_cx, _cy),
                _ => PetExplode.Destination(
                    _cx, _cy, view, Width,
                    _rng.NextDouble),
            };
            _explodeDestX = destX;
            _explodeDestY = destY;
            _explode = PetExplode.Plan(_cx, _cy,
                destX, destY, view, glyphs,
                _rng.NextDouble,
                actParams != null &&
                    actParams.TryGetValue("scatter",
                        out var scatterPct)
                    ? scatterPct : 100,
                actParams != null &&
                    actParams.TryGetValue("spin",
                        out var spinPct)
                    ? spinPct : 100);
            _explodeElapsed = 0;
            _explodeBounds = null;
            // exploding counts as active in the frame
            // clock: every vsync while he is glyphs
            _explodeDurSec = act.DurMs / 1000.0 *
                _behaviorOverrides.DurationScale(
                    act.Id);
            _explodeFinalPainted = false;
            // idle explode from home: reassemble
            // elsewhere, hover, then float back (web);
            // wander/follow stay out
            _explodeReturnHome = !_floating &&
                _settings.ChaseMode is "off" or
                    "sometimes";
            _stack.Clear();
            _stack.Add(act, DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds(), null,
                actParams, stringParams);
            _lastActId = act.Id;
            _lastRun[act.Id] = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            _floating = true;
            ApplySize();
            _vx = _vy = 0;
            // no fade seam: particle window shows the
            // exact frame glyphs at their drawn spots
            // first, body hides in the same tick
            SyncParticleWindow();
            _mirror?.Hide();
            _canvas.Visibility = Visibility.Hidden;
            IsHitTestVisible = false;
            DebugLog("explode " + act.Id + " glyphs=" +
                _explode.Count);
        }

        private void StepExplode(double dtSec)
        {
            if (_explode == null) return;
            var tStart = _explodeElapsed;
            _explodeElapsed += dtSec;
            var wa = WorkArea();
            var view = new PetRect(wa.Left, wa.Top,
                wa.Width, wa.Height);
            if (_explodeElapsed >= _explodeDurSec)
            {
                if (!_explodeFinalPainted)
                {
                    // one real frame of fully reassembled
                    // glyphs before the body returns
                    foreach (var p in _explode)
                    {
                        p.Landed = true;
                        p.X = p.SlotX; p.Y = p.SlotY;
                        p.Rot = 0;
                    }
                    _explodeFinalPainted = true;
                    SyncParticleWindow();
                    return;
                }
                FinishExplode();
                return;
            }
            PetExplode.StepFrame(_explode, tStart,
                dtSec, view);
            SyncParticleWindow();
        }

        private void FinishExplode()
        {
            // body restored exactly where the glyphs
            // reassembled, same tick the particle canvas
            // clears: no fade, no jump (oz dec 18)
            _cx = _explodeDestX;
            _cy = _explodeDestY;
            _vx = _vy = 0;
            SyncWindowPos();
            _explode = null;
            _explodeBounds = null;
            if (_particles != null)
                _particles.Canvas.Explode =
                    new List<ExplodeParticle>();
            SyncParticleWindow();
            _canvas.Visibility = Visibility.Visible;
            IsHitTestVisible = true;
            _stack.Remove("explode-teleport");
            _stack.Remove("explode-idle");
            if (_explodeReturnHome)
                _chaseUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(900);
            else if (_settings.ChaseMode == "sometimes")
                _chaseUntil = DateTime.UtcNow +
                    TimeSpan.FromMilliseconds(2500);
            _explodeReturnHome = false;
            _canvas.InvalidateVisual();
            DebugLog("explode done, reassembled");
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


        // cursor wobble (oz dec 19 20:20 cst):
        // opt-in only. bat connects at progress
        // ~0.45/0.8; blocked by button down, typing
        // form, ceremony, fullscreen; user mouse
        // movement cancels and wins.
        private void CursorWobbleTick(DateTime now)
        {
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            var blocked = _hiddenForFullscreen ||
                _host.CeremonyActive ||
                _keyboard.FormVisible ||
                (GetAsyncKeyState(0x01) & 0x8000) != 0 ||
                (GetAsyncKeyState(0x02) & 0x8000) != 0;
            if (!_wobble.Active &&
                _settings.CursorWobble &&
                !_settings.ReducedMotion)
            {
                var bat = _stack.Acts.FirstOrDefault(
                    a => a.Behavior.Id ==
                        "cat-bat-cursor");
                // contact rule (oz dec 28): wobble
                // only if the paw actually reaches
                // the cursor at the contact frame;
                // a swing at empty air whiffs
                var batProg = bat?.Progress(nowMs) ?? 0;
                var pawContact = false;
                if (bat != null && batProg >= 0.36)
                {
                    var (pmx, pmy) = CursorDips();
                    var bodyDip = Width /
                        PetForms.FieldSpan;
                    var facing = pmx >= _cx ? 1 : -1;
                    var (ex, ey) = PetContact
                        .EndpointAt("cat-bat", _cx,
                            _cy, bodyDip, facing);
                    pawContact = Math.Sqrt(
                        Math.Pow(ex - pmx, 2) +
                        Math.Pow(ey - pmy, 2)) <
                        Math.Max(36, bodyDip * 0.38);
                }
                if (bat != null &&
                    bat.StartMs != _wobbleBatStart &&
                    batProg > 0.62 && !pawContact)
                    _wobbleBatStart = bat.StartMs;
                if (bat != null &&
                    bat.StartMs != _wobbleBatStart &&
                    batProg >= 0.4 && pawContact)
                {
                    _wobbleBatStart = bat.StartMs;
                    var (mx, my) = CursorDips();
                    var dpi = VisualTreeHelper
                        .GetDpi(this);
                    if (_wobble.TryStart(
                            mx * dpi.DpiScaleX,
                            my * dpi.DpiScaleY,
                            mx - _cx, my - _cy,
                            _settings.CursorWobblePx *
                                dpi.DpiScaleX,
                            nowMs, blocked))
                        _wobbleLastSet = (mx *
                            dpi.DpiScaleX, my *
                            dpi.DpiScaleY);
                }
            }
            if (!_wobble.Active) return;
            var moved = GetCursorPos(out var cp) &&
                (Math.Abs(cp.X - _wobbleLastSet.X) >
                    2 ||
                 Math.Abs(cp.Y - _wobbleLastSet.Y) >
                    2);
            var pos = _wobble.Tick(nowMs, moved,
                blocked);
            if (pos != null)
            {
                SetCursorPos((int)Math.Round(pos.Value.X),
                    (int)Math.Round(pos.Value.Y));
                _wobbleLastSet = pos.Value;
            }
        }

        private (double X, double Y) CursorDips()
        {
            if (!GetCursorPos(out var p))
                return (_cx, _cy);
            var dpi = VisualTreeHelper.GetDpi(this);
            return (p.X / dpi.DpiScaleX,
                p.Y / dpi.DpiScaleY);
        }

        private void HookRendering()
        {
            if (_renderingHooked) return;
            _renderingHooked = true;
            _clock.Reset();
            _trailPrevValid = false;
            CompositionTarget.Rendering += OnRendering;
        }

        private void UnhookRendering()
        {
            if (!_renderingHooked) return;
            _renderingHooked = false;
            CompositionTarget.Rendering -= OnRendering;
        }

        // active = every vsync; idle sitting = half
        // rate (old 33ms cadence, no new idle cost).
        // movement start is caught by floating+act /
        // chase state, then _loco.Moving holds it.
        private bool FrameActive =>
            Exploding || _dragging || _pokeAmp > 0 ||
            _stack.Count > 0 || _loco.Moving ||
            PetFrameClock.MovingVelocity(_vx, _vy) ||
            _toyChasing || _carry.Active ||
            PerchActive || ExamineActive ||
            _chain != null ||
            _gaitAmplitude > 0.02 ||
            _standBlend is > 0.001 and < 0.999 ||
            (_toy.Visible && _toy.Moving) ||
            AudioActive || _keyboard.Envelope > 0.001 ||
            (_floating &&
                _settings.ChaseMode is "follow"
                    or "wander") ||
            DateTime.UtcNow < _chaseUntil;

        private void OnRendering(object? sender,
            EventArgs e)
        {
            if (_closed || _hiddenForFullscreen) return;
            var t = e is RenderingEventArgs r
                ? r.RenderingTime.TotalSeconds
                : DateTime.UtcNow.TimeOfDay.TotalSeconds;
            if (!_clock.Tick(t, FrameActive,
                    out var dtSec, out var dtFrames))
                return;
            // a frame fault must not toast as an
            // unhandled ui exception or kill the
            // render loop (oz dec 29 01:50 cst:
            // NullReferenceException in Frame while
            // backspacing library search): log
            // named, throttled, next vsync retries
            try { Frame(dtSec, dtFrames); }
            catch (Exception ex)
            {
                var now = DateTime.UtcNow;
                if ((now - _lastFrameErrorLog)
                        .TotalSeconds >= 30)
                {
                    _lastFrameErrorLog = now;
                    _host.LogError("la.pet frame",
                        ex);
                }
            }
        }

        private void Frame(double dtSec,
            double dtFrames)
        {
            var now = DateTime.UtcNow;
            var dtMs = dtSec * 1000;
            if (_hiddenForFullscreen) return;
            DrainKeycaps();
            if (!Exploding)
                _time += dtFrames * _batt.Speed;
            if (_pokeAmp > 0)
                _pokeAmp = Math.Max(0,
                    _pokeAmp - dtFrames * 1.4);
            // hold-to-carry progress cue: squash
            // ramps over the hold so the gesture
            // is visible building (oz jan 1 2027:
            // invisible 300ms hold read as "cannot
            // drag him at all")
            if (_dragging && !_dragGrabbed)
                _pokeAmp = Math.Max(_pokeAmp,
                    24 * PetDragGesture.HoldProgress(
                        (now - _dragDownAt)
                            .TotalMilliseconds));
            _frameDtSec = dtSec;
            var zoomiesWasActive = _zoomiesRun !=
                null && _stack.Acts.Any(a =>
                    a.Behavior.Kind == "cat-zoomies");
            _stack.Prune(DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds());
            // contact acts (bat-toy/bat-cursor): the
            // swing clock pauses while he is still
            // travelling to paw range, capped -- an
            // act expiring mid-approach read as
            // batting never happening (oz dec 28).
            // past the cap the swing plays out and
            // can whiff honestly.
            {
                var contactInst = _stack.Acts
                    .LastOrDefault(a =>
                        a.Behavior.Kind is
                            "cat-knock" or "cat-bat");
                if (contactInst != null &&
                    contactInst.Progress(
                        DateTimeOffset.UtcNow
                            .ToUnixTimeMilliseconds()) <
                        PetBatContact.SwingStart)
                {
                    var (cmx, cmy) = CursorDips();
                    var (tx, ty) = ContactTarget(
                        contactInst.Behavior.Kind,
                        cmx, cmy);
                    if (WrapOn)
                        tx = PetWrapMath.UnwrapNear(
                            tx, _cx,
                            DomainBounds()
                                .Width);
                    var bodyDip = Width /
                        PetForms.FieldSpan;
                    var facing = tx >= _cx ? 1 : -1;
                    var (cdx, cdy) = ContactCentre(
                        contactInst.Behavior.Kind,
                        tx, ty, bodyDip, facing);
                    var cdist = Math.Sqrt(
                        Math.Pow(cdx - _cx, 2) +
                        Math.Pow(cdy - _cy, 2));
                    if (cdist > Math.Max(28,
                            bodyDip * 0.22) &&
                        _batApproachPauseMs < 6000)
                    {
                        contactInst.StartMs +=
                            (long)Math.Round(dtMs);
                        _batApproachPauseMs += dtMs;
                    }
                }
                else _batApproachPauseMs = 0;
            }
            StepFloatScale(now, dtFrames);
            StepDepth(now, dtSec);
            if (zoomiesWasActive &&
                (_zoomiesRun?.Done == true ||
                 !_stack.Acts
                    .Any(a => a.Behavior.Kind ==
                        "cat-zoomies")))
                EndZoomies();
            // form morph: ~0.8s density-field blend
            // toward the target form (preference cat
            // = mostly cat; auto/cloud = cat while a
            // cat act + linger holds, else cloud)
            var wantCat =
                _settings.FormPreference == "cat" ||
                now < _catFormUntil ||
                _stack.Acts.Any(a =>
                    a.Behavior.Form == PetForms.Cat);
            var formTarget = wantCat ? 1.0 : 0.0;
            var formStep = dtSec / 0.8;
            _formBlend = PetMath.Clamp(
                _formBlend + PetMath.Clamp(
                    formTarget - _formBlend,
                    -formStep, formStep), 0, 1);
            CursorWobbleTick(now);
            SyncKeyboardGates();
            var kbTransition = _keyboard.Tick(
                DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds(),
                KeyboardConfig);
            if (kbTransition != null)
                DebugLog(kbTransition);

            // gaze priority (web oz dec 17): toy while
            // it moves, cursor otherwise
            var (mx, my) = CursorDips();
            var gazeTargetX = mx;
            var gazeTargetY = my;
            if (ExamineActive)
            {
                // stare at the block edge, not the
                // cursor, while examining
                gazeTargetX = _examine!.EdgeX;
                gazeTargetY = _examine.EdgeY;
            }
            else if (_toy.Visible && _toy.Moving &&
                !_carry.Carrying)
            {
                gazeTargetX = _toy.X;
                gazeTargetY = _toy.Y;
            }
            var gdx = WrapOn
                ? PetWrapMath.Delta(_cx,
                    gazeTargetX,
                    DomainBounds().Width)
                : gazeTargetX - _cx;
            var gdy = gazeTargetY - _cy;
            var glen = Math.Max(1,
                Math.Sqrt(gdx * gdx + gdy * gdy));
            var gx = PetMath.Clamp(gdx / glen, -1, 1);
            var gy = PetMath.Clamp(gdy / glen, -1, 1);
            var gazeAlpha = PetFrameClock.SmoothAlpha(
                0.12, dtFrames);
            _gazeX += (gx - _gazeX) * gazeAlpha;
            _gazeY += (gy - _gazeY) * gazeAlpha;
            if (Math.Abs(mx - _cx) > 2 &&
                _lastCursorX != mx)
                _lastCursorX = mx;
            // cursor velocity for contact lead
            // (oz dec 20 14:46: moving cursor
            // re-target/lead)
            if (dtSec > 0)
            {
                var cvx = (mx - _prevCursorX) /
                    dtSec;
                var cvy = (my - _prevCursorY) /
                    dtSec;
                var cursorAlpha = PetFrameClock
                    .SmoothAlpha(0.3, dtFrames);
                _cursorVx += (PetMath.Clamp(cvx,
                    -1500, 1500) - _cursorVx) *
                    cursorAlpha;
                _cursorVy += (PetMath.Clamp(cvy,
                    -1500, 1500) - _cursorVy) *
                    cursorAlpha;
            }
            _prevCursorX = mx;
            _prevCursorY = my;
            PerchFrame(now, dtSec, mx, my);
            ExamineFrame(now, dtSec, mx, my);
            // cursor motion alone does not reset idle
            // on desktop (global cursor moves constantly)

            var startX = _cx;
            var startY = _cy;
            if (Exploding)
            {
                StepExplode(dtSec);
            }
            else if (!_settings.ReducedMotion &&
                     !_dragging)
            {
                // depth speed coupling: same
                // world-speed, screen-speed by z
                MoveStep(now, mx, my, dtFrames *
                    PetDepth.SpeedFactor(DepthZ,
                        _settings.DepthIntensity));
            }
            // locomotion from actual translation
            // (oz dec 20 14:43 cst): sustained
            // movement any direction = quad gait,
            // sit only stationary. sampled after
            // the move so southward slow drift,
            // wander-rest, carry, return-home all
            // count; performing/dragging/exploding
            // and reduced motion hold the pose.
            var performing = PerformHold(mx, my);
            // toroidal translation: a crossing is
            // one continuous step, not a screen-
            // width jump (gait/loco/heading)
            var dxMove = WrapOn
                ? PetWrapMath.Delta(startX, _cx,
                    DomainBounds().Width)
                : _cx - startX;
            var dyMove = _cy - startY;
            var standTarget = _loco.Update(
                dxMove, dyMove, dtSec,
                performing || _dragging ||
                Exploding ||
                _settings.ReducedMotion);
            var speedDipSec = _loco.SpeedDipSec;
            // phase by actual translation, not
            // smoothed speed (footfall/ground sync);
            // held pose = no ground passing = no phase
            // rendered vertical travel includes
            // horizon drift while z moves (dec 31
            // z audit): locomotion dy alone left
            // phase behind the ground actually
            // passing under the paws during depth
            // travel (~36dip/s at full z rate)
            var horizonY = DepthOn
                ? PetDepth.HorizonOffset(_z,
                    DomainBounds().Height,
                    _settings.DepthIntensity)
                : 0;
            var horizonDelta = DepthOn && _prevDepthOn
                ? horizonY - _prevHorizonY : 0;
            _prevHorizonY = horizonY;
            _prevDepthOn = DepthOn;
            var gaitDist = performing || _dragging ||
                    Exploding ||
                    _settings.ReducedMotion
                ? 0
                : Math.Sqrt(dxMove * dxMove +
                    (dyMove + horizonDelta) *
                    (dyMove + horizonDelta));
            _gaitPhase = PetGait
                .AdvancePhaseByDistance(
                    _gaitPhase, gaitDist, Width);
            var ampTarget = performing ? 0 :
                Math.Max(PetGait.AmplitudeFor(
                    speedDipSec,
                    _settings.ReducedMotion),
                    _loco.Moving &&
                    !_settings.ReducedMotion
                        ? 0.35 : 0);
            _gaitAmplitude += (ampTarget -
                _gaitAmplitude) *
                Math.Min(1, dtSec * 6);
            if (dxMove > 0.7) _facing = 1;
            else if (dxMove < -0.7) _facing = -1;
            // contact aim (oz dec 29: batting
            // opposite the mouse): facing AND
            // heading turn to the contact target
            // (cursor for bat, toy for knock).
            // heading alone mirrors the rendered
            // paw (canvas sitMirror), and heading
            // used to keep the approach direction
            // -- arriving from beyond the target
            // swung the paw away from it.
            var contactAim = ContactAim(mx, my);
            if (contactAim != null)
                _facing = contactAim.Value.Facing;
            if (contactAim != null)
                _heading = PetDirectional.TurnToward(
                    _heading,
                    contactAim.Value.Heading, dtSec);
            else if (_zoomiesRun?.HeadingOverride is
                    double flipHeading)
                // wall climb/flip pose owns heading:
                // vertical up the wall, reversing to
                // the outbound leg through the flip
                _heading = flipHeading;
            else if (speedDipSec > 15 &&
                (dxMove != 0 || dyMove != 0))
                _heading = PetDirectional
                    .TurnToward(_heading,
                        Math.Atan2(dyMove, dxMove),
                        dtSec);
            var standStep = dtSec / 0.30;
            _standBlend = PetMath.Clamp(
                _standBlend + PetMath.Clamp(
                    standTarget - _standBlend,
                    -standStep, standStep), 0, 1);
            if (now < _previewVizUntil &&
                !_audio.Current.Active)
            {
                // previewing a visualizer form with no
                // music: synthetic bands so the form
                // reads; real audio always wins
                var t = now.TimeOfDay.TotalSeconds;
                var spec = new double[28];
                var scope = new double[28];
                var wave = new double[28];
                for (int i = 0; i < 28; i++)
                {
                    spec[i] = 0.25 + 0.65 * Math.Abs(
                        Math.Sin(t * 2.1 + i * 0.45));
                    scope[i] = Math.Sin(
                        t * 3.0 + i * 0.6) * 0.8;
                    // peak envelope with beats and
                    // quiet gaps, so the waveform
                    // preview reads as a waveform
                    wave[i] = Math.Min(1,
                        (0.12 + 0.85 * Math.Abs(
                            Math.Sin(t * 1.7 +
                                i * 0.38))) *
                        (0.45 + 0.55 * Math.Abs(
                            Math.Sin(i * 0.55 -
                                t * 0.9))));
                }
                _audio.Push(new AudioBandsFrame
                {
                    Playing = true,
                    Source = "preview",
                    Bass = 0.6 + 0.35 *
                        Math.Sin(t * 4.2),
                    Mids = 0.55, Highs = 0.45,
                    Level = 0.65,
                    Spectrum = spec, Scope = scope,
                    Wave = wave,
                }, now);
            }
            _audio.Tick(now, dtSec);
            if (AudioActive && !Exploding)
            {
                // highs -> sparkle rate (cap shared
                // with impact sparkles)
                var map = _audio.Map(
                    _settings.AudioIntensity / 100,
                    _settings.ReducedMotion, Width);
                _audioSparkleAcc +=
                    map.Sparkle * dtSec * 6;
                while (_audioSparkleAcc >= 1)
                {
                    _audioSparkleAcc -= 1;
                    SpawnImpactSparkle(
                        _cx + (_rng.NextDouble() - 0.5) *
                            Width * 0.7,
                        // horizon-shifted render
                        // centre (dec 31 z audit:
                        // sparkles spawned at
                        // locomotion y, up to ~65dip
                        // off the rendered body at
                        // z extremes)
                        _cy + horizonY +
                            (_rng.NextDouble() - 0.5) *
                            Width * 0.7);
                }
            }
            ChainTick(now);
            CursorReactiveBatTick();
            StepToy(dtSec);
            if (_room != null)
            {
                var rect = _room.ClientRectScreen();
                var batting = _stack.Acts.Any(a =>
                    a.Behavior.Kind is
                        "cat-knock" or "cat-bat");
                var knocked = _room.Layout
                    .StepKnockables(dtSec,
                        _cx - rect.Left,
                        _cy - rect.Top,
                        Math.Sqrt(_vx * _vx +
                            _vy * _vy) * 60,
                        batting,
                        _toy.X - rect.Left,
                        _toy.Y - rect.Top,
                        _toy.Speed);
                foreach (var k in knocked)
                {
                    SpawnImpactSparkle(
                        rect.Left + k.X,
                        rect.Top + k.Y);
                    DebugLog("room knockable off " +
                        "shelf: " + k.Id +
                        " (stays down this session)");
                }
                if (knocked.Count > 0 ||
                    _room.Layout.Knockables.Any(k =>
                        k.Falling))
                    _room.InvalidateRoom();
            }
            StepTrail(dtSec, dtMs);
            SyncMirror();
            SyncToyMirror();
            if (!Exploding) _canvas.InvalidateVisual();
        }

        private double _lastCursorX;

        // act/locomotion arbitration (oz dec 20
        // 01:45 cst): arrive kinds perform once
        // near target or past 35%; locomotion,
        // gait and stand blend all yield
        // contact target with velocity lead
        private (double X, double Y) ContactTarget(
            string kind, double mx, double my)
        {
            if (kind == "cat-knock" && _toy.Visible)
                return (_toy.X, _toy.Y);
            var leadX = PetMath.Clamp(
                _cursorVx * 0.12, -60, 60);
            var leadY = PetMath.Clamp(
                _cursorVy * 0.12, -60, 60);
            return (mx + leadX, my + leadY);
        }

        // aim for the running contact act: target
        // side + heading, wrap-unwrapped. null =
        // no contact act running.
        private (double Facing, double Heading)?
            ContactAim(double mx, double my)
        {
            var inst = _stack.Acts.LastOrDefault(a =>
                PetContact.IsContact(
                    a.Behavior.Kind));
            if (inst == null) return null;
            var (tx, ty) = ContactTarget(
                inst.Behavior.Kind, mx, my);
            var dx = WrapOn
                ? PetWrapMath.Delta(_cx, tx,
                    DomainBounds().Width)
                : tx - _cx;
            var dy = ty - _cy;
            if (Math.Abs(dx) < 2 &&
                Math.Abs(dy) < 2) return null;
            return (PetContact.FacingFor(dx),
                PetContact.HeadingFor(dx, dy));
        }

        // reachable contact centre: body-margin
        // clamp, not window-half (see
        // PetContact.CentreClamped -- window-half
        // made a floor-resting toy unreachable).
        // wrap: x bounds widened a domain each
        // way so an unwrapped target across the
        // wall keeps its centre across the wall.
        private (double X, double Y)
            ContactCentre(string kind, double tx,
                double ty, double bodyDip,
                double facing)
        {
            var wa = WorkArea();
            var dom = WrapOn
                ? DomainBounds() : wa;
            var widen = WrapOn ? dom.Width : 0;
            return PetContact.CentreClamped(kind,
                tx, ty, bodyDip, facing,
                dom.Left - widen, wa.Top,
                dom.Right + widen, wa.Bottom);
        }

        private bool PerformHold(double mx, double my)
        {
            // gravity: contact acts perform grounded;
            // airborne he travels/falls first, then
            // bats (juggling, not levitating)
            if (GravityOn && _gravityEngaged &&
                !_gravity.Grounded)
            {
                _performing = false;
                return false;
            }
            // contact geometry (oz dec 20 14:46):
            // perform only once centre is at the
            // paw-reach position for the target;
            // cursor moving away re-targets
            // (hysteresis enter/exit), never a
            // progress-fraction freeze far away
            var body = Width / PetForms.FieldSpan;
            foreach (var a in _stack.Acts)
            {
                if (!PetContact.IsContact(
                        a.Behavior.Kind)) continue;
                var (tx, ty) = ContactTarget(
                    a.Behavior.Kind, mx, my);
                if (WrapOn)
                    tx = PetWrapMath.UnwrapNear(tx,
                        _cx,
                        DomainBounds().Width);
                var facing = tx >= _cx ? 1 : -1;
                var (dx, dy) = ContactCentre(
                    a.Behavior.Kind, tx, ty, body,
                    facing);
                var dist = Math.Sqrt(
                    (dx - _cx) * (dx - _cx) +
                    (dy - _cy) * (dy - _cy));
                _performing = _performing
                    ? dist <= Math.Max(48,
                        body * 0.32)
                    : dist <= Math.Max(20,
                        body * 0.16);
                return _performing;
            }
            _performing = false;
            return false;
        }

        private void MoveStep(DateTime now, double mx,
            double my, double dtFrames)
        {
            // viz anchor (oz dec 19 16:31 cst):
            // spectrum doesn't fly around. hold
            // position, bleed velocity, keep float
            // state/size; drag still moves anchor
            // (OnMouseMove writes _cx/_cy directly).
            // contact acts yield the anchor: a bat
            // sampled while typing/viz froze mid-
            // approach until its swing clock ran
            // out and whiffed in place (dec 30)
            var contactRunning = _stack.Acts.Any(a =>
                PetContact.IsContact(a.Behavior.Kind));
            if (((PetVizField.Anchors(_stack.Acts
                    .Select(a => a.Behavior.Kind)) ||
                _keyboard.Envelope > 0.001) &&
                !contactRunning ||
                PerformHold(mx, my)) && !GravityOn)
            {
                var bleed = Math.Pow(0.8, dtFrames);
                _vx *= bleed; _vy *= bleed;
                if (!_dragging) SyncWindowPos();
                return;
            }
            var wa = WorkArea();
            var size = Width;
            var mode = _settings.ChaseMode;
            var wantFloat = WantFloat(now);
            if (wantFloat && !_floating)
            {
                // size eases up in Frame; no pop here
                _floating = true;
                size = Width;
            }
            if (!wantFloat && _floating)
            {
                // spring home, settle = dock
                // home unwrapped nearest (slice 3):
                // return through the wall when home
                // is the shorter toroidal way
                var homeX = WrapOn
                    ? PetWrapMath.UnwrapNear(_homeX,
                        _cx,
                        DomainBounds().Width)
                    : _homeX;
                var (hx, hy, hvx, hvy) =
                    PetLocomotion.Step(_cx, _cy,
                        _vx, _vy, homeX, _homeY,
                        PetLocomotion.CapFor(false,
                            false, true,
                            _settings.ChaseSpeed),
                        dtFrames);
                _cx = hx; _cy = hy; _vx = hvx; _vy = hvy;
                if (WrapOn)
                {
                    var dom = DomainBounds();
                    _cx = PetWrapMath.Canonical(_cx,
                        dom.Left, dom.Width);
                }
                if (Math.Abs(PetWrapMath.Delta(_cx,
                        _homeX, WrapWidth)) < 7 &&
                    Math.Abs(_cy - _homeY) < 7)
                {
                    _floating = false;
                    _cx = WrapOn
                        ? PetWrapMath.Canonical(_homeX,
                            DomainBounds().Left,
                            DomainBounds().Width)
                        : _homeX;
                    _cy = _homeY;
                    _vx = _vy = 0;
                    ApplySize();
                }
                SyncWindowPos();
                return;
            }
            if (!_floating) return;

            double desiredX, desiredY;
            var speed = _settings.ChaseSpeed;
            // wrap domain (slice 3): targets clamp
            // to the union, not the pet's monitor,
            // so follow/toy/intercept can cross the
            // seam and the outer edge alike
            var domain = WrapOn
                ? DomainBounds() : wa;
            var domL = domain.Left + size / 2 + 2;
            var domR = domain.Right - size / 2 - 2;
            if (_catchArmed && _catchVerdict ==
                    PetToyCatchVerdict.Catch)
            {
                // catch lunge: meet the ball where it
                // is headed, not where it was thrown
                desiredX = PetMath.Clamp(_toy.X,
                    domL, domR);
                desiredY = PetMath.Clamp(_toy.Y,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 150);
            }
            else if (_toyChasing)
            {
                // fetch: head for the toy itself, a
                // little above it so he lands on it
                desiredX = PetMath.Clamp(_toy.X,
                    domL, domR);
                desiredY = PetMath.Clamp(
                    _toy.Y - size * 0.25,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 130);
            }
            else if (_carry.Seeking)
            {
                // fetch the toy itself, land above it
                desiredX = PetMath.Clamp(_toy.X,
                    domL, domR);
                desiredY = PetMath.Clamp(
                    _toy.Y - size * 0.25,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 130);
            }
            else if (_carry.Carrying &&
                     _carry.Outcome ==
                         PetToyDropOutcome.Mouse)
            {
                // fetch delivery: carry it to the cursor
                (desiredX, desiredY) = ChaseTarget(
                    mx, my, wa, size);
            }
            else if (_carry.Carrying &&
                     _carry.Outcome ==
                         PetToyDropOutcome.Home)
            {
                desiredX = _homeX;
                desiredY = _homeY;
            }
            else if (_carry.Carrying)
            {
                _toyAnchor.Clear();
                // mid-wander carry: roam target picked
                // at pickup, drop there or on the clock
                desiredX = _carry.DestX;
                desiredY = _carry.DestY;
                speed *= 0.55;
            }
            else if (PerchActive)
            {
                // travel to the seat, then hold it:
                // spring settles him onto the edge,
                // locomotion reads stationary = sit
                desiredX = PetMath.Clamp(
                    _perch!.SeatX,
                    wa.Left + size / 2 + 2,
                    wa.Right - size / 2 - 2);
                desiredY = PetMath.Clamp(
                    _perch.SeatY,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 130);
            }
            else if (ExamineActive)
            {
                // approach staging -> contact centre
                // per sequence phase; paw lands on
                // the block edge at tap/rub/knock
                var (ex, ey) = PetExamineSequence
                    .DesiredCentre(_examine!,
                        _examinePhase,
                        _examinePhaseProgress,
                        Width / PetForms.FieldSpan);
                desiredX = PetMath.Clamp(ex,
                    wa.Left + size / 2 + 2,
                    wa.Right - size / 2 - 2);
                desiredY = PetMath.Clamp(ey,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 130);
            }
            else if (_chain?.Current?.Travel ==
                         "intercept" &&
                     _chainIntercept != null)
            {
                // chain travel seam (slice 2; wrap
                // substitutes in slice 3): head for
                // the predicted intercept, stalk
                // there until the toy arrives
                desiredX = PetMath.Clamp(
                    _chainIntercept.Value.X,
                    domL, domR);
                desiredY = PetMath.Clamp(
                    _chainIntercept.Value.Y,
                    wa.Top + size / 2 + 2,
                    wa.Bottom - size / 2 - 2);
                speed = Math.Max(speed, 190);
            }
            else if (MovementTarget(now, mx, my, wa,
                         size, out desiredX,
                         out desiredY,
                         out var catSpeed))
            {
                speed = catSpeed;
            }
            else if (mode == "follow")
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
            // per-mode velocity cap (oz dec 20
            // 14:28 cst): zoomies/comet dart really
            // fast, ordinary travel ambles
            var zooming = _stack.Acts.Any(a =>
                a.Behavior.Movement ==
                    PetMovement.Dart ||
                a.Behavior.Kind == "cat-wrap");
            var lunging = _catchArmed &&
                _catchVerdict ==
                    PetToyCatchVerdict.Catch;
            var chasing = _toyChasing ||
                _carry.Seeking || mode == "follow" ||
                now < _chaseUntil ||
                _stack.Acts.Any(a =>
                    PetContact.IsContact(
                        a.Behavior.Kind));
            var cap = PetLocomotion.CapFor(
                zooming, lunging, chasing,
                _settings.ChaseSpeed);
            // zoomies speed parameter scales the
            // 1750 dart cap; comet keeps 1750,
            // ordinary locomotion stays slow
            if (_zoomiesRun != null && _stack.Acts
                    .Any(a => a.Behavior.Kind ==
                        "cat-zoomies"))
                cap = _zoomiesRun.Params.SpeedDipSec;
            if (_wanderState == "rest" &&
                mode == "wander") cap *= 0.45;
            // ---- wrap/wall modality (slice 3) ----
            // desired unwrapped to the copy nearest
            // the pet: shortest toroidal path for
            // follow/chase/toy/home/perch/examine/
            // intercept alike. zoomies plan path is
            // not unwrapped (legs own travel; only
            // edge contact negotiates), and the
            // explicit wrap bit already aims beyond
            // the edge.
            var wrapAct = _stack.Acts.Any(a =>
                a.Behavior.Kind == "cat-wrap");
            var zoomiesActive = _zoomiesRun != null &&
                _stack.Acts.Any(a => a.Behavior.Kind ==
                    "cat-zoomies");
            if (WrapOn && !zoomiesActive && !wrapAct)
                desiredX = PetWrapMath.UnwrapNear(
                    desiredX, _cx, domain.Width);
            if (GravityOn)
            {
                // modality owns travel: edge roll /
                // parkour / cling yield to ground +
                // platforms; wrap still canonicalizes
                // x inside the gravity body
                if (PetVizField.Anchors(_stack.Acts
                        .Select(a => a.Behavior.Kind)) ||
                    _keyboard.Envelope > 0.001)
                {
                    desiredX = _cx;
                    desiredY = domain.Bottom;
                }
                GravityMoveStep(now, desiredX,
                    desiredY, cap, dtFrames,
                    zooming || zoomiesActive);
                return;
            }
            _gravityEngaged = false;
            if (WrapOn)
            {
                if (now < _edgeOverrideUntil)
                {
                    // parkour/run/cling override
                    // travel owns desired briefly
                    desiredX = _edgeOverrideX;
                    desiredY = _edgeOutcome ==
                            PetEdgeOutcome.WallRun
                        ? _cy + _edgeRunDir *
                            size * 1.6
                        : _edgeOutcome ==
                            PetEdgeOutcome.WallCling
                            ? _cy : _edgeOverrideY;
                    if (_edgeOutcome ==
                            PetEdgeOutcome.WallCling)
                    {
                        _vx = 0; _vy = 0;
                        desiredX = _cx;
                    }
                }
                else
                {
                    if (_edgeOutcome ==
                            PetEdgeOutcome.WallCling &&
                        _edgeSide != 0)
                    {
                        // cling beat over: launch
                        // inward + drop
                        _vx = -_edgeSide * 6.5;
                        _vy = 2.5;
                        _edgeSide = 0;
                    }
                    var side = PetWrapMath.EdgeSide(
                        _cx, size / 2, domain.Left,
                        domain.Width);
                    if (side == 0)
                        _edgeEpisodeSide = 0;
                    else if (_edgeEpisodeSide != side)
                    {
                        var toward =
                            _vx * side > 0.4 ||
                            (desiredX - _cx) * side >
                                size * 0.4;
                        if (toward)
                        {
                            _edgeEpisodeSide = side;
                            var pref = wrapAct
                                ? PetEdgeRoll.WrapAct
                                : zoomiesActive
                                ? PetEdgeRoll
                                    .ParkourLean
                                : _toyChasing ||
                                  _carry.Active ||
                                  _catchArmed ||
                                  _chain?.Current
                                      ?.Travel ==
                                      "intercept" ||
                                  mode == "follow" ||
                                  now < _chaseUntil
                                ? PetEdgeRoll.WrapLean
                                : _stack.Acts
                                    .Select(a => a
                                        .Behavior
                                        .EdgePreference)
                                    .FirstOrDefault(p =>
                                        p != "") ??
                                  PetEdgeRoll.Balanced;
                            var outcome = PetEdgeRoll
                                .Roll(pref,
                                    _rng.NextDouble(),
                                    forcedWrap: wrapAct &&
                                        _wrapActForced);
                            _edgeOutcome = outcome;
                            _edgeSide = side;
                            DebugLog("edge " +
                                (side < 0
                                    ? "left" : "right") +
                                " pref=" + pref +
                                " outcome=" + outcome);
                            if (outcome ==
                                    PetEdgeOutcome
                                        .Wrap)
                            {
                                if (zoomiesActive)
                                {
                                    // continue through:
                                    // override beyond
                                    // the edge until
                                    // canonical crossing
                                    _edgeOverrideX =
                                        _cx + side *
                                            size * 2;
                                    _edgeOverrideY =
                                        _cy + _vy * 10;
                                    _edgeOverrideUntil =
                                        now +
                                        TimeSpan
                                            .FromSeconds(
                                                0.8);
                                    desiredX =
                                        _edgeOverrideX;
                                    desiredY =
                                        _edgeOverrideY;
                                }
                            }
                            else
                            {
                                var edgeX = side < 0
                                    ? domain.Left
                                    : domain.Right;
                                var (rvx, rvy, rdx,
                                    rdy, hold, runDir) =
                                    PetEdgeRoll.Resolve(
                                        outcome, side,
                                        _cx, _cy, _vx,
                                        _vy, edgeX, size,
                                        domain.Top,
                                        domain.Bottom,
                                        _rng
                                            .NextDouble());
                                _vx = rvx; _vy = rvy;
                                _edgeOverrideX = rdx;
                                _edgeOverrideY = rdy;
                                _edgeRunDir = runDir;
                                _edgeOverrideUntil =
                                    now + TimeSpan
                                        .FromSeconds(
                                            hold);
                                desiredX = rdx;
                                desiredY = rdy;
                                // wall leg resolved as
                                // wall, not climb/flip:
                                // plan advances
                                if (zoomiesActive)
                                    _zoomiesRun!
                                        .Wrapped();
                            }
                        }
                    }
                }
            }
            var (nx, ny, nvx, nvy) =
                PetLocomotion.Step(
                _cx - wa.Left, _cy - wa.Top, _vx, _vy,
                desiredX - wa.Left, desiredY - wa.Top,
                cap, dtFrames);
            // zoomies clamp to the desktop union
            // (legs cross monitors), everything
            // else to the current work area.
            // wrap on: x canonicalizes toroidally
            // instead of clamping (momentum kept,
            // primary window may sit partially
            // offscreen while straddling -- the
            // scoped exception); y clamps as before
            // (horizontal axis only). corners:
            // horizontal resolution owns x, y clamp
            // still applies.
            var clampL = wa.Left + size / 2 + 2;
            var clampR = wa.Right - size / 2 - 2;
            var clampT = wa.Top + size / 2 + 2;
            var clampB = wa.Bottom - size / 2 - 2;
            if (_stack.Acts.Any(a =>
                    PetContact.IsContact(
                        a.Behavior.Kind)))
            {
                // contact centre sits a body-margin
                // from the edge, field margin
                // offscreen (dec 29 floor-toy fix);
                // the generic window-half clamp
                // would undo ContactCentre here
                var m = size / PetForms.FieldSpan *
                    0.05;
                clampL = wa.Left + m;
                clampR = wa.Right - m;
                clampT = wa.Top + m;
                clampB = wa.Bottom - m;
            }
            if (zoomiesActive)
            {
                clampL = _zoomiesRun!.Plan.Left;
                clampR = _zoomiesRun.Plan.Right;
                clampT = _zoomiesRun.Plan.Top;
                clampB = _zoomiesRun.Plan.Bottom;
            }
            var rawX = nx + wa.Left;
            if (WrapOn)
            {
                _cx = PetWrapMath.Canonical(rawX,
                    domain.Left, domain.Width);
                if (Math.Abs(_cx - rawX) >
                        domain.Width / 2)
                {
                    // crossing completed: heading/
                    // velocity/gait ride through
                    if (wrapAct)
                        _wrapActCrossed = true;
                    if (zoomiesActive)
                        _zoomiesRun!.Wrapped();
                    _edgeOverrideUntil =
                        DateTime.MinValue;
                    _edgeSide = 0;
                    DebugLog("wrap crossing -> x=" +
                        (int)_cx);
                }
            }
            else
                _cx = PetMath.Clamp(rawX,
                    clampL, clampR);
            _cy = PetMath.Clamp(ny + wa.Top,
                clampT, clampB);
            _vx = nvx; _vy = nvy;
            SyncWindowPos();
        }

        // movement components (oz dec 19 16:35
        // cst): acts declare a component in the
        // registry (arc-cursor, pounce-cursor,
        // approach-retreat, dart, approach-toy,
        // stay...); core PetMovement owns the
        // geometry, the shell feeds live points,
        // clamps to the work area, runs the spring.
        // poke sparkle at the cursor is visual only
        // -- oz's actual cursor is never moved.
        // zoomies end: settle, or loaf chance
        // (oz dec 20 18:18 "ends settle/loaf
        // chance"). loaf respects the editor
        // (StartAct non-manual gate) and only
        // lands on an empty stage.
        private void EndZoomies()
        {
            _zoomiesRun = null;
            _orbitEpoch++;
            _stack.Remove("cat-zoomies");
            _vx *= 0.25; _vy *= 0.25;
            if (_stack.Count == 0 &&
                !_settings.ReducedMotion &&
                _rng.NextDouble() < 0.45)
                StartAct(PetBehaviors.ById(
                    "cat-loaf"));
        }

        private bool MovementTarget(DateTime now,
            double mx, double my, Rect wa, double size,
            out double desiredX, out double desiredY,
            out double speed)
        {
            desiredX = _cx;
            desiredY = _cy;
            speed = _settings.ChaseSpeed;
            var inst = _stack.Acts.LastOrDefault(a =>
                a.Behavior.Movement !=
                    PetMovement.Stay ||
                a.Behavior.Kind.StartsWith("cat-"));
            if (inst == null) return false;
            var p = inst.Progress(DateTimeOffset
                .UtcNow.ToUnixTimeMilliseconds());
            // wrap on: movement targets clamp to
            // the domain union (cursor/toy may be
            // on another monitor or across the wall)
            var dom = WrapOn
                ? DomainBounds() : wa;
            double ClampX(double x) => PetMath.Clamp(x,
                dom.Left + size / 2 + 2,
                dom.Right - size / 2 - 2);
            double ClampY(double y) => PetMath.Clamp(y,
                wa.Top + size / 2 + 2,
                wa.Bottom - size / 2 - 2);
            if (inst.Behavior.Kind == "cat-wrap")
            {
                // performed bit: deliberate step off
                // through the nearest edge and back
                // in the other side, invocable away
                // from edges. desired sits beyond
                // the edge (not unwrapped -- the
                // crossing is the act); after the
                // canonical crossing he continues
                // inward until the act clock ends.
                if (_wrapActCrossed)
                {
                    desiredX = _cx +
                        _wrapActDir * size * 1.4;
                    desiredY = _cy;
                }
                else
                {
                    desiredX = _wrapActDir > 0
                        ? dom.Right + size * 0.75
                        : dom.Left - size * 0.75;
                    desiredY = _cy;
                }
                speed = Math.Max(speed, 200);
                return true;
            }
            if (inst.Behavior.Kind == "cat-zoomies" &&
                _zoomiesRun != null)
            {
                // planned legs: desired overshoots
                // turn points, wall points enter
                // climb/flip; gait heading follows
                // translation through the legs
                var (zx, zy) = _zoomiesRun.Desired(
                    _cx, _cy, _frameDtSec);
                desiredX = zx;
                desiredY = zy;
                speed = Math.Max(speed, 200);
                return true;
            }
            // slice 6 part 2 movement: anchors +
            // targets captured at StartAct; live
            // cursor/toy where the act tracks them.
            // wrap unwraps desired in MoveStep, so
            // pounce/bonk/follow cut through the
            // wall on the shortest toroidal path.
            if (inst.Behavior.Kind is "cat-pounce"
                    or "cat-bonk")
            {
                var tx = _s6TargetKind == "toy"
                    ? _toy.X : _s6TargetKind ==
                        "cursor" ? mx : _s6TargetX;
                var ty = _s6TargetKind == "toy"
                    ? _toy.Y : _s6TargetKind ==
                        "cursor" ? my : _s6TargetY;
                if (_s6Missed &&
                    inst.Behavior.Kind ==
                        "cat-pounce")
                {
                    tx = _s6TargetX;
                    ty = _s6TargetY;
                }
                if (inst.Behavior.Kind ==
                        "cat-pounce")
                {
                    // stalk/crouch hold at paw's
                    // length short of target, launch
                    // commits to the landing point
                    var phase = PetPounce.Phase(p);
                    if (phase is "stalk" or
                            "crouch")
                    {
                        var dx = _cx - tx;
                        var dy = _cy - ty;
                        var len = Math.Max(1,
                            Math.Sqrt(dx * dx +
                                dy * dy));
                        var hold = size * 0.85;
                        desiredX = tx +
                            dx / len * hold;
                        desiredY = ty +
                            dy / len * hold;
                        speed = Math.Max(speed, 120);
                    }
                    else
                    {
                        desiredX = tx;
                        desiredY = ty;
                        speed = Math.Max(speed, 230);
                    }
                }
                else
                {
                    // bonk: approach to head range
                    var dx = _cx - tx;
                    var dy = _cy - ty;
                    var len = Math.Max(1,
                        Math.Sqrt(dx * dx + dy * dy));
                    var hold = size * 0.42;
                    desiredX = tx + dx / len * hold;
                    desiredY = ty + dy / len * hold;
                    speed = Math.Max(speed, 170);
                }
                desiredX = ClampX(desiredX);
                desiredY = ClampY(desiredY);
                return true;
            }
            if (inst.Behavior.Kind ==
                    "cat-hide-peek")
            {
                // travel to the hiding edge; the
                // compose offset tucks him behind
                // the edge line (peek fraction)
                desiredX = _hideEdge switch
                {
                    "left" => dom.Left +
                        size / 2 + 2,
                    "right" => dom.Right -
                        size / 2 - 2,
                    _ => _s6AnchorX,
                };
                desiredY = _hideEdge switch
                {
                    "top" => wa.Top + size / 2 + 2,
                    "bottom" => wa.Bottom -
                        size / 2 - 2,
                    _ => _s6AnchorY,
                };
                speed = Math.Max(speed, 150);
                return true;
            }
            if (inst.Behavior.Kind == "cat-mirror")
            {
                var (mtx, mty) = PetMirror.Target(
                    _s6AnchorX, _s6AnchorY,
                    _mirrorCursorX, _mirrorCursorY,
                    mx, my,
                    inst.ParamText("flip", "none"));
                var nowMsM = DateTimeOffset.UtcNow
                    .ToUnixTimeMilliseconds();
                var dtM = Math.Max(0,
                    (nowMsM - _mirrorLastMs) / 1000.0);
                _mirrorLastMs = nowMsM;
                var alpha = PetMirror.LagAlpha(
                    inst.Param("lag", 350), dtM);
                _mirrorSmoothX +=
                    (mtx - _mirrorSmoothX) * alpha;
                _mirrorSmoothY +=
                    (mty - _mirrorSmoothY) * alpha;
                desiredX = ClampX(_mirrorSmoothX);
                desiredY = ClampY(_mirrorSmoothY);
                speed = Math.Max(speed, 200);
                return true;
            }
            if (inst.Behavior.Kind ==
                    "cat-chase-tail")
            {
                var body = size /
                    PetForms.FieldSpan;
                var (ctx2, cty2) =
                    PetChaseTail.Point(
                        _s6AnchorX, _s6AnchorY, body,
                        inst.Param("radius", 80),
                        inst.Param("speed", 110), p);
                desiredX = ClampX(ctx2);
                desiredY = ClampY(cty2);
                speed = Math.Max(speed, 210);
                return true;
            }
            if (inst.Behavior.Kind == "loop" &&
                inst.ParamText("center", "self") !=
                    "self")
            {
                // orbit center param: travel to the
                // center, compose offset orbits it
                var toToy = inst.ParamText(
                    "center", "self") == "toy";
                desiredX = ClampX(toToy
                    ? _toy.X : mx);
                desiredY = ClampY(toToy
                    ? _toy.Y : my);
                speed = Math.Max(speed, 170);
                return true;
            }
            if (inst.Behavior.Movement ==
                    PetMovement.Dart &&
                now >= _zoomUntil)
            {
                // dart targets re-roll on a short
                // clock; component geometry is the
                // dash itself
                _zoomUntil = now +
                    TimeSpan.FromMilliseconds(450);
                _zoomX = ClampX(_cx +
                    (_rng.NextDouble() - 0.5) * 800);
                _zoomY = ClampY(_cy +
                    (_rng.NextDouble() - 0.5) * 500);
            }
            var r = PetMovement.Evaluate(
                inst.Behavior.Movement, p,
                new PetMovement.Context
                {
                    PetX = _cx, PetY = _cy,
                    CursorX = mx, CursorY = my,
                    ToyX = _toy.X, ToyY = _toy.Y,
                    HomeX = _homeX, HomeY = _homeY,
                    DartX = _zoomX, DartY = _zoomY,
                    Size = size,
                });
            desiredX = ClampX(r.X);
            desiredY = ClampY(r.Y);
            speed = Math.Max(speed, r.MinSpeed);
            if (inst.Behavior.Kind == "chase")
            {
                // follow params (slice 6 part 2):
                // distance scales kept distance
                // from cursor, spring scales how
                // tight the follow tracks (lag)
                var distScale = inst.Param(
                    "distance", 100) / 100;
                desiredX = ClampX(mx +
                    (desiredX - mx) * distScale);
                desiredY = ClampY(my +
                    (desiredY - my) * distScale);
                speed = Math.Max(60, speed *
                    inst.Param("spring", 100) / 100);
            }
            if (PetContact.IsContact(
                    inst.Behavior.Kind))
            {
                var (tx, ty) = ContactTarget(
                    inst.Behavior.Kind, mx, my);
                if (WrapOn)
                    tx = PetWrapMath.UnwrapNear(tx,
                        _cx, dom.Width);
                var body = size /
                    PetForms.FieldSpan;
                var facing = tx >= _cx ? 1 : -1;
                // body-margin clamp (dec 29): the
                // window-half clamp held the centre
                // out of paw range of a floor toy
                var (cdx, cdy) = ContactCentre(
                    inst.Behavior.Kind, tx, ty,
                    body, facing);
                desiredX = cdx;
                desiredY = cdy;
                speed = Math.Max(speed, 170);
            }
            if (inst.Behavior.Kind == "cat-poke")
            {
                var tap = (int)(p * 3);
                if (tap != _catPokeTap && p > 0.15)
                {
                    _catPokeTap = tap;
                    SpawnImpactSparkle(mx, my);
                }
            }
            return true;
        }

        private (double X, double Y) ChaseTarget(
            double mx, double my, Rect wa, double size)
        {
            // wrap on: chase geometry in domain
            // coords, so a cursor across the wall
            // (or on another monitor) is a real
            // target; MoveStep unwraps it nearest
            var view = WrapOn
                ? DomainBounds() : wa;
            var (x, y) = PetMotion.ChaseDesired(
                mx - view.Left, my - view.Top,
                view.Width, view.Height, size);
            return (x + view.Left, y + view.Top);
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
            else if (decision == "play" &&
                     _stack.Count < _settings.ActStackCap)
            {
                // web wanderPlay: outclick pool +
                // explode-idle force-included at its low
                // weight, explode-teleport excluded;
                // autonomous = minClicks ignored (oz).
                // toy-carry force-included too: wander
                // skips the idle check, so this is its
                // sampled entry while roaming
                var act = Sample("outclick",
                    alsoInclude: new[]
                        { "explode-idle", "toy-carry" },
                    extraDisabled: new[]
                        { "explode-teleport" });
                if (act != null) StartAct(act);
            }
        }

        // fullscreen tracking is shell-owned (tier 2):
        // the shell probe calls this on change; the pet
        // only reacts. hide_on_fullscreen off = ignore.
        private void OnFullscreenChanged(bool fullscreen)
        {
            if (_closed) return;
            _fullscreenNow = fullscreen;
            if (fullscreen) EndPerch("fullscreen");
            if (fullscreen && _keyboard.Active)
            {
                _keyboard.Reset();
                DebugLog("keyboard transform off " +
                    "(fullscreen)");
            }
            if (!_settings.HideOnFullscreen)
            {
                // pet stays out, keyboard still
                // auto-offs: unsubscribe while a
                // fullscreen app owns the screen
                SyncKeyboardSubscription();
                return;
            }
            if (fullscreen && !_hiddenForFullscreen)
            {
                _chain?.Cancel("fullscreen",
                    immediate: true);
                _hiddenForFullscreen = true;
                SyncKeyboardSubscription();
                Hide();
                _toyWindow?.Hide();
                _particles?.Hide();
                _mirror?.Hide();
                _toyMirror?.Hide();
            }
            else if (!fullscreen && _hiddenForFullscreen)
            {
                _hiddenForFullscreen = false;
                if (_settings.Enabled)
                {
                    Show();
                    SyncToyWindow();
                    SyncKeyboardSubscription();
                    SyncParticleWindow();
                }
            }
            else
            {
                SyncKeyboardSubscription();
            }
        }

        // ---- slow tick: idle acts, battery

        private void WakeFromLoaf()
        {
            _stack.Remove("cat-loaf");
            _stack.Remove("cat-sleep-curl");
            _lastInteract = DateTime.UtcNow;
        }

        // cursor-reactive bat (oz dec 27 slice 1):
        // cursor near + moving = bat chance
        // outside the idle pool, so it fires in
        // follow/wander too. gate logic pure in
        // core PetCursorBat; shell supplies live
        // state. window-hidden covers overlay-
        // summon hide when that seam lands.
        private void CursorReactiveBatTick()
        {
            // checked on the frame loop at 100ms
            // cadence (was 1s SlowTick: near+moving
            // had to coincide with that one instant,
            // a big reason batting read invisible)
            var nowCheckMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            if (nowCheckMs - _lastReactiveCheckMs <
                    100)
                return;
            _lastReactiveCheckMs = nowCheckMs;
            var act = PetBehaviors.ById(
                "cat-bat-cursor");
            if (act == null) return;
            var (mx, my) = CursorDips();
            var dist = Math.Sqrt(
                (mx - _cx) * (mx - _cx) +
                (my - _cy) * (my - _cy));
            var speed = Math.Sqrt(
                _cursorVx * _cursorVx +
                _cursorVy * _cursorVy);
            var nowMs = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            var decide = PetCursorBat.Decide(
                new PetCursorBatContext
                {
                    Enabled = _settings.Enabled &&
                        _behaviorOverrides
                            .IsEnabled(act.Id) &&
                        EditorWeight(act.Id) > 0,
                    ReducedMotion =
                        _settings.ReducedMotion,
                    MouseButtonDown =
                        (GetAsyncKeyState(0x01) &
                            0x8000) != 0 ||
                        (GetAsyncKeyState(0x02) &
                            0x8000) != 0 ||
                        (GetAsyncKeyState(0x04) &
                            0x8000) != 0,
                    CeremonyActive =
                        _host.CeremonyActive,
                    FullscreenHidden =
                        _hiddenForFullscreen ||
                        _fullscreenNow,
                    WindowHidden = !IsVisible,
                    AlreadyBatting =
                        _stack.HasKind("cat-bat"),
                    ExclusiveRunning =
                        _stack.HasExclusive ||
                        Exploding,
                    CursorDistDip = dist,
                    PetSizeDip = Width,
                    CursorSpeedDipSec = speed,
                    NowMs = nowMs,
                    LastReactiveMs =
                        _lastReactiveBatMs,
                    Roll = _rng.NextDouble(),
                });
            if (!decide) return;
            _lastReactiveBatMs = nowMs;
            StartAct(act);
        }

        private void SlowTick()
        {
            var now = DateTime.UtcNow;
            if (_hiddenForFullscreen) return;
            // render-loop safeguard: if the compositor
            // ever stops raising Rendering while shown
            // (occlusion heuristics), one invalidate a
            // second restarts the vsync loop
            if (_renderingHooked)
                _canvas.InvalidateVisual();
            if (_settings.Battery &&
                (now - _lastBatteryFetch).TotalMinutes >=
                    _settings.BatteryPollMins)
                _ = FetchBatteryAsync(force: false);
            RecoverToyIfLost();
            DebugStateTick(now);
            // auto form: occasional sampled cat
            // stretches (oz dec 19 forms; chance/
            // duration tacitus inference) so cat
            // acts get form-matching sampling boosts
            // and he just is a cat sometimes
            if (_settings.FormPreference == "auto" &&
                now >= _catFormUntil &&
                _formBlend < 0.5 &&
                _rng.NextDouble() < 0.02)
                _catFormUntil = now +
                    TimeSpan.FromSeconds(20 +
                        _rng.NextDouble() * 25);
            // idle loaf escalation + wake (oz dec
            // 20 01:42 cst)
            {
                var (wmx, wmy) = CursorDips();
                var cursorNear = Math.Sqrt(
                    (wmx - _cx) * (wmx - _cx) +
                    (wmy - _cy) * (wmy - _cy)) <
                    Width * 1.2;
                var loafing = _stack.Acts.Any(a =>
                    a.Behavior.Id is "cat-loaf" or
                        "cat-sleep-curl");
                if (loafing && PetIdleLoaf.ShouldWake(
                        cursorNear, false,
                        _keyboard.Active,
                        AudioActive))
                    WakeFromLoaf();
                else if (!loafing && !PerchActive &&
                    !ExamineActive &&
                    _settings.IdleActs &&
                    !_settings.ReducedMotion &&
                    !Exploding &&
                    !_stack.HasExclusive)
                {
                    var idleSecs = (now -
                        _lastInteract).TotalSeconds;
                    var next = PetIdleLoaf.Decide(
                        idleSecs,
                        _settings.LoafAfterSecs,
                        _settings.SleepAfterSecs,
                        false, false);
                    if (next != "")
                        StartAct(PetBehaviors
                            .ById(next));
                }
            }
            AudioVizTick(now);
            PerchRevalidate(now);
            ExamineRevalidate(now);
            if (MaybePerch(now)) return;
            if (MaybeExamine(now)) return;

            if (!_settings.IdleActs ||
                _settings.ReducedMotion || Exploding)
                return;
            // follow/wander: idle pool still rolls
            // at reduced cadence/chance (oz dec 28:
            // batting invisible -- follow/wander
            // excluded idle sampling entirely, so
            // bat-toy/chains could never fire in the
            // modes he actually watches)
            var roaming = _settings.ChaseMode is
                "follow" or "wander";
            // stacked acts: idle may add under the cap
            // instead of waiting for an empty stage;
            // an exclusive act (nap/sleep/melt) owns
            // the body -- sampling into it only
            // wastes the roll (Add refuses)
            if (_stack.Count >= _settings.ActStackCap ||
                _stack.HasExclusive)
                return;
            if ((now - _lastIdleCheck).TotalSeconds <
                    (roaming ? 6 : 4))
                return;
            _lastIdleCheck = now;
            if ((now - _lastInteract).TotalSeconds < 20)
                return;
            var chance = PetMotion.IdleChance(_batt,
                _settings.IdleIntensity) *
                (roaming ? 0.55 : 1.0);
            if (_rng.NextDouble() > chance) return;
            // bat-toy due-ness floor (dec 30): no
            // contact in DueAfterSecs and every
            // gate green => this roll is bat-toy.
            // editor/cooldown still gate: due
            // bounds the gap, never overrides oz.
            var bat = PetBehaviors.ById("bat-toy");
            var batEligible = bat != null &&
                _settings.ToyEnabled &&
                _toy.Visible && !_carry.Active &&
                !_toyChasing && !_toy.Dragging &&
                _behaviorOverrides.IsEnabled(
                    "bat-toy") &&
                EditorWeight("bat-toy") > 0 &&
                !_stack.Acts.Any(a =>
                    a.Behavior.Id == "bat-toy") &&
                (!_lastRun.TryGetValue("bat-toy",
                        out var batLast) ||
                    DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds() -
                        batLast >= bat.CooldownMs);
            if (PetContact.BatDue(
                    (now - _lastBatContactAt)
                        .TotalSeconds, batEligible))
            {
                _batDueForced++;
                // reset the clock at the attempt:
                // a whiff re-dues in another window,
                // not every roll
                _lastBatContactAt = now;
                StartAct(bat);
                return;
            }
            var act = Sample("idle");
            if (act != null) StartAct(act);
        }

        // visualizer-form acts (oz dec 19 16:17
        // cst): while music plays, occasionally
        // morph into a la.playa visualizer glyph
        // field, then re-form. sampled from the
        // audio pool only; editor weights apply.
        private void AudioVizTick(DateTime now)
        {
            if (!AudioActive || Exploding ||
                _stack.HasExclusive) return;
            if (_stack.Acts.Any(a => a.Behavior.Kind
                    .StartsWith("viz-"))) return;
            if ((now - _lastAudioCheck)
                    .TotalSeconds < 10) return;
            _lastAudioCheck = now;
            if (_rng.NextDouble() > 0.3) return;
            var act = Sample("audio");
            if (act != null) StartAct(act);
        }

        // debug attrs (slice 2): pet state lines only
        // behind [ui] show_debug, hidden by default.
        // act/mode/battery params/particle counts/toy
        // state; foreground titles are never read, so
        // they can never be logged.
        private void DebugLog(string message)
        {
            if (!ShowDebug) return;
            _host.Log("pet " + message);
        }

        private void DebugStateTick(DateTime now)
        {
            if (!ShowDebug) return;
            if ((now - _lastDebugLog).TotalSeconds < 5)
                return;
            _lastDebugLog = now;
            var acts = string.Join("+",
                System.Linq.Enumerable.Select(
                    _stack.Acts, a => a.Behavior.Id));
            DebugLog("state mode=" +
                _settings.ChaseMode + " floating=" +
                _floating + " acts=[" + acts + "]" +
                " mood=" + _batt.Mood +
                " energy=" + _batt.Energy.ToString(
                    "0.00",
                    CultureInfo.InvariantCulture) +
                " pace=" + _batt.Pace.ToString("0.00",
                    CultureInfo.InvariantCulture) +
                " droop=" + _batt.Droop.ToString(
                    "0.00",
                    CultureInfo.InvariantCulture) +
                // keyboard phase only, never key data
                " keyboard=" + _keyboard.Phase +
                " " + PetPerch.DescribeForAudit(
                    _perchConfig.Mode, _perchState,
                    _perch?.Segment.Kind,
                    _perchCandidateCount,
                    _perchProbeMs, _perchProbeNodes) +
                " " + PetExamine.DescribeForAudit(
                    _perchConfig.Mode, _examineState,
                    _examine?.Segment.Kind,
                    ExamineActive
                        ? _examinePhase : null,
                    _examineCandidateCount,
                    _perchProbeMs, _perchProbeNodes) +
                " bat[s=" + _batSampled + " c=" +
                _batContacts + " w=" + _batWhiffs +
                " due=" + _batDueForced + "]" +
                " trail=" + _trail.Count +
                " sparkles=" + _sparkles.Count +
                " explode=" + (_explode?.Count ?? 0) +
                " toy=" + (_toy.Visible
                    ? (_toy.Dragging ? "drag"
                        : _carry.Carrying
                            ? "carry:" + _carry.Outcome
                        : _carry.Seeking ? "seek"
                        : _toy.Moving ? "moving"
                        : "rest") +
                      (_toyChasing ? "+chased" : "") +
                      (_catchArmed
                          ? "+catch:" + _catchVerdict
                          : "") +
                      " scale=" + _toyScale.Scale(
                          _settings.ToyShrinkFloorPct)
                          .ToString("0.00",
                              CultureInfo
                                  .InvariantCulture)
                    : "hidden"));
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
                var json = await _http.GetStringAsync(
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
                _host.Log(
                    "pet battery fetch failed: " +
                    ex.Message);
            }
            finally { _batteryFetching = false; }
        }

        // ---- glyph trail ----

        // walking: glyphs puff from paw contact points
        // timed to gait footfalls, small settle under
        // gravity (oz dec 20 21:04 cst -- rear jetstream
        // while walking "looks pooping glyphs"). jet
        // acts (dart movement: comet, cat-zoomies) keep
        // the slice-2 jetstream: fast movement sheds
        // glyphs opposite travel, gravity + bounce (web
        // emissionFrame). density + speed-threshold
        // settings live-wired; caps: particle_cap
        // particles, 80/s jet rate, adaptive shedding in
        // core EmissionRate. reduced motion = off.
        // glyph = current palette glyphs.
        private void StepTrail(double dtSec, double dtMs)
        {
            var wa = WorkArea();
            var view = new PetRect(wa.Left, wa.Top,
                wa.Width, wa.Height);
            if (_floating && !Exploding &&
                !_settings.ReducedMotion &&
                _settings.GlyphEmission > 0)
            {
                var speed = Math.Sqrt(_vx * _vx +
                    _vy * _vy); // dip/frame at 60fps
                // pounce/bonk contact (slice 6 part 2):
            // impulse/sparkle lands when the body/
            // head actually reaches the target in
            // the commit window, never on a timer.
            // toy target shoves the toy (depth plane
            // whiffs past like bat), cursor target
            // sparkles only -- oz's cursor is never
            // moved. miss rolled at start lands
            // beside it and reads as a miss.
            {
                var s6Inst = _stack.ByKind(
                        "cat-pounce") ??
                    _stack.ByKind("cat-bonk");
                if (s6Inst == null)
                {
                    _s6ContactStart = -1;
                }
                else
                {
                    if (_s6ContactStart !=
                        s6Inst.StartMs)
                    {
                        _s6ContactStart =
                            s6Inst.StartMs;
                        _s6ContactDone = false;
                    }
                    var nowMs6 = DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds();
                    var prog6 = s6Inst.Progress(
                        nowMs6);
                    var isPounce = s6Inst.Behavior
                        .Kind == "cat-pounce";
                    var inWindow = isPounce
                        ? prog6 is >= 0.7 and <= 0.95
                        : prog6 is >= PetBonk.DipStart
                            and <= PetBonk.DipEnd;
                    if (!_s6ContactDone && inWindow &&
                        !_settings.ReducedMotion &&
                        !_toy.Dragging &&
                        !_carry.Carrying)
                    {
                        var bodyDip6 = Width /
                            PetForms.FieldSpan;
                        var (cmx6, cmy6) =
                            CursorDips();
                        var tx6 = _s6TargetKind ==
                                "toy" ? _toy.X
                            : _s6TargetKind ==
                                "cursor" ? cmx6
                            : _s6TargetX;
                        var ty6 = _s6TargetKind ==
                                "toy" ? _toy.Y
                            : _s6TargetKind ==
                                "cursor" ? cmy6
                            : _s6TargetY;
                        if (WrapOn)
                            tx6 = PetWrapMath
                                .UnwrapNear(tx6, _cx,
                                    DomainBounds()
                                        .Width);
                        var facing6 = tx6 >= _cx
                            ? 1 : -1;
                        double? quality6;
                        if (isPounce)
                        {
                            var d6 = Math.Sqrt(
                                Math.Pow(_cx - tx6, 2) +
                                Math.Pow(_cy - ty6, 2));
                            var reach6 = bodyDip6 *
                                0.55 +
                                (_s6TargetKind == "toy"
                                    ? _toy.Radius : 12);
                            quality6 = d6 <= reach6
                                ? PetMath.Clamp01(
                                    1 - d6 / reach6)
                                : null;
                        }
                        else
                        {
                            var (hx6, hy6) =
                                PetBonk.HeadAt(_cx,
                                    _cy, bodyDip6,
                                    facing6, prog6);
                            quality6 = PetBonk
                                .ContactQuality(hx6,
                                    hy6, tx6, ty6,
                                    _s6TargetKind ==
                                        "toy"
                                        ? _toy.Radius
                                        : 12,
                                    bodyDip6);
                        }
                        if (quality6 != null &&
                            _s6TargetKind == "toy" &&
                            DepthOn)
                        {
                            var plane6 = PetDepth
                                .PlaneQuality(_z,
                                    _toy.Z);
                            quality6 = plane6 <= 0
                                ? null
                                : quality6.Value *
                                    (0.4 + 0.6 *
                                        plane6);
                        }
                        if (quality6 != null)
                        {
                            _s6ContactDone = true;
                            if (_s6TargetKind == "toy" &&
                                _toy.Visible)
                            {
                                var strength6 =
                                    isPounce ? 70
                                    : s6Inst.Param(
                                        "strength", 55);
                                var (ivx, ivy) =
                                    PetBonk.Impulse(
                                        strength6,
                                        facing6,
                                        quality6.Value);
                                _toy.Vx = ivx;
                                _toy.Vy = ivy;
                                _toy.Vz = DepthOn
                                    ? PetDepth
                                        .ImpulseVz(
                                            strength6,
                                            -20,
                                            quality6
                                                .Value)
                                    : 0;
                                _toyScale.Use();
                            }
                            SpawnImpactSparkle(
                                _s6TargetKind == "toy"
                                    ? _toy.X : tx6,
                                _s6TargetKind == "toy"
                                    ? _toy.Y : ty6);
                            DebugLog(s6Inst.Behavior
                                .Id + " contact q=" +
                                quality6.Value
                                    .ToString("0.00") +
                                " target=" +
                                _s6TargetKind);
                        }
                    }
                    if (!_s6ContactDone &&
                        prog6 > (isPounce
                            ? 0.95 : PetBonk.DipEnd))
                    {
                        _s6ContactDone = true;
                        DebugLog(s6Inst.Behavior.Id +
                            (_s6Missed
                                ? " miss (rolled)"
                                : " whiff") +
                            " target=" +
                            _s6TargetKind);
                    }
                }
            }
            var ramp = PetTheme.Ramp(_settings, _settings.ThemeId)
                    .Replace(" ", "");
                if (ramp.Length == 0) ramp = "*#@";
                // pane probe (EnumWindows + dwm per
                // window) only when glyphs will
                // spawn or step against panes: the
                // 600ms-throttled probe landing on an
                // idle/movement-start frame was a
                // periodic ui hitch (oz dec 30 walk
                // stutter)
                var panes = _trail.Count > 0 ||
                        _loco.Moving
                    ? SamplePanes()
                    : new List<PhysicsRect>();
                // comet only: zoomies sheds at
                // footfalls (oz dec 30, see
                // PetStepTrail.IsJetKind)
                var jetAct = _stack.Acts.Any(a =>
                    PetStepTrail.IsJetKind(
                        a.Behavior.Kind));
                var mode = PetStepTrail.ModeFor(jetAct,
                    _loco.Moving && _standBlend > 0.5);
                if (mode == PetStepTrail.Mode.StepPuffs &&
                    // world-speed threshold (dec 31
                    // z audit): screen speed carries
                    // the z coupling, fixed dip/s
                    // threshold silenced far-z puffs
                    PetStepTrail.ThresholdMet(
                        _loco.SpeedDipSec,
                        _settings
                            .GlyphEmissionThreshold,
                        DepthScale))
                {
                    // one puff per footfall crossed since
                    // last frame, backdated to where the
                    // paw landed inside the interval
                    // (centre+heading interpolated by
                    // footfall fraction; dec 28 desync:
                    // spawning at the current centre put
                    // puffs a frame of travel ahead of
                    // the step, hitch stacks on one spot)
                    var puffs = PetStepTrail
                        .PuffsPerStep(
                            _settings.GlyphEmission);
                    // prev centre unwrapped nearest:
                    // footfall interpolation crosses
                    // the edge continuously, spawn
                    // canonicalizes to the copy that
                    // is on screen (slice 3)
                    var prevCx = _trailPrevValid
                        ? (WrapOn
                            ? PetWrapMath.UnwrapNear(
                                _trailPrevCx, _cx,
                                DomainBounds()
                                    .Width)
                            : _trailPrevCx)
                        : _cx;
                    // render centre, horizon offset
                    // included (dec 29: puffs from
                    // the wrong place at z -- spawn
                    // used locomotion _cy while the
                    // body renders horizon-shifted)
                    var renderCy = _cy + (DepthOn
                        ? PetDepth.HorizonOffset(_z,
                            DomainBounds().Height,
                            _settings.DepthIntensity)
                        : 0);
                    var prevCy = _trailPrevValid
                        ? _trailPrevCy : renderCy;
                    var prevHeading = _trailPrevValid
                        ? _trailPrevHeading : _heading;
                    var prevAmp = _trailPrevValid
                        ? _trailPrevAmplitude
                        : _gaitAmplitude;
                    // rendered act transform, prev ->
                    // current (dec 31 z audit)
                    var xf = _canvas.RenderTransform;
                    var prevWidth = _trailPrevValid
                        ? _trailPrevWidth : Width;
                    var prevOx = _trailPrevValid
                        ? _trailPrevOx : xf.Ox;
                    var prevOy = _trailPrevValid
                        ? _trailPrevOy : xf.Oy;
                    var prevActScale = _trailPrevValid
                        ? _trailPrevActScale : xf.Scale;
                    var prevRot = _trailPrevValid
                        ? _trailPrevRotDeg : xf.RotDeg;
                    foreach (var (leg, fraction) in
                        PetDirectional.FootfallEvents(
                            _trailPrevPhase, _gaitPhase))
                    {
                        if (!PetStepTrail.Spawnable(
                                fraction, dtSec))
                            continue;
                        var amp = prevAmp +
                            (_gaitAmplitude - prevAmp) *
                            fraction;
                        var (px, py, spawnHeading) =
                            PetStepTrail.SpawnPoint(
                                prevCx, prevCy,
                                prevHeading,
                                _cx, renderCy, _heading,
                                leg, fraction, amp,
                                Width,
                                prevWidthDip: prevWidth,
                                prevOffsetX: prevOx,
                                prevOffsetY: prevOy,
                                offsetX: xf.Ox,
                                offsetY: xf.Oy,
                                prevActScale:
                                    prevActScale,
                                actScale: xf.Scale,
                                prevRotDeg: prevRot,
                                rotDeg: xf.RotDeg);
                        if (WrapOn)
                        {
                            var dom =
                                DomainBounds();
                            px = PetWrapMath
                                .Canonical(px,
                                    dom.Left,
                                    dom.Width);
                        }
                        for (var i = 0; i < puffs &&
                             _trail.Count <
                                 _settings.ParticleCap;
                             i++)
                        {
                            var ch = ramp[_rng.Next(
                                ramp.Length)].ToString();
                            _trail.Add(
                                new EmissionParticle
                            {
                                Ch = ch,
                                Block = ch.Length == 1 &&
                                    PetPalettes
                                        .BlockDensity(
                                            ch[0]) != null,
                                X = px + (_rng
                                    .NextDouble() - 0.5) *
                                    Width * 0.03,
                                Y = py + (_rng
                                    .NextDouble() - 0.5) *
                                    Width * 0.02,
                                PassId = PetEmission
                                    .PassPaneAt(panes,
                                        px, py),
                                // small puff/settle:
                                // slight backward drift
                                // + lateral spread, up a
                                // touch, gravity settles.
                                // drift/font/gravity scale
                                // by spawn depth plane
                                // (dec 31 z audit: fixed
                                // dip values made far
                                // poofs huge + long-falling
                                // vs the small far body,
                                // near poofs specks)
                                Z = DepthZ,
                                Gravity = PetStepTrail
                                    .PuffGravity(
                                        DepthScale),
                                Vx = (-Math.Cos(
                                        spawnHeading) *
                                        Math.Min(60,
                                            _loco
                                                .SpeedDipSec /
                                                Math.Max(0.01,
                                                    DepthScale) *
                                                0.12) +
                                    (_rng.NextDouble() -
                                        0.5) * 55) *
                                    DepthScale,
                                Vy = (-25 -
                                    _rng.NextDouble() *
                                    45) * DepthScale,
                                Hue = _rng.NextDouble() *
                                    360,
                                FontPx = PetStepTrail
                                    .PuffFontPx(
                                        _rng.NextDouble(),
                                        DepthScale),
                                Spin = (_rng.NextDouble() -
                                    0.5) * 3,
                                Life = 0.45 +
                                    _rng.NextDouble() *
                                    0.35,
                            });
                        }
                    }
                }
                var rate = mode ==
                        PetStepTrail.Mode.Jetstream
                    ? PetMotion.EmissionRate(speed,
                        _settings.GlyphEmission, dtMs,
                        _settings.GlyphEmissionThreshold)
                    : 0;
                _emissionAcc += rate * dtSec;
                while (_emissionAcc >= 1 &&
                       _trail.Count <
                           _settings.ParticleCap)
                {
                    _emissionAcc -= 1;
                    var ux = speed > 0 ? _vx / speed : 0;
                    var uy = speed > 0 ? _vy / speed : 0;
                    var spread = (_rng.NextDouble() -
                        0.5) * 0.9;
                    var cosS = Math.Cos(spread);
                    var sinS = Math.Sin(spread);
                    // jet velocity opposite travel, ~40%
                    // of his speed (dip/frame -> dip/s)
                    var jet = speed * 60 * (0.30 +
                        _rng.NextDouble() * 0.25);
                    var sx = _cx - ux * Width * 0.30 +
                        (_rng.NextDouble() - 0.5) *
                        Width * 0.22;
                    if (WrapOn)
                    {
                        var dom = DomainBounds();
                        sx = PetWrapMath.Canonical(
                            sx, dom.Left, dom.Width);
                    }
                    var sy = _cy + (DepthOn
                        ? PetDepth.HorizonOffset(_z,
                            DomainBounds().Height,
                            _settings.DepthIntensity)
                        : 0) - uy * Width * 0.30 +
                        (_rng.NextDouble() - 0.5) *
                        Width * 0.22;
                    var ch = ramp[_rng.Next(ramp.Length)]
                        .ToString();
                    _trail.Add(new EmissionParticle
                    {
                        Ch = ch,
                        Block = ch.Length == 1 &&
                            PetPalettes.BlockDensity(
                                ch[0]) != null,
                        X = sx, Y = sy,
                        PassId = PetEmission.PassPaneAt(
                            panes, sx, sy),
                        // jet velocity rides his
                        // z-coupled speed already;
                        // jitter/font/gravity scale
                        // by plane (dec 31 z audit)
                        Z = DepthZ,
                        Gravity = PetStepTrail
                            .PuffGravity(DepthScale),
                        Vx = (-ux * cosS + uy * sinS) *
                                jet +
                            (_rng.NextDouble() - 0.5) *
                                40 * DepthScale,
                        Vy = (-uy * cosS - ux * sinS) *
                                jet +
                            (_rng.NextDouble() - 0.5) *
                                40 * DepthScale,
                        Hue = _rng.NextDouble() * 360,
                        FontPx = PetStepTrail.JetFontPx(
                            _rng.NextDouble(),
                            DepthScale),
                        Spin = (_rng.NextDouble() - 0.5)
                            * 7,
                        Life = 0.65 +
                            _rng.NextDouble() * 0.45,
                    });
                }
                if (_emissionAcc > 2) _emissionAcc = 2;
            }
            _trailPrevPhase = _gaitPhase;
            _trailPrevCx = _cx;
            _trailPrevCy = _cy + (DepthOn
                ? PetDepth.HorizonOffset(_z,
                    DomainBounds().Height,
                    _settings.DepthIntensity) : 0);
            _trailPrevHeading = _heading;
            _trailPrevAmplitude = _gaitAmplitude;
            _trailPrevWidth = Width;
            var snap = _canvas.RenderTransform;
            _trailPrevOx = snap.Ox;
            _trailPrevOy = snap.Oy;
            _trailPrevActScale = snap.Scale;
            _trailPrevRotDeg = snap.RotDeg;
            _trailPrevValid = true;
            if (_trail.Count == 0 && _sparkles.Count == 0)
            {
                // empty = hidden this frame (explode
                // glyphs still count via sync)
                SyncParticleWindow();
                return;
            }
            var rects = _settings.GlyphPhysics == "off"
                ? null : SamplePanes();
            for (var i = _trail.Count - 1; i >= 0; i--)
            {
                var part = _trail[i];
                var alive = PetEmission.Step(part, dtSec,
                    view, rects, _settings.GlyphPhysics);
                // full desktop physics = bounce + impact
                // sparkle (cannot wobble other apps'
                // windows; spec-named divergence)
                if (alive && part.Hit is { } hit &&
                    _settings.GlyphPhysics == "full" &&
                    hit.Impact > 140)
                    SpawnImpactSparkle(hit.X, hit.Y);
                if (!alive) _trail.RemoveAt(i);
            }
            for (var i = _sparkles.Count - 1; i >= 0; i--)
            {
                var part = _sparkles[i];
                if (!PetEmission.Step(part, dtSec, view,
                        null, "off"))
                    _sparkles.RemoveAt(i);
            }
            SyncParticleWindow();
        }

        private void SpawnImpactSparkle(double x,
            double y)
        {
            for (var i = 0; i < 4 &&
                 _sparkles.Count < 60; i++)
            {
                var ang = _rng.NextDouble() *
                    Math.PI * 2;
                var sp = 60 + _rng.NextDouble() * 160;
                _sparkles.Add(new EmissionParticle
                {
                    Ch = i % 2 == 0 ? "*" : "+",
                    X = x, Y = y,
                    Vx = Math.Cos(ang) * sp,
                    Vy = Math.Sin(ang) * sp - 60,
                    Hue = 40 + _rng.NextDouble() * 40,
                    FontPx = 10 + _rng.NextDouble() * 8,
                    Spin = (_rng.NextDouble() - 0.5) * 8,
                    Life = 0.35 + _rng.NextDouble() * 0.3,
                });
            }
        }

        // window-rect panes: visible top-level windows
        // via EnumWindows, rects + hwnd only -- titles
        // are never read or logged (privacy). throttled
        // 600ms, innermost-wins in core, own pet windows
        // excluded. foreground + deck windows are in
        // the set by construction (all visible windows).
        private List<PhysicsRect> SamplePanes(
            bool forGravity = false)
        {
            var now = DateTime.UtcNow;
            if ((now - _panesAt).TotalMilliseconds < 600)
                return _panes;
            _panesAt = now;
            // gravity/soft-settle surfaces are
            // furniture, not glyph decoration: the
            // glyph-physics off switch does not remove
            // window tops from under the cat/toy
            if (_settings.GlyphPhysics == "off" &&
                !forGravity)
            {
                _panes = new List<PhysicsRect>();
                return _panes;
            }
            var own = new HashSet<IntPtr>();
            foreach (Window w in
                     Application.Current.Windows)
            {
                var h = new WindowInteropHelper(w).Handle;
                if (h != IntPtr.Zero) own.Add(h);
            }
            var dpi = VisualTreeHelper.GetDpi(this);
            var found = new List<PhysicsRect>();
            try
            {
                EnumWindows((hwnd, _) =>
                {
                    if (found.Count >= 220) return false;
                    if (own.Contains(hwnd)) return true;
                    if (!IsWindowVisible(hwnd)) return true;
                    if (IsIconic(hwnd)) return true;
                    // cloaked (other virtual desktop /
                    // suspended uwp) = not a pane
                    if (DwmGetWindowAttribute(hwnd, 14,
                            out int cloaked, 4) == 0 &&
                        cloaked != 0) return true;
                    if (!GetWindowRect(hwnd, out var r))
                        return true;
                    var w = (r.Right - r.Left) /
                        dpi.DpiScaleX;
                    var h = (r.Bottom - r.Top) /
                        dpi.DpiScaleY;
                    if (w < 72 || h < 36) return true;
                    found.Add(new PhysicsRect
                    {
                        Id = hwnd.ToInt64(),
                        X = r.Left / dpi.DpiScaleX,
                        Y = r.Top / dpi.DpiScaleY,
                        W = w, H = h,
                    });
                    return true;
                }, IntPtr.Zero);
            }
            catch { /* panes are decoration; no panes
                       on probe failure, trail still
                       bounces off the work area */ }
            _panes = PetEmission.SelectRects(found, 64);
            return _panes;
        }

        private delegate bool EnumWindowsProc(
            IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool EnumWindows(
            EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(
            IntPtr hWnd);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(
            IntPtr hWnd);
        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(
            IntPtr hWnd, int attr, out int value,
            int size);

        // ---- toy (slice 2 + oz dec 19 chase) ----

        // visibility design: toy present whenever the
        // pet is out and toy_enabled -- larger than web
        // (toy_size_px, default 56), ring + idle
        // sparkle so it never gets lost; rests where it
        // lands; pet.toy recall brings it beside the
        // pet; leaving the work area (monitor change)
        // auto-recovers beside the pet. web has no toy
        // toggle; toy_enabled is the desktop one.
        // follow-up (oz dec 19 14:26 cst): he can pick
        // it up and carry it (sampled toy-carry act or
        // after a catch), dropping near the mouse / at
        // home / mid-wander; user grab wins instantly;
        // unused it shrinks to the config floor and
        // expands on any use (core PetToyCarry.cs).
        private void SyncToyWindow()
        {
            var want = _settings.Enabled &&
                _settings.ToyEnabled && IsVisible &&
                !_hiddenForFullscreen;
            _toy.Visible = want;
            _toy.Radius = EffectiveToySizePx / 2;
            if (!want)
            {
                _toyWindow?.Hide();
                _toyMirror?.Hide();
                _toyChasing = false;
                DisarmCatch();
                // disabled ends a carry; fullscreen hide
                // only pauses it (frame timers stop)
                if (!_settings.Enabled ||
                    !_settings.ToyEnabled)
                    _carry.Release();
                return;
            }
            if (!_toyPlaced)
            {
                var wa = WorkArea();
                _toy.X = PetMath.Clamp(
                    _homeX - Width * 0.9,
                    wa.Left + _toy.Radius,
                    wa.Right - _toy.Radius);
                _toy.Y = wa.Bottom - _toy.Radius;
                _toyPlaced = true;
            }
            if (_toyWindow == null)
            {
                _toyWindow = new PetToyWindow();
                _toyWindow.RightClicked += () =>
                    ShowContextMenu(_toyWindow);
                _toyHandle = _host.RegisterWindow(
                    _toyWindow,
                    new ModuleWindowDescriptor
                    {
                        Key = "pet-toy",
                        Title = "la.pet toy",
                        DefaultPinned = true,
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
                _toyWindow.Closed += (_, _) =>
                {
                    _toyWindow = null;
                    _toyHandle?.Dispose();
                    _toyHandle = null;
                };
                _toyWindow.DragStarted += () =>
                {
                    // user wins: grabbing the toy out of
                    // his mouth releases the carry/seek
                    // immediately, no tug-of-war
                    _carry.Release();
                    DisarmCatch();
                    _toyScale.Use();
                    // user wins: toy grab cancels a
                    // chain immediately (slice 2)
                    _chain?.Cancel("toy-grab",
                        immediate: true);
                    _toy.Dragging = true;
                    _toy.Vx = _toy.Vy = 0;
                    _lastInteract = DateTime.UtcNow;
                };
                _toyWindow.Thrown += OnToyThrown;
            }
            _toyWindow.Place(_toy.X, ToyRenderY,
                EffectiveToySizePx);
            if (!_toyWindow.IsVisible) _toyWindow.Show();
            _toyWindow.Canvas.InvalidateVisual();
        }

        private double EditorWeight(string id) =>
            !_behaviorOverrides.IsEnabled(id) ? 0
            : _settings.ActionWeights.TryGetValue(id,
                out var w) ? w : 100;

        private void DisarmCatch()
        {
            _catchArmed = false;
            _catchVerdict = PetToyCatchVerdict.None;
        }

        public void RecallToy()
        {
            if (!_settings.ToyEnabled) return;
            // explicit recall wins over a carry/seek and
            // counts as use: it expands back to full
            _carry.Release();
            _toyAnchor.Clear();
            DisarmCatch();
            _toyScale.Use();
            _toy.Radius = EffectiveToySizePx / 2;
            var wa = WorkArea();
            _toy.X = PetMath.Clamp(
                _cx + Width * 0.85,
                wa.Left + _toy.Radius,
                wa.Right - _toy.Radius);
            _toy.Y = PetMath.Clamp(_cy + Width * 0.3,
                wa.Top + _toy.Radius,
                wa.Bottom - _toy.Radius);
            _toy.Vx = _toy.Vy = 0;
            _toyPlaced = true;
            _toy.Visible = true;
            SyncToyWindow();
            SpawnImpactSparkle(_toy.X, _toy.Y);
            DebugLog("toy recalled");
        }

        private void RecoverToyIfLost()
        {
            if (!_toy.Visible || _toy.Dragging) return;
            // lost = outside the wrap domain (toy
            // resting across the wall / on another
            // monitor is not lost, slice 3)
            var wa = ToyWrapOn
                ? DomainBounds() : WorkArea();
            if (_toy.X < wa.Left - 40 ||
                _toy.X > wa.Right + 40 ||
                _toy.Y < wa.Top - 40 ||
                _toy.Y > wa.Bottom + 40)
                RecallToy();
        }

        private void OnToyThrown(double vx, double vy,
            double moved)
        {
            _toy.Dragging = false;
            _toyAnchor.Clear();
            _toyScale.Use();
            _lastInteract = DateTime.UtcNow;
            if (_toyWindow != null)
            {
                _toy.X = _toyWindow.Left +
                    _toyWindow.Width / 2;
                _toy.Y = _toyWindow.Top +
                    _toyWindow.Height / 2;
            }
            if (_settings.ReducedMotion)
            {
                // drag still places it; no throw motion
                _toy.Vx = _toy.Vy = 0;
                SyncToyWindow();
                return;
            }
            _toy.Vx = vx;
            _toy.Vy = vy;
            // mid-flight catch (oz dec 19 14:44 cst):
            // arm on every real throw; the verdict
            // rolls in StepToy at the first trajectory
            // read that crosses him, so a throw aimed
            // elsewhere never rolls it. editor 0 /
            // exclusive / reduced motion never arm.
            var speed = Math.Sqrt(vx * vx + vy * vy);
            if (speed > 260 && moved > 24 &&
                PetToyCatch.Eligible(
                    _settings.ToyEnabled,
                    _toy.Dragging, _carry.Carrying,
                    _stack.HasExclusive || Exploding,
                    _settings.ReducedMotion,
                    EditorWeight("toy-catch")))
            {
                _catchArmed = true;
                _catchVerdict =
                    PetToyCatchVerdict.None;
                _catchArmUntil = DateTime.UtcNow +
                    TimeSpan.FromSeconds(3);
            }
            // thrown toy: pet may choose to chase it
            // (oz dec 19), probability knob +
            // battery tilt, never always
            var thrown = Math.Sqrt(vx * vx + vy * vy) >
                260 && moved > 24;
            if (thrown && _rng.NextDouble() <
                PetToy.ChaseChance(
                    _settings.ToyChaseProbability,
                    _batt))
            {
                _toyChasing = true;
                _toyChaseUntil = DateTime.UtcNow +
                    TimeSpan.FromSeconds(9);
                _floating = true;
                ApplySize();
                DebugLog("toy thrown, pet chases");
            }
            else if (thrown)
                DebugLog("toy thrown, pet watches");
        }

        private void FlingToyFromAct()
        {
            if (!_settings.ToyEnabled ||
                _settings.ReducedMotion) return;
            if (!_toy.Visible) SyncToyWindow();
            if (!_toy.Visible) return;
            // flinging out of a carry: release, then the
            // fling velocity is the whole story. pet
            // attention counts as use (expand).
            if (_carry.Carrying) _carry.Release();
            _toyAnchor.Clear();
            _toyScale.Use();
            // web toy act velocity, desktop scale
            _toy.Vx = (_rng.NextDouble() - 0.5) * 900;
            _toy.Vy = -560 - _rng.NextDouble() * 280;
        }

        // sampled toy-carry act: go fetch the toy.
        // guards mirror Sample's disable list (manual
        // paths and races included); cooldown/last-act
        // only consumed when the seek actually starts.
        private void BeginToySeek(PetBehavior act)
        {
            if (!_settings.ToyEnabled ||
                _settings.ReducedMotion || _carry.Active ||
                _toy.Dragging || _stack.HasExclusive ||
                Exploding) return;
            if (!_toy.Visible) SyncToyWindow();
            if (!_toy.Visible) return;
            if (!_carry.BeginSeek(
                    _settings.ToyCarrySeekSecs)) return;
            _toyScale.Use();
            _floating = true;
            ApplySize();
            _lastActId = act.Id;
            _lastRun[act.Id] = DateTimeOffset.UtcNow
                .ToUnixTimeMilliseconds();
            DebugLog("toy seek (carry act)");
            _canvas.InvalidateVisual();
        }

        // pickup (seek arrival or catch): sample the
        // drop outcome + carry duration from config,
        // wander outcome gets a roam destination now.
        private void PickupToy()
        {
            var outcome = PetToyCarry.PickOutcome(
                _rng.NextDouble(),
                _settings.ToyCarryDropMouseWeight,
                _settings.ToyCarryDropHomeWeight,
                _settings.ToyCarryDropWanderWeight);
            var secs = PetToyCarry.CarryDuration(
                _rng.NextDouble(),
                _settings.ToyCarryMinSecs,
                _settings.ToyCarryMaxSecs);
            if (!_carry.Pickup(outcome, secs)) return;
            var wa = WorkArea();
            var (dx, dy) = PetMotion.WanderTarget(
                _rng.NextDouble(), _rng.NextDouble(),
                wa.Width, wa.Height, Width,
                _cx - wa.Left, _cy - wa.Top);
            _carry.DestX = dx + wa.Left;
            _carry.DestY = dy + wa.Top;
            _toy.Vx = _toy.Vy = 0;
            _toyScale.Use();
            _floating = true;
            ApplySize();
            SpawnImpactSparkle(_toy.X, _toy.Y);
            DebugLog("toy picked up, carry outcome=" +
                outcome + " secs=" + secs.ToString("0.0",
                    CultureInfo.InvariantCulture));
        }

        // end a carry/seek. a carried toy drops where
        // it rides with a little of the swing left in
        // it, then ordinary toy physics settles it;
        // cancelling a seek drops nothing. the drop
        // itself is a use: shrink grace starts now.
        private void DropToy(string reason)
        {
            var was = _carry.Release();
            if (was == PetToyCarryPhase.None) return;
            if (was == PetToyCarryPhase.Seeking)
            {
                DebugLog("toy seek cancelled: " +
                    reason);
                return;
            }
            var wa = WorkArea();
            var dom = ToyWrapOn
                ? DomainBounds() : wa;
            _toy.X = ToyWrapOn
                ? PetWrapMath.Canonical(_toy.X,
                    dom.Left, dom.Width)
                : PetMath.Clamp(_toy.X,
                    wa.Left + _toy.Radius,
                    wa.Right - _toy.Radius);
            _toy.Y = PetMath.Clamp(_toy.Y,
                wa.Top + _toy.Radius,
                wa.Bottom - _toy.Radius);
            _toy.Vx = _carry.CarryVx * 0.35;
            _toy.Vy = Math.Max(
                _carry.CarryVy * 0.2, 30);
            if (_settings.ReducedMotion)
                _toy.Vx = _toy.Vy = 0;
            _toyScale.Use();
            SpawnImpactSparkle(_toy.X, _toy.Y);
            DebugLog("toy dropped: " + reason);
        }

        // catch play beat, shared by the settled
        // catch and the mid-flight catch: hop +
        // sparkle, then sometimes he picks it up and
        // carries it (toy_carry_chance, battery-
        // tilted, editor-scaled; editor 0 = never),
        // else a small re-fling sometimes. a
        // mid-flight catch with neither outcome drops
        // the ball at his feet -- a caught ball does
        // not keep flying through him.
        private void CatchOutcome(bool midFlight)
        {
            _toyScale.Use();
            StartAct(PetBehaviors.ById("hop-burst"),
                manual: true);
            SpawnImpactSparkle(_toy.X, _toy.Y);
            var carryChance = PetToyCarry
                .AfterCatchChance(
                    _settings.ToyCarryChance,
                    EditorWeight("toy-carry"), _batt);
            if (!_settings.ReducedMotion &&
                !_stack.HasExclusive &&
                !_carry.Active &&
                _rng.NextDouble() < carryChance)
                PickupToy();
            else if (_rng.NextDouble() < 0.5 &&
                !_settings.ReducedMotion)
            {
                _toy.Vx = (_rng.NextDouble() - 0.5) *
                    500;
                _toy.Vy = -420 -
                    _rng.NextDouble() * 200;
            }
            else if (midFlight)
            {
                _toy.Vx = (_rng.NextDouble() - 0.5) *
                    120;
                _toy.Vy = 30;
            }
            DebugLog(midFlight
                ? "toy caught mid-flight, play beat"
                : "toy caught, play beat");
        }

        // one armed direct throw, resolved per frame:
        // verdict rolls at the first trajectory read
        // crossing him (aimed elsewhere = never
        // rolls), contact inside the catch radius
        // resolves catch vs bonk-off miss. expiry /
        // slowing under the min speed hands the ball
        // back to the settled catch untouched.
        private void ResolveCatchStep()
        {
            if (_settings.ReducedMotion ||
                DateTime.UtcNow > _catchArmUntil)
            {
                DisarmCatch();
                return;
            }
            var radius = Width *
                _settings.ToyCatchRadiusPct / 100;
            var dist = ToroidalDist(
                _cx, _cy, _toy.X, _toy.Y);
            if (_catchVerdict ==
                    PetToyCatchVerdict.None &&
                _toy.Speed >=
                    _settings.ToyCatchMinSpeed &&
                PetToyCatch.TrajectoryHits(
                    _toy.X, _toy.Y, _toy.Vx, _toy.Vy,
                    _cx, _cy, radius,
                    _settings.ToyCatchWindowMs / 1000,
                    out _, out _))
            {
                var chance = PetToyCatch.CatchChance(
                    _settings.ToyCatchProbability,
                    EditorWeight("toy-catch"), _batt,
                    _toy.Speed);
                _catchVerdict = PetToyCatch.Decide(
                    _rng.NextDouble(), chance);
                DebugLog("toy thrown at pet, catch " +
                    "verdict=" + _catchVerdict +
                    " chance=" + chance.ToString(
                        "0.00",
                        CultureInfo.InvariantCulture));
                if (_catchVerdict ==
                        PetToyCatchVerdict.Catch)
                {
                    _floating = true;
                    ApplySize();
                    StartAct(PetBehaviors.ById(
                        "toy-catch"));
                }
            }
            if (_catchVerdict !=
                    PetToyCatchVerdict.None &&
                dist <= radius)
            {
                var verdict = _catchVerdict;
                DisarmCatch();
                if (verdict ==
                        PetToyCatchVerdict.Catch)
                {
                    _toyChasing = false;
                    CatchOutcome(midFlight: true);
                    if (!_carry.Active &&
                        _settings.ChaseMode is "off" or
                            "sometimes")
                        _chaseUntil = DateTime.UtcNow +
                            TimeSpan.FromMilliseconds(
                                1200);
                }
                else
                {
                    // miss: bonk off the cloud, flinch,
                    // then the ordinary chase/fetch may
                    // still follow the bounced ball
                    (_toy.Vx, _toy.Vy) =
                        PetToyCatch.BounceOff(
                            _toy.Vx, _toy.Vy,
                            _toy.X, _toy.Y, _cx, _cy,
                            0.55);
                    StartAct(PetBehaviors.ById(
                        "flinch"));
                    SpawnImpactSparkle(_toy.X, _toy.Y);
                    DebugLog("toy catch missed, bonk");
                    if (!_toyChasing &&
                        _rng.NextDouble() <
                            PetToy.ChaseChance(
                                _settings
                                    .ToyChaseProbability,
                                _batt))
                    {
                        _toyChasing = true;
                        _toyChaseUntil =
                            DateTime.UtcNow +
                            TimeSpan.FromSeconds(9);
                        _floating = true;
                        ApplySize();
                    }
                }
                return;
            }
            if (_toy.Speed <
                _settings.ToyCatchMinSpeed)
                DisarmCatch();
        }

        private void StepToy(double dtSec)
        {
            if (!_toy.Visible || _toyWindow == null)
                return;
            var wa = WorkArea();
            // toy wrap domain = union x, monitor
            // y (floor stays the pet's monitor)
            var dom = ToyWrapOn
                ? DomainBounds() : wa;
            var bounds = new PetRect(dom.Left,
                wa.Top, dom.Width, wa.Height);
            // shrink/expand: use = held, chased, sought,
            // carried, or still in play motion. timers
            // pause while hidden/fullscreen (frame does
            // not run), so stepping aside never shrinks.
            var inUse = _toy.Dragging || _toyChasing ||
                _carry.Active ||
                (!_carry.Carrying && _toy.Moving);
            _toyScale.Step(dtSec,
                _settings.ToyShrinkFloorPct,
                _settings.ToyShrinkAfterSecs,
                _settings.ToyShrinkSecs,
                _settings.ToyExpandMs / 1000,
                _settings.ReducedMotion, inUse);
            _toy.Radius = EffectiveToySizePx / 2;
            if (_toy.Dragging)
            {
                _toyAnchor.Clear();
                _toy.X = _toyWindow.Left +
                    _toyWindow.Width / 2;
                _toy.Y = _toyWindow.Top +
                    _toyWindow.Height / 2;
                _toyWindow.Place(_toy.X, ToyRenderY,
                    EffectiveToySizePx);
            }
            else if (_carry.Carrying)
            {
                // rides at the mouth/edge anchor with
                // spring lag/swing; pet movement (wander/
                // chase/home/mouse delivery) is MoveStep
                _carry.StepCarried(_toy, _cx, _cy, Width,
                    _vx * 60, dtSec, bounds,
                    wrap: ToyWrapOn);
                var expired = _carry.StepTimers(dtSec);
                var (mx, my) = CursorDips();
                var arrived = _carry.ArrivalArmed &&
                    _carry.Outcome switch
                    {
                        PetToyDropOutcome.Mouse =>
                            ToroidalDist(_cx, _cy,
                                mx, my) < Width * 0.95,
                        PetToyDropOutcome.Home =>
                            ToroidalDist(_cx, _cy,
                                _homeX, _homeY) <
                            Width * 0.85,
                        _ => ToroidalDist(_cx, _cy,
                                _carry.DestX,
                                _carry.DestY) <
                            Width * 0.7,
                    };
                if (expired || arrived)
                    DropToy(expired ? "carry clock"
                        : "arrived " + _carry.Outcome);
                _toyWindow.Place(_toy.X, ToyRenderY,
                    EffectiveToySizePx);
            }
            else if (!_settings.ReducedMotion)
            {
                // modality toy physics (slice 4):
                // gravity on = normal physics over
                // platform tops; gravity off = soft
                // gravity, drifts to rest on outlines
                // (window edges / shelves) and anchors
                // there, riding the surface
                PetToyGravity.Step(_toy, dtSec, bounds,
                    CurrentPlatforms(), GravityOn,
                    ToyWrapOn, _toyAnchor);
                _toyWindow.Place(_toy.X, ToyRenderY,
                    EffectiveToySizePx);
                if (_carry.Seeking)
                {
                    var expired =
                        _carry.StepTimers(dtSec);
                    var dist = ToroidalDist(
                        _cx, _cy, _toy.X, _toy.Y);
                    if (dist < Width * 0.75 &&
                        _toy.Speed < 320 &&
                        !_toy.Dragging)
                        PickupToy();
                    else if (expired)
                        DropToy("seek timeout");
                }
            }
            else
            {
                // reduced motion: no toy motion, but a
                // shrink/expand resize still lands
                _toyWindow.Place(_toy.X, ToyRenderY,
                    EffectiveToySizePx);
            }
            // mid-flight catch resolves against the
            // toy's fresh position; user drag / carry
            // branches above already won if they apply
            if (_catchArmed && !_toy.Dragging &&
                !_carry.Carrying)
                ResolveCatchStep();
            // bat-toy contact batting (oz dec 28):
            // impulse lands when the paw actually
            // collides with the toy during the swing,
            // never on a timer/distance gate. glancing
            // contact = partial, deflected impulse;
            // no contact by swing end = whiff, toy
            // untouched, chain re-approaches.
            {
                var batInst = _stack.ByKind(
                    "cat-knock");
                if (batInst == null)
                {
                    _batContactStart = -1;
                }
                else
                {
                    if (_batContactStart !=
                        batInst.StartMs)
                    {
                        _batContactStart =
                            batInst.StartMs;
                        _batContactDone = false;
                    }
                    var nowMs2 = DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds();
                    var prog = batInst.Progress(nowMs2);
                    if (!_batContactDone &&
                        !_toy.Dragging &&
                        !_carry.Carrying &&
                        !_settings.ReducedMotion &&
                        _toy.Visible &&
                        prog >= PetBatContact
                            .SwingStart &&
                        prog <= PetBatContact.SwingEnd)
                    {
                        var strength = batInst.Param(
                            "strength", 50);
                        var bodyDip = Width /
                            PetForms.FieldSpan;
                        // bat contact during a
                        // crossing (slice 3): toy
                        // copy nearest the pet, so
                        // paw collision reads the
                        // same on either edge copy
                        var toyX = WrapOn
                            ? PetWrapMath.UnwrapNear(
                                _toy.X, _cx,
                                DomainBounds()
                                    .Width)
                            : _toy.X;
                        var facing =
                            toyX >= _cx ? 1 : -1;
                        var (pawX, pawY) =
                            PetBatContact.PawAt(
                                prog, strength,
                                _cx, _cy, bodyDip,
                                facing);
                        var quality = PetBatContact
                            .ContactQuality(pawX,
                                pawY, toyX, _toy.Y,
                                _toy.Radius, bodyDip);
                        // depth plane (slice 5): paw
                        // nearer/farther than toy
                        // whiffs past it
                        if (quality != null && DepthOn)
                        {
                            var plane =
                                PetDepth.PlaneQuality(
                                    _z, _toy.Z);
                            quality = plane <= 0
                                ? null
                                : quality.Value *
                                    (0.4 + 0.6 * plane);
                        }
                        if (quality != null)
                        {
                            _batContactDone = true;
                            _batContacts++;
                            _lastBatContactAt =
                                DateTime.UtcNow;
                            if (_chain != null)
                                _chain.LastBatContact =
                                    true;
                            _toyScale.Use();
                            var angle = batInst
                                .Param("angle", 25);
                            var offsetSign =
                                pawY <= _toy.Y
                                    ? 1 : -1;
                            var (bvx, bvy) =
                                PetBatContact.Impulse(
                                    strength, angle,
                                    facing,
                                    quality.Value,
                                    offsetSign);
                            _toy.Vx = bvx;
                            _toy.Vy = bvy;
                            _toy.Vz = DepthOn
                                ? PetDepth.ImpulseVz(
                                    strength,
                                    batInst.Param(
                                        "depth", -35),
                                    quality.Value)
                                : 0;
                            SpawnImpactSparkle(
                                _toy.X, _toy.Y);
                            DebugLog("bat-toy " +
                                "contact q=" +
                                quality.Value
                                    .ToString("0.00") +
                                " strength=" +
                                (int)strength);
                        }
                    }
                    if (!_batContactDone &&
                        prog > PetBatContact.SwingEnd)
                    {
                        _batContactDone = true;
                        _batWhiffs++;
                        if (_chain != null)
                            _chain.LastBatContact =
                                false;
                        DebugLog("bat-toy whiff");
                    }
                }
            }
            var ramp = PetTheme.Ramp(_settings, _settings.ThemeId)
                .Replace(" ", "");
            if (ramp.Length > 0)
                // glyph churn: the ball is a bunch of
                // characters switching around (oz); a
                // little denser while carried
                _toyWindow.Canvas.Glyph = ramp[
                    (int)(_time / (_carry.Carrying
                        ? 7 : 20)) % ramp.Length]
                    .ToString();
            _toyWindow.Canvas.Hue =
                (_time * 0.6) % 360;
            _toyWindow.Canvas.Time = _time;
            _toyWindow.Canvas.Carried = _carry.Carrying;
            _toyWindow.Canvas.Settled = !_toy.Moving ||
                _carry.Carrying;
            _toyWindow.Canvas.InvalidateVisual();

            // catch/fetch outcome: pet reaches the toy
            // while it is slow or settled -> play beat
            // (hop + sparkle), then sometimes he picks
            // it up and carries it (toy_carry_chance,
            // battery-tilted, editor-scaled; editor 0 =
            // never), else a small re-fling sometimes.
            // then return home unless wander/follow --
            // carrying keeps him out (wantFloat).
            if (_toyChasing)
            {
                var dist = ToroidalDist(
                    _cx, _cy, _toy.X, _toy.Y);
                var caught = dist < Width * 0.75 &&
                    _toy.Speed < 320;
                if (caught ||
                    DateTime.UtcNow > _toyChaseUntil)
                {
                    _toyChasing = false;
                    if (caught)
                        CatchOutcome(midFlight: false);
                    if (!_carry.Active &&
                        _settings.ChaseMode is "off" or
                            "sometimes")
                        _chaseUntil = DateTime.UtcNow +
                            TimeSpan.FromMilliseconds(
                                1200);
                }
            }
        }

        // ---- native helpers (panes + cursor; the
        // fullscreen probe moved to the shell, tier 2) --

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(
            IntPtr hWnd, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(
            out NativePoint point);
        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(
            int x, int y);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(
            int vKey);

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
    }
}
