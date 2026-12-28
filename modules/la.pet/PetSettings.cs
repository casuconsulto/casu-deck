using System;
using System.Collections.Generic;
using System.Globalization;

namespace CasuDeck.LaPet
{
    // pet settings: same keys/defaults/ranges as web
    // PET_SETTINGS_DEFAULTS (themes pet.js, oz dec 18
    // 2026) so the two surfaces mean the same thing by
    // the same names; desktop adds enabled/size/battery
    // switches. web persists in the casu-components
    // cookie + localStorage mirror; desktop persists
    // [pet] ini -- no shared store exists today, sync
    // is a named gap in docs/la-pet.md, not faked.
    public sealed class PetSettings
    {
        // desktop-only
        public bool Enabled = true;
        public bool Battery = true;
        public string BatteryUrl =
            "https://api.casuconsulto.click/cads/latest.json";
        public int BatteryPollMins = 5;
        public double SizePx = 150;
        public bool ReducedMotion;
        public bool HideOnFullscreen = true;
        // click-through (oz dec 21 2026: pet eating
        // mouse clicks is annoying sometimes): on =
        // body clicks pass to the app below AND count
        // as pokes (dec 25 2026 pass-click observer),
        // no drag/menu from the body; toggle via
        // palette pet.click-through / theme-window
        // pet section. default off.
        public bool ClickThrough;
        // wrap/wall modality (oz dec 28 slice 3):
        // toroidal x over the desktop work-area
        // union, split-body mirror at the edge.
        // defaults on (tacitus inference, oz can
        // flip); reduced motion = no wrap either
        // way. toy_wrap: toy crosses too, rally
        // through the wall.
        public bool WrapEnabled = true;
        public bool ToyWrap = true;
        // gravity modality (oz dec 28 slice 4):
        // room gravity default on (terrarium proves
        // the modality), desktop gravity default off
        // (graduated behind its toggle; window tops
        // become platforms when on). flipping either
        // on mid-air drops him -- feature. gravity
        // off is soft gravity for the toy (settle to
        // outlines), never zero-g. reduced motion =
        // no gravity modality, like wrap.
        public bool GravityRoom = true;
        public bool GravityDesktop;
        // z modality (oz dec 27-28 slice 5): depth
        // scale/speed/horizon/density couplings for
        // cat + toy. default on (tacitus inference,
        // oz can flip); intensity scales how far z
        // reads; reduced motion locks z neutral.
        public bool DepthEnabled = true;
        public double DepthIntensity = 100;
        public int Clicks;
        public int Scars;
        public double? PosX;
        public double? PosY;

        // web-parity keys (camelCase in web, snake_case
        // in ini; values identical)
        public string ChaseMode = "sometimes";
        public double ChaseProbability = 50;
        public double ChaseSpeed = 100;
        public double ChaseCooldownSec = 25;
        public double FloatSize = 100;
        public bool ScrollFollow = true;
        public double ScrollIntensity = 100;
        public bool IdleActs = true;
        public double IdleIntensity = 100;
        public string GlyphPalette = "theme";
        // active deck theme id ([ui] theme, stamped by
        // the module host resolve; not a [pet] key).
        // glyph_palette=theme follows its ramp/colour.
        public string ThemeId = "hub";
        public string GlyphPaletteCustom = "";
        public double GlyphRotation = 50;
        public double GlyphEmission = 100;
        // desktop retune dec 19: web default 5
        // px/frame read as no trail on ordinary
        // chase/wander; 3 sheds visibly (inference,
        // labeled in spec; density stays web 100)
        public double GlyphEmissionThreshold = 3;
        public string GlyphPhysics = "bounce";
        // per-act weight multipliers, percent; only
        // non-default ( != 100 ) entries persist, 0
        // disables an act (oz dec 18 19:14)
        public Dictionary<string, double> ActionWeights =
            new();

        // desktop slice 2 (docs/la-pet.md): toy is
        // larger than the web stray glyph so it never
        // gets lost (oz dec 19); chase probability is
        // the thrown-toy chase knob, battery-tilted.
        // particle_cap bounds the jet trail (web cap
        // 90); explode glyphs are the frame itself and
        // are not capped by it.
        public bool ToyEnabled = true;
        public double ToySizePx = 56;
        public double ToyChaseProbability = 65;
        // toy carry + shrink (oz dec 19 14:26 cst:
        // pick up / carry / drop near the mouse;
        // shrink unused, expand on use). every value
        // is config + an options row; defaults are
        // tacitus inference, labeled in docs/la-pet.md.
        // after-catch pickup chance % (sampled
        // toy-carry act is the other entry point,
        // editor-weighted); drop outcome weights are
        // relative, normalized at sample time.
        public double ToyCarryChance = 45;
        public double ToyCarryMinSecs = 8;
        public double ToyCarryMaxSecs = 22;
        public double ToyCarrySeekSecs = 20;
        public double ToyCarryDropMouseWeight = 45;
        public double ToyCarryDropHomeWeight = 25;
        public double ToyCarryDropWanderWeight = 30;
        public double ToyCarryPokeDropProbability = 50;
        // shrink: floor % of toy_size_px after the
        // grace, over the shrink window; expand back
        // over toy_expand_ms on any use.
        public double ToyShrinkFloorPct = 40;
        public double ToyShrinkAfterSecs = 90;
        public double ToyShrinkSecs = 180;
        public double ToyExpandMs = 800;
        // mid-flight catch (oz dec 19 14:44 cst:
        // thrown directly at him, catch it before it
        // settles). probability % per direct throw,
        // battery-tilted + editor-weighted (toy-catch
        // act, 0 = act off); radius = % of pet size
        // the trajectory must cross; window = how
        // far ahead the trajectory is read; min speed
        // = below this the settled catch owns it.
        // defaults tacitus inference, labeled in spec.
        public double ToyCatchProbability = 70;
        public double ToyCatchRadiusPct = 55;
        public double ToyCatchWindowMs = 450;
        public double ToyCatchMinSpeed = 320;
        public int ParticleCap = 90;
        // act stacking (oz dec 19 14:02 cst: clicking
        // must not interrupt running animations, acts
        // stack/compose). cap default 5 is tacitus
        // inference, labeled as such in spec/options.
        public int ActStackCap = 5;
        // audio reactivity (oz dec 19 16:16 cst):
        // la.playa source now, system-wide later.
        // shared web names audioReactive /
        // audioIntensity. defaults tacitus
        // inference, labeled in spec/options.
        public bool AudioReactive = true;
        public double AudioIntensity = 100;
        // forms (oz dec 19 16:35 cst): auto = cat
        // form for cat acts + occasional sampled
        // stretches, cat = mostly cat, cloud =
        // mostly cloud (cat acts still morph so they
        // read). linger = secs cat form holds after
        // a cat act. defaults tacitus inference.
        // shared web names formPreference /
        // formLingerSecs.
        public string FormPreference = "cat";
        public double FormLingerSecs = 25;
        // idle ear twitch frequency (oz dec 19
        // 20:17 cst): min secs between twitches;
        // editor weight still scales sampling.
        // default tacitus inference.
        public double EarTwitchCooldownSecs = 45;
        // ambient ears (oz dec 20 01:32 cst): ears
        // animate continuously, not only as the
        // cat-ear-twitch behaviour. defaults tacitus
        // inference. shared web names ambientEars /
        // ambientEarIntensity.
        public bool AmbientEars = true;
        public double AmbientEarIntensity = 100;
        // idle loaf escalation secs (oz dec 20);
        // defaults tacitus inference
        public double LoafAfterSecs = 180;
        public double SleepAfterSecs = 420;
        // cursor wobble (oz dec 19 20:20 cst):
        // OPT-IN default off, input interference;
        // bat stagger + spring return exact.
        public bool CursorWobble;
        public double CursorWobblePx = 10;
        // keyboard transform (oz dec 19 14:01 cst
        // idea, built 16:18 cst): occasionally while
        // typing he becomes a glyph keyboard, pressed
        // caps animate, typing idle returns him to
        // cat. OPT-IN, default off: a global key
        // observer is keylogger-shaped, so it never
        // runs unasked (docs/la-pet.md privacy hard
        // lines). layout is config data, default
        // generic qwerty. defaults tacitus inference,
        // labeled in spec/options.
        public bool KeyboardTransform;
        public string KeyboardLayout = "qwerty";
        public double KeyboardProbability = 50;
        public double KeyboardCooldownSec = 75;
        public double KeyboardIdleSec = 4;
        public double KeyboardMaxSec = 60;
        public int KeyboardBurstKeys = 6;
        public double KeyboardBurstWindowMs = 2500;
        public double KeyboardMorphMs = 450;
        public double KeyboardPressMs = 350;
        // keyboard cloud brightness pct (oz dec 20
        // 01:34 cst kinda dark); default inference
        public double KeyboardBrightness = 130;

        public PetSettings Clone() => new()
        {
            Enabled = Enabled,
            Battery = Battery,
            BatteryUrl = BatteryUrl,
            BatteryPollMins = BatteryPollMins,
            SizePx = SizePx,
            ReducedMotion = ReducedMotion,
            HideOnFullscreen = HideOnFullscreen,
            ClickThrough = ClickThrough,
            WrapEnabled = WrapEnabled,
            ToyWrap = ToyWrap,
            GravityRoom = GravityRoom,
            GravityDesktop = GravityDesktop,
            DepthEnabled = DepthEnabled,
            DepthIntensity = DepthIntensity,
            Clicks = Clicks,
            Scars = Scars,
            PosX = PosX,
            PosY = PosY,
            ChaseMode = ChaseMode,
            ChaseProbability = ChaseProbability,
            ChaseSpeed = ChaseSpeed,
            ChaseCooldownSec = ChaseCooldownSec,
            FloatSize = FloatSize,
            ScrollFollow = ScrollFollow,
            ScrollIntensity = ScrollIntensity,
            IdleActs = IdleActs,
            IdleIntensity = IdleIntensity,
            GlyphPalette = GlyphPalette,
            ThemeId = ThemeId,
            GlyphPaletteCustom = GlyphPaletteCustom,
            GlyphRotation = GlyphRotation,
            GlyphEmission = GlyphEmission,
            GlyphEmissionThreshold = GlyphEmissionThreshold,
            GlyphPhysics = GlyphPhysics,
            ActionWeights =
                new Dictionary<string, double>(
                    ActionWeights),
            ToyEnabled = ToyEnabled,
            ToySizePx = ToySizePx,
            ToyChaseProbability = ToyChaseProbability,
            ToyCarryChance = ToyCarryChance,
            ToyCarryMinSecs = ToyCarryMinSecs,
            ToyCarryMaxSecs = ToyCarryMaxSecs,
            ToyCarrySeekSecs = ToyCarrySeekSecs,
            ToyCarryDropMouseWeight =
                ToyCarryDropMouseWeight,
            ToyCarryDropHomeWeight =
                ToyCarryDropHomeWeight,
            ToyCarryDropWanderWeight =
                ToyCarryDropWanderWeight,
            ToyCarryPokeDropProbability =
                ToyCarryPokeDropProbability,
            ToyShrinkFloorPct = ToyShrinkFloorPct,
            ToyShrinkAfterSecs = ToyShrinkAfterSecs,
            ToyShrinkSecs = ToyShrinkSecs,
            ToyExpandMs = ToyExpandMs,
            ToyCatchProbability = ToyCatchProbability,
            ToyCatchRadiusPct = ToyCatchRadiusPct,
            ToyCatchWindowMs = ToyCatchWindowMs,
            ToyCatchMinSpeed = ToyCatchMinSpeed,
            ParticleCap = ParticleCap,
            ActStackCap = ActStackCap,
            AudioReactive = AudioReactive,
            AudioIntensity = AudioIntensity,
            FormPreference = FormPreference,
            FormLingerSecs = FormLingerSecs,
            EarTwitchCooldownSecs =
                EarTwitchCooldownSecs,
            AmbientEars = AmbientEars,
            AmbientEarIntensity =
                AmbientEarIntensity,
            LoafAfterSecs = LoafAfterSecs,
            SleepAfterSecs = SleepAfterSecs,
            CursorWobble = CursorWobble,
            CursorWobblePx = CursorWobblePx,
            KeyboardTransform = KeyboardTransform,
            KeyboardLayout = KeyboardLayout,
            KeyboardProbability = KeyboardProbability,
            KeyboardCooldownSec = KeyboardCooldownSec,
            KeyboardIdleSec = KeyboardIdleSec,
            KeyboardMaxSec = KeyboardMaxSec,
            KeyboardBurstKeys = KeyboardBurstKeys,
            KeyboardBurstWindowMs =
                KeyboardBurstWindowMs,
            KeyboardMorphMs = KeyboardMorphMs,
            KeyboardPressMs = KeyboardPressMs,
            KeyboardBrightness = KeyboardBrightness,
        };
    }

    public static class PetPalettes
    {
        // full printable ascii ordered by measured ink
        // coverage (web FULL ramp; hub identity)
        public const string Full =
            " `.'_-,~:^\";!/\\*|><r+)(?=c[]lvL7%zx}{Ttfis1JYjCuno2IywF4a53eVkXhS$PZAmG#9E6UpqbdK80OH&DNRWgQ@MB";

        // density-ordered ramps, space = void. theme is
        // absent: it means the active deck theme's ramp
        // (PetTheme.FeatureFor, generated from pet.js).
        // gigglebitch 16 imported exact (oz dec 18).
        public static readonly IReadOnlyDictionary<
            string, string> All =
            new Dictionary<string, string>
            {
                ["full-ascii"] = Full,
                ["blocks"] = " ░▒▓█",
                ["braille"] = " ⠁⠉⠙⠚⠜⠞⠦⠧⠇⠏⠟⠿",
                ["binary"] = " 01",
                ["hex"] = " .0123456789ABCDEF",
                ["katakana"] =
                    " ・:ﾊﾐﾋｰｳｼﾅﾓﾆｻﾜﾂｵﾘｱﾎﾃﾏｹﾒｴｶｷﾑﾕﾗｾﾈｽﾀﾇﾍ",
                ["runes"] =
                    " ᚠᚢᚦᚨᚱᚲᚷᚹᚺᚾᛁᛃᛇᛈᛉᛊᛋᛏᛒᛖᛗᛚᛜᛞᛟ",
                ["symbols"] = " .·:✦✧★♥♠♣◆●■",
                ["dense"] = " .:-=+*#%@",
                ["sparse"] = "  ..::##@@",
                ["brutal"] = " .#",
                ["matrix"] = " .01",
                ["baroque"] = " .·:;!|/\\(){}[]~@",
                ["wet_socks"] = "  ~",
                ["liturgical"] = " .:;coO0@",
                ["meat_printer"] = " ░▒▓█",
                ["aphasia"] = "  ..??!!",
                ["low_tide"] = "  ,.~≈≋@",
                ["braille_fog"] = " ⠁⠃⠇⠧⠷⠿",
                ["debt"] = "  .i1$€£",
                ["static_litany"] = "  .:lILX#",
                ["moth_ball"] = "  .oO0@",
                ["phoneme_soup"] = "  əɪʊæɔŋʃ",
                ["wet_socks_2"] = "   ~~~≈≈≋Ω",
            };

        public static string[] Choices()
        {
            var list = new List<string> { "theme" };
            list.AddRange(All.Keys);
            list.Add("custom");
            return list.ToArray();
        }

        // sanitize a custom ramp: strip
        // whitespace/control, dedupe keeping order,
        // cap 64, void first. <2 usable = null.
        public static string? SanitizeRamp(string? raw)
        {
            if (raw == null) return null;
            var seen = new HashSet<char>();
            var outChars = new List<char>();
            foreach (var ch in raw)
            {
                if (outChars.Count >= 64) break;
                if (ch <= ' ' || ch == '\x7f' ||
                    seen.Contains(ch)) continue;
                seen.Add(ch);
                outChars.Add(ch);
            }
            return outChars.Count >= 2
                ? " " + new string(outChars.ToArray())
                : null;
        }

        // theme palette resolves via PetTheme.Ramp;
        // this overload's default is the hub identity
        public static string Ramp(PetSettings settings) =>
            Ramp(settings, Full);

        public static string Ramp(PetSettings settings,
            string themeRamp)
        {
            if (settings.GlyphPalette == "custom")
                return SanitizeRamp(
                    settings.GlyphPaletteCustom) ??
                    themeRamp;
            return All.TryGetValue(settings.GlyphPalette,
                out var ramp) ? ramp : themeRamp;
        }

        // block glyphs render as alpha rects, not text
        // (web perf lesson dec 18: font-fallback +
        // full-ink rasters per cell per frame)
        public static double? BlockDensity(char ch) =>
            ch switch
            {
                '░' => 0.28,
                '▒' => 0.52,
                '▓' => 0.76,
                '█' => 1.0,
                _ => null,
            };

        // glyph rotation: each cell cycles within a
        // density band, phase per cell, period 240
        // frames at 100%. rate 0 = identity.
        public static int RotatedLevel(string ramp,
            int level, int gx, int gy, double t,
            double rate)
        {
            var n = ramp.Length;
            if (rate <= 0 || n <= 2 || level <= 0)
                return level;
            var band = Math.Max(1,
                (int)Math.Round((n - 1) / 4.0));
            var pos = (t * rate / 100 / 240 +
                PetMath.Hash(gx, gy, 77)) % 1;
            if (pos < 0) pos += 1;
            var tri = 1 - Math.Abs(2 * pos - 1);
            var off = (int)Math.Round((tri * 2 - 1) * band);
            return Math.Max(1,
                Math.Min(n - 1, level + off));
        }
    }

    public static class PetMath
    {
        public static double Clamp(double x, double lo,
            double hi) => Math.Max(lo, Math.Min(hi, x));

        public static double Clamp01(double x) =>
            Clamp(x, 0, 1);

        // web hash(): integer hash -> 0..1
        public static double Hash(int x, int y, int s)
        {
            unchecked
            {
                var n = x * 374761393 + y * 668265263 +
                    s * 974634211;
                n = (n ^ (n >> 13)) * 1274126177;
                return ((n ^ (n >> 16)) & 0xffffffffL) /
                    4294967296.0;
            }
        }
    }

    // ini [pet] <-> settings, normalize with web
    // legacy migration + range clamping. unknown keys
    // ignored; invalid values fall back + warn.
    public static class PetSettingsResolver
    {
        public static readonly IReadOnlyDictionary<
            string, (double Lo, double Hi)> Ranges =
            new Dictionary<string, (double, double)>
            {
                ["chase_probability"] = (0, 100),
                ["chase_speed"] = (25, 200),
                ["chase_cooldown_sec"] = (0, 120),
                ["float_size"] = (50, 150),
                ["scroll_intensity"] = (0, 200),
                ["idle_intensity"] = (0, 200),
                ["glyph_rotation"] = (0, 200),
                ["glyph_emission"] = (0, 200),
                ["glyph_emission_threshold"] = (0, 20),
                ["size_px"] = (64, 400),
                ["battery_poll_mins"] = (1, 120),
                ["toy_size_px"] = (32, 128),
                ["toy_chase_probability"] = (0, 100),
                ["toy_carry_chance"] = (0, 100),
                ["toy_carry_min_secs"] = (2, 120),
                ["toy_carry_max_secs"] = (2, 180),
                ["toy_carry_seek_secs"] = (3, 120),
                ["toy_carry_drop_mouse_weight"] = (0, 100),
                ["toy_carry_drop_home_weight"] = (0, 100),
                ["toy_carry_drop_wander_weight"] = (0, 100),
                ["toy_carry_poke_drop_probability"] =
                    (0, 100),
                ["toy_shrink_floor_pct"] = (10, 100),
                ["toy_shrink_after_secs"] = (0, 3600),
                ["toy_shrink_secs"] = (5, 3600),
                ["toy_expand_ms"] = (0, 5000),
                ["toy_catch_probability"] = (0, 100),
                ["toy_catch_radius_pct"] = (10, 150),
                ["toy_catch_window_ms"] = (50, 2000),
                ["toy_catch_min_speed"] = (0, 2000),
                ["particle_cap"] = (10, 300),
                ["keyboard_probability"] = (0, 100),
                ["keyboard_cooldown_sec"] = (0, 600),
                ["keyboard_idle_sec"] = (1, 30),
                ["keyboard_max_sec"] = (5, 600),
                ["keyboard_burst_keys"] = (2, 30),
                ["keyboard_burst_window_ms"] =
                    (500, 10000),
                ["keyboard_morph_ms"] = (0, 2000),
                ["keyboard_press_ms"] = (50, 2000),
                ["keyboard_brightness"] = (50, 200),
                ["act_stack_cap"] = (1, 10),
                ["audio_intensity"] = (0, 200),
                ["form_linger_secs"] = (0, 600),
                ["ear_twitch_cooldown_secs"] =
                    (5, 600),
                ["ambient_ear_intensity"] = (0, 200),
                ["loaf_after_secs"] = (30, 3600),
                ["sleep_after_secs"] = (60, 7200),
                ["cursor_wobble_px"] = (0, 24),
            };

        public static string NormalizeChaseMode(
            string? raw, bool? legacyZoomChase = null)
        {
            var v = (raw ?? "").Trim().ToLowerInvariant();
            if (v == "" && legacyZoomChase != null)
                return legacyZoomChase.Value
                    ? "sometimes" : "off";
            return v switch
            {
                "probability" => "sometimes",
                // legacy always meant follow (web)
                "always" => "follow",
                "off" or "sometimes" or "wander" or
                    "follow" => v,
                _ => "sometimes",
            };
        }

        public static PetSettings Resolve(
            IReadOnlyDictionary<string, string> section,
            List<string>? warnings = null)
        {
            var s = new PetSettings();
            string Get(string key) =>
                section.TryGetValue(key, out var v)
                    ? v.Trim() : "";
            bool Bool(string key, bool fallback)
            {
                var raw = Get(key);
                if (raw == "") return fallback;
                return raw.ToLowerInvariant() switch
                {
                    "true" or "1" or "yes" or "on" => true,
                    "false" or "0" or "no" or "off" => false,
                    _ => WarnBool(key, raw, fallback),
                };
            }
            bool WarnBool(string key, string raw,
                bool fallback)
            {
                warnings?.Add("config: invalid [pet] " +
                    key + " '" + raw + "', using " +
                    fallback.ToString().ToLowerInvariant());
                return fallback;
            }
            double Num(string key, double fallback)
            {
                var raw = Get(key);
                if (raw == "") return fallback;
                if (!double.TryParse(raw,
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var v) || !double.IsFinite(v))
                {
                    warnings?.Add("config: invalid [pet] " +
                        key + " '" + raw + "', using " +
                        fallback.ToString(
                            CultureInfo.InvariantCulture));
                    return fallback;
                }
                if (Ranges.TryGetValue(key, out var range))
                    v = PetMath.Clamp(v, range.Lo, range.Hi);
                return v;
            }

            s.Enabled = Bool("enabled", s.Enabled);
            s.Battery = Bool("battery", s.Battery);
            var url = Get("battery_url");
            if (url != "") s.BatteryUrl = url;
            s.BatteryPollMins =
                (int)Num("battery_poll_mins",
                    s.BatteryPollMins);
            s.SizePx = Num("size_px", s.SizePx);
            s.ReducedMotion = Bool("reduced_motion",
                s.ReducedMotion);
            s.HideOnFullscreen = Bool(
                "hide_on_fullscreen", s.HideOnFullscreen);
            s.ClickThrough = Bool(
                "click_through", s.ClickThrough);
            s.WrapEnabled = Bool(
                "wrap_enabled", s.WrapEnabled);
            s.ToyWrap = Bool("toy_wrap", s.ToyWrap);
            s.GravityRoom = Bool(
                "gravity_room", s.GravityRoom);
            s.GravityDesktop = Bool(
                "gravity_desktop", s.GravityDesktop);
            s.DepthEnabled = Bool(
                "depth_enabled", s.DepthEnabled);
            s.DepthIntensity = Math.Max(0,
                Math.Min(200, Num("depth_intensity",
                    s.DepthIntensity)));
            s.Clicks = Math.Max(0,
                (int)Num("clicks", 0));
            s.Scars = Math.Max(0, (int)Num("scars", 0));
            if (Get("pos_x") != "")
                s.PosX = Num("pos_x", 0);
            if (Get("pos_y") != "")
                s.PosY = Num("pos_y", 0);

            bool? legacy = null;
            var zoomRaw = Get("zoom_chase");
            if (zoomRaw != "")
                legacy = Bool("zoom_chase", true);
            s.ChaseMode = NormalizeChaseMode(
                Get("chase_mode"), legacy);
            s.ChaseProbability = Num("chase_probability",
                s.ChaseProbability);
            s.ChaseSpeed = Num("chase_speed", s.ChaseSpeed);
            s.ChaseCooldownSec = Num("chase_cooldown_sec",
                s.ChaseCooldownSec);
            s.FloatSize = Num("float_size", s.FloatSize);
            s.ScrollFollow = Bool("scroll_follow",
                s.ScrollFollow);
            s.ScrollIntensity = Num("scroll_intensity",
                s.ScrollIntensity);
            s.IdleActs = Bool("idle_acts", s.IdleActs);
            s.IdleIntensity = Num("idle_intensity",
                s.IdleIntensity);
            var palette = Get("glyph_palette")
                .ToLowerInvariant();
            if (palette == "theme" || palette == "custom" ||
                PetPalettes.All.ContainsKey(palette))
                s.GlyphPalette = palette;
            else if (palette != "")
                warnings?.Add("config: invalid [pet] " +
                    "glyph_palette '" + palette +
                    "', using theme");
            var custom = Get("glyph_palette_custom");
            if (custom.Length > 64)
                custom = custom.Substring(0, 64);
            s.GlyphPaletteCustom = custom;
            s.GlyphRotation = Num("glyph_rotation",
                s.GlyphRotation);
            s.GlyphEmission = Num("glyph_emission",
                s.GlyphEmission);
            s.GlyphEmissionThreshold = Num(
                "glyph_emission_threshold",
                s.GlyphEmissionThreshold);
            var physics = Get("glyph_physics")
                .ToLowerInvariant();
            if (physics is "off" or "bounce" or "full")
                s.GlyphPhysics = physics;
            // action_weights: id=pct,id=pct; known ids
            // only, clamped 0-300, 100 pruned
            s.ActionWeights = ParseActionWeights(
                Get("action_weights"));
            s.ToyEnabled = Bool("toy_enabled",
                s.ToyEnabled);
            s.ToySizePx = Num("toy_size_px",
                s.ToySizePx);
            s.ToyChaseProbability = Num(
                "toy_chase_probability",
                s.ToyChaseProbability);
            s.ToyCarryChance = Num("toy_carry_chance",
                s.ToyCarryChance);
            s.ToyCarryMinSecs = Num(
                "toy_carry_min_secs", s.ToyCarryMinSecs);
            s.ToyCarryMaxSecs = Num(
                "toy_carry_max_secs", s.ToyCarryMaxSecs);
            // swapped range still means a range
            if (s.ToyCarryMaxSecs < s.ToyCarryMinSecs)
                s.ToyCarryMaxSecs = s.ToyCarryMinSecs;
            s.ToyCarrySeekSecs = Num(
                "toy_carry_seek_secs",
                s.ToyCarrySeekSecs);
            s.ToyCarryDropMouseWeight = Num(
                "toy_carry_drop_mouse_weight",
                s.ToyCarryDropMouseWeight);
            s.ToyCarryDropHomeWeight = Num(
                "toy_carry_drop_home_weight",
                s.ToyCarryDropHomeWeight);
            s.ToyCarryDropWanderWeight = Num(
                "toy_carry_drop_wander_weight",
                s.ToyCarryDropWanderWeight);
            s.ToyCarryPokeDropProbability = Num(
                "toy_carry_poke_drop_probability",
                s.ToyCarryPokeDropProbability);
            s.ToyShrinkFloorPct = Num(
                "toy_shrink_floor_pct",
                s.ToyShrinkFloorPct);
            s.ToyShrinkAfterSecs = Num(
                "toy_shrink_after_secs",
                s.ToyShrinkAfterSecs);
            s.ToyShrinkSecs = Num("toy_shrink_secs",
                s.ToyShrinkSecs);
            s.ToyExpandMs = Num("toy_expand_ms",
                s.ToyExpandMs);
            s.ToyCatchProbability = Num(
                "toy_catch_probability",
                s.ToyCatchProbability);
            s.ToyCatchRadiusPct = Num(
                "toy_catch_radius_pct",
                s.ToyCatchRadiusPct);
            s.ToyCatchWindowMs = Num(
                "toy_catch_window_ms",
                s.ToyCatchWindowMs);
            s.ToyCatchMinSpeed = Num(
                "toy_catch_min_speed",
                s.ToyCatchMinSpeed);
            s.ParticleCap = (int)Num("particle_cap",
                s.ParticleCap);
            s.ActStackCap = (int)Num("act_stack_cap",
                s.ActStackCap);
            s.AudioReactive = Bool("audio_reactive",
                s.AudioReactive);
            s.AudioIntensity = Num("audio_intensity",
                s.AudioIntensity);
            var formPref = Get("form_preference")
                .ToLowerInvariant();
            if (formPref is "auto" or "cat" or "cloud")
                s.FormPreference = formPref;
            else if (formPref != "")
                warnings?.Add("config: invalid [pet] " +
                    "form_preference '" + formPref +
                    "', using cat");
            s.FormLingerSecs = Num("form_linger_secs",
                s.FormLingerSecs);
            s.EarTwitchCooldownSecs = Num(
                "ear_twitch_cooldown_secs",
                s.EarTwitchCooldownSecs);
            s.AmbientEars = Bool("ambient_ears",
                s.AmbientEars);
            s.AmbientEarIntensity = Num(
                "ambient_ear_intensity",
                s.AmbientEarIntensity);
            s.LoafAfterSecs = Num("loaf_after_secs",
                s.LoafAfterSecs);
            s.SleepAfterSecs = Num(
                "sleep_after_secs",
                s.SleepAfterSecs);
            s.CursorWobble = Bool("cursor_wobble",
                s.CursorWobble);
            s.CursorWobblePx = Num(
                "cursor_wobble_px",
                s.CursorWobblePx);
            // keyboard transform: opt-in default off;
            // unknown layout falls back to generic
            // qwerty with a warning, never a crash
            s.KeyboardTransform = Bool(
                "keyboard_transform",
                s.KeyboardTransform);
            var layoutRaw = Get("keyboard_layout");
            s.KeyboardLayout =
                PetKeyboardLayouts.Normalize(layoutRaw);
            if (layoutRaw != "" &&
                s.KeyboardLayout !=
                    layoutRaw.ToLowerInvariant())
                warnings?.Add("config: invalid [pet] " +
                    "keyboard_layout '" + layoutRaw +
                    "', using qwerty");
            s.KeyboardProbability = Num(
                "keyboard_probability",
                s.KeyboardProbability);
            s.KeyboardCooldownSec = Num(
                "keyboard_cooldown_sec",
                s.KeyboardCooldownSec);
            s.KeyboardIdleSec = Num(
                "keyboard_idle_sec",
                s.KeyboardIdleSec);
            s.KeyboardMaxSec = Num(
                "keyboard_max_sec", s.KeyboardMaxSec);
            s.KeyboardBurstKeys = (int)Num(
                "keyboard_burst_keys",
                s.KeyboardBurstKeys);
            s.KeyboardBurstWindowMs = Num(
                "keyboard_burst_window_ms",
                s.KeyboardBurstWindowMs);
            s.KeyboardMorphMs = Num(
                "keyboard_morph_ms",
                s.KeyboardMorphMs);
            s.KeyboardPressMs = Num(
                "keyboard_press_ms",
                s.KeyboardPressMs);
            s.KeyboardBrightness = Num(
                "keyboard_brightness",
                s.KeyboardBrightness);
            return s;
        }

        public static Dictionary<string, double>
            ParseActionWeights(string? raw)
        {
            var outv = new Dictionary<string, double>();
            if (string.IsNullOrWhiteSpace(raw))
                return outv;
            var known = new HashSet<string>();
            foreach (var b in PetBehaviors.All)
                known.Add(b.Id);
            foreach (var part in raw.Split(','))
            {
                var kv = part.Split('=');
                if (kv.Length != 2) continue;
                var id = kv[0].Trim();
                if (!known.Contains(id)) continue;
                if (!double.TryParse(kv[1].Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var mult) ||
                    !double.IsFinite(mult)) continue;
                mult = Math.Round(
                    PetMath.Clamp(mult, 0, 300));
                if (mult != 100) outv[id] = mult;
            }
            return outv;
        }

        public static string FormatActionWeights(
            IReadOnlyDictionary<string, double> weights)
        {
            var parts = new List<string>();
            foreach (var b in PetBehaviors.All)
                if (weights.TryGetValue(b.Id, out var v) &&
                    v != 100)
                    parts.Add(b.Id + "=" +
                        Math.Round(PetMath.Clamp(v, 0, 300))
                            .ToString(
                                CultureInfo
                                    .InvariantCulture));
            return string.Join(",", parts);
        }
    }
}
