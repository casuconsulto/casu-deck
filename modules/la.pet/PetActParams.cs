using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CasuDeck.LaPet
{
    // parametric acts (oz dec 27 2026, specs
    // la-pet-parametric-modalities slice 1): a
    // registry act may declare parameters (key,
    // kind, range, default, optional narrower
    // sample range); an act instance is
    // (act, params). sampling fills params from
    // the sample range, preview/dispatch may set
    // them explicitly, the behaviour editor may
    // pin them (pinned beats sampled, explicit
    // beats pinned). unknown keys, unknown kinds
    // and out-of-range values refuse loudly --
    // same adapter discipline as the registry.
    //
    // parameter kinds are an open set: handlers
    // live in a dispatch table populated by
    // declaration, never a hardcoded switch at
    // call sites. a kind handler validates a
    // spec and normalizes a value.
    public sealed class PetParamSpec
    {
        public string Key = "";
        public string Kind = "number";
        public double Min;
        public double Max;
        public double Default;
        // sampling range; NaN = use Min/Max
        public double SampleMin = double.NaN;
        public double SampleMax = double.NaN;
        public double EffSampleMin =>
            double.IsNaN(SampleMin) ? Min : SampleMin;
        public double EffSampleMax =>
            double.IsNaN(SampleMax) ? Max : SampleMax;
    }

    public static class PetActParams
    {
        private sealed class KindHandler
        {
            public Func<PetParamSpec, string?>
                ValidateSpec = _ => null;
            public Func<PetParamSpec, double, double>
                Normalize = (_, v) => v;
        }

        private static string? RangeCheck(
            PetParamSpec s)
        {
            if (!double.IsFinite(s.Min) ||
                !double.IsFinite(s.Max) ||
                !double.IsFinite(s.Default))
                return "non-finite range/default";
            if (s.Max < s.Min)
                return "max < min";
            if (s.Default < s.Min ||
                s.Default > s.Max)
                return "default outside range";
            if (s.EffSampleMin < s.Min ||
                s.EffSampleMax > s.Max ||
                s.EffSampleMax < s.EffSampleMin)
                return "sample range outside range";
            return null;
        }

        // dispatch table: new parameter kinds
        // register here, call sites never switch
        private static readonly Dictionary<string,
            KindHandler> Kinds = new()
            {
                ["number"] = new KindHandler
                {
                    ValidateSpec = RangeCheck,
                },
                ["integer"] = new KindHandler
                {
                    ValidateSpec = RangeCheck,
                    Normalize = (_, v) =>
                        Math.Round(v),
                },
                // degrees; range is the legal arc,
                // no wrap-normalization (a bat
                // angle of 370 is a data error,
                // not 10)
                ["angle"] = new KindHandler
                {
                    ValidateSpec = s =>
                        RangeCheck(s) ??
                        (s.Min < -360 || s.Max > 360
                            ? "angle range past " +
                              "+-360"
                            : null),
                },
            };

        public static bool KnownKind(string kind) =>
            Kinds.ContainsKey(kind);

        // validate one act's declared params;
        // throws naming act + key + reason
        public static void ValidateSpecs(
            PetBehavior act)
        {
            var seen = new HashSet<string>();
            foreach (var s in act.Params)
            {
                string Fail(string why) =>
                    "pet act " + act.Id + " param " +
                    s.Key + ": " + why;
                if (s.Key == "")
                    throw new InvalidOperationException(
                        Fail("empty key"));
                if (!seen.Add(s.Key))
                    throw new InvalidOperationException(
                        Fail("duplicate key"));
                if (!Kinds.TryGetValue(s.Kind,
                        out var handler))
                    throw new InvalidOperationException(
                        Fail("unknown kind '" +
                            s.Kind + "'"));
                var err = handler.ValidateSpec(s);
                if (err != null)
                    throw new InvalidOperationException(
                        Fail(err));
            }
        }

        // resolve instance params: defaults, then
        // pinned (editor), then explicit
        // (preview/dispatch); any layer naming an
        // undeclared key or out-of-range value
        // throws. sampled values fill whatever
        // no layer pinned, when rng is given.
        public static Dictionary<string, double>
            Resolve(PetBehavior act,
                IReadOnlyDictionary<string, double>?
                    pinned = null,
                IReadOnlyDictionary<string, double>?
                    explicitParams = null,
                Func<double>? rng = null)
        {
            ValidateSpecs(act);
            var byKey = act.Params.ToDictionary(
                s => s.Key);
            var values = new Dictionary<string,
                double>();
            foreach (var s in act.Params)
                values[s.Key] = rng != null
                    ? Sample(s, rng)
                    : s.Default;
            Apply(act, byKey, values, pinned,
                "pinned");
            Apply(act, byKey, values,
                explicitParams, "explicit");
            return values;
        }

        private static void Apply(PetBehavior act,
            Dictionary<string, PetParamSpec> byKey,
            Dictionary<string, double> values,
            IReadOnlyDictionary<string, double>?
                layer, string layerName)
        {
            if (layer == null) return;
            foreach (var kv in layer)
            {
                if (!byKey.TryGetValue(kv.Key,
                        out var spec))
                    throw new InvalidOperationException(
                        "pet act " + act.Id + ": " +
                        layerName + " param '" +
                        kv.Key + "' is not declared");
                values[kv.Key] = Checked(act, spec,
                    kv.Value, layerName);
            }
        }

        public static double Checked(
            PetBehavior act, PetParamSpec spec,
            double value, string layerName)
        {
            if (!double.IsFinite(value) ||
                value < spec.Min ||
                value > spec.Max)
                throw new InvalidOperationException(
                    "pet act " + act.Id + " param " +
                    spec.Key + ": " + layerName +
                    " value " + value.ToString(
                        CultureInfo.InvariantCulture) +
                    " outside " + spec.Min + ".." +
                    spec.Max);
            return Kinds[spec.Kind].Normalize(
                spec, value);
        }

        public static double Sample(PetParamSpec s,
            Func<double> rng)
        {
            var lo = s.EffSampleMin;
            var hi = s.EffSampleMax;
            var v = lo + PetMath.Clamp01(rng()) *
                (hi - lo);
            return Kinds[s.Kind].Normalize(s, v);
        }

        // dispatch encoding: key=value,key=value
        // (preview action suffix). parse refuses
        // malformed pairs loudly; range/key
        // validation happens in Resolve.
        public static Dictionary<string, double>
            ParseEncoded(string encoded)
        {
            var values = new Dictionary<string,
                double>();
            if (encoded == "") return values;
            foreach (var part in encoded.Split(','))
            {
                var kv = part.Split('=');
                if (kv.Length != 2 ||
                    kv[0].Trim() == "" ||
                    !double.TryParse(kv[1].Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var v) ||
                    !double.IsFinite(v))
                    throw new InvalidOperationException(
                        "bad act param '" + part +
                        "' (want key=value)");
                values[kv[0].Trim()] = v;
            }
            return values;
        }

        public static string Encode(
            IReadOnlyDictionary<string, double>
                values) => string.Join(",",
            values.OrderBy(kv => kv.Key,
                    StringComparer.Ordinal)
                .Select(kv => kv.Key + "=" +
                    kv.Value.ToString("0.###",
                        CultureInfo
                            .InvariantCulture)));
    }

    // bat-toy(strength, angle) impulse + windup
    // (slice 1): strength 0..100 scales both the
    // toy impulse and the paw windup pose, so a
    // barely-touch and a full send neither move
    // nor animate the same. angle is launch
    // degrees above horizontal; direction sign
    // is the cat-to-toy side. pure, tests pin
    // the ends of the range.
    public static class PetBatToy
    {
        public const string ActId = "bat-toy";
        // legacy ids that resolve to bat-toy
        public const string LegacyActId =
            "cat-knock-toy";

        public static double Speed(double strength)
        {
            var s = PetMath.Clamp01(
                strength / 100);
            // barely-touch nudge .. full send;
            // ease-in so the low end stays gentle
            return 50 + 850 * s * s;
        }

        public static (double Vx, double Vy)
            Impulse(double strength, double angleDeg,
                double dirSign)
        {
            var speed = Speed(strength);
            var rad = angleDeg * Math.PI / 180;
            var dir = dirSign < 0 ? -1 : 1;
            return (dir * Math.Cos(rad) * speed,
                -Math.Sin(rad) * speed);
        }

        // windup pose scale: paw pull-back and
        // arch grow with strength
        public static double Windup(
            double strength) =>
            0.35 + 0.65 * PetMath.Clamp01(
                strength / 100);
    }

    // cursor-reactive bat gate (slice 1):
    // cursor near + moving gives cat-bat-cursor
    // a chance outside the idle pool, rate-
    // limited, and never fighting the user --
    // suppressed while a mouse button is down,
    // during passkey ceremony, fullscreen-hide
    // or overlay-summon hide (window hidden),
    // under reduced motion, or when the editor
    // disabled the act. pure decision, shell
    // supplies live state + roll.
    public sealed class PetCursorBatContext
    {
        public bool Enabled = true;
        public bool ReducedMotion;
        public bool MouseButtonDown;
        public bool CeremonyActive;
        public bool FullscreenHidden;
        public bool WindowHidden;
        public bool AlreadyBatting;
        public bool ExclusiveRunning;
        public double CursorDistDip;
        public double PetSizeDip = 160;
        public double CursorSpeedDipSec;
        public long NowMs;
        public long LastReactiveMs;
        public double Roll;
    }

    public static class PetCursorBat
    {
        public const long RateLimitMs = 12000;
        // per 100ms frame-loop check (dec 28:
        // was 0.30 per 1s SlowTick check, which
        // needed near+moving to coincide with
        // that instant -- batting read invisible)
        public const double Chance = 0.08;
        // near = within this many pet widths
        public const double NearWidths = 3.2;
        public const double MinSpeedDipSec = 90;

        public static bool Decide(
            PetCursorBatContext c)
        {
            if (!c.Enabled || c.ReducedMotion ||
                c.MouseButtonDown ||
                c.CeremonyActive ||
                c.FullscreenHidden ||
                c.WindowHidden ||
                c.AlreadyBatting ||
                c.ExclusiveRunning)
                return false;
            if (c.LastReactiveMs > 0 &&
                c.NowMs - c.LastReactiveMs <
                    RateLimitMs)
                return false;
            if (c.CursorDistDip >
                    c.PetSizeDip * NearWidths)
                return false;
            if (c.CursorSpeedDipSec <
                    MinSpeedDipSec)
                return false;
            return c.Roll < Chance;
        }
    }
}
