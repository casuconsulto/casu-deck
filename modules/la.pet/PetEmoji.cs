using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CasuDeck.LaPet
{
    // emoji-form (oz dec 31 2026, slice 6 part 1):
    // parametric act emoji-form(emoji, mode, fill,
    // hold, scale) over a data registry -- codepoint,
    // category, weight, exclusions per entry, in the
    // shared pet-registry.json "emoji" section.
    // silhouettes and density targets are sampled at
    // runtime from the rendered emoji's alpha
    // (PetEmojiBitmap), never hand-authored per emoji.
    // an emoji the host font cannot render is excluded
    // at load, never faked: sampling draws only from
    // the renderable pool, a pinned unrenderable emoji
    // refuses the act by name.
    //
    // modes: become (density field re-targets cat ->
    // emoji silhouette, hold, back), build (cat stays,
    // sheds elements assembling into the emoji beside
    // him, hold as a monument, dissolve), mosaic
    // (silhouette filled one layer deep, clipped).
    // fills compose with every mode: self (tiny same
    // emoji, full color), other (other emoji, full
    // color, category-matched), glyphs (his palette).
    // mode/fill are weighted choice params, mosaic
    // heaviest; each pinnable (editor slider with a
    // "sampled" sentinel, or dispatch
    // pet-preview-act:emoji-form?emoji=1F431,
    // mode=mosaic,fill=self).
    public sealed class PetEmojiEntry
    {
        public int Codepoint;
        public string Category = "";
        public double Weight = 1;
        // modes/fills this entry never takes
        public string[] Exclusions =
            Array.Empty<string>();
        public string CodepointHex =>
            Codepoint.ToString("X",
                CultureInfo.InvariantCulture);
        public string Text =>
            char.ConvertFromUtf32(Codepoint);
        public bool Excludes(string modeOrFill) =>
            Exclusions.Contains(modeOrFill);
    }

    public static class PetEmojiRegistry
    {
        public const string ActId = "emoji-form";
        public static readonly string[] Modes =
            { "become", "build", "mosaic" };
        public static readonly string[] Fills =
            { "self", "other", "glyphs" };

        // registry validation: bad data refuses load
        // loudly, same adapter discipline as acts
        public static void Validate(
            IReadOnlyList<PetEmojiEntry> entries)
        {
            if (entries.Count == 0)
                throw new InvalidOperationException(
                    "pet emoji registry is empty");
            var seen = new HashSet<int>();
            foreach (var e in entries)
            {
                string Fail(string why) =>
                    "pet emoji " + e.CodepointHex +
                    ": " + why;
                if (e.Codepoint < 0x2000 ||
                    e.Codepoint > 0x1FAFF ||
                    e.Codepoint is >= 0xD800 and
                        <= 0xDFFF)
                    throw new InvalidOperationException(
                        Fail("codepoint outside " +
                             "single-scalar emoji range"));
                if (!seen.Add(e.Codepoint))
                    throw new InvalidOperationException(
                        Fail("duplicate codepoint"));
                if (e.Category == "")
                    throw new InvalidOperationException(
                        Fail("empty category"));
                if (!double.IsFinite(e.Weight) ||
                    e.Weight <= 0)
                    throw new InvalidOperationException(
                        Fail("weight must be positive"));
                foreach (var x in e.Exclusions)
                    if (!Modes.Contains(x) &&
                        !Fills.Contains(x))
                        throw new
                            InvalidOperationException(
                            Fail("unknown exclusion '" +
                                 x + "'"));
                if (Modes.All(m => e.Excludes(m)))
                    throw new InvalidOperationException(
                        Fail("excludes every mode"));
                if (Fills.All(f => e.Excludes(f)))
                    throw new InvalidOperationException(
                        Fail("excludes every fill"));
            }
        }

        // weighted sample from the renderable pool;
        // mode/fill constraints filter exclusions.
        // null when nothing renderable qualifies --
        // the act then refuses, never fakes a shape.
        public static PetEmojiEntry? Sample(
            IReadOnlyList<PetEmojiEntry> pool,
            Func<double> rng,
            string? mode = null, string? fill = null)
        {
            var eligible = pool.Where(e =>
                (mode == null || !e.Excludes(mode)) &&
                (fill == null || !e.Excludes(fill)))
                .ToList();
            if (eligible.Count == 0) return null;
            var total = eligible.Sum(e => e.Weight);
            var roll = PetMath.Clamp01(rng()) * total;
            foreach (var e in eligible)
            {
                roll -= e.Weight;
                if (roll <= 0) return e;
            }
            return eligible[eligible.Count - 1];
        }

        // fill=other pool: category-matched set
        // (food from food, faces from faces), self
        // excluded, renderable only. empty when the
        // category has no other renderable entry --
        // caller falls back to self, named in log.
        public static List<PetEmojiEntry> FillPool(
            IReadOnlyList<PetEmojiEntry> renderable,
            PetEmojiEntry self) =>
            renderable.Where(e =>
                e.Category == self.Category &&
                e.Codepoint != self.Codepoint)
                .ToList();

        // pinned emoji value -> entry: hex codepoint
        // ("1F431", "U+1F431") or the emoji itself.
        // null when not in the registry at all.
        public static PetEmojiEntry? ResolvePinned(
            IReadOnlyList<PetEmojiEntry> entries,
            string value)
        {
            var v = value.Trim();
            if (v.StartsWith("U+",
                    StringComparison.OrdinalIgnoreCase))
                v = v.Substring(2);
            if (int.TryParse(v,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var cp))
                return entries.FirstOrDefault(
                    e => e.Codepoint == cp);
            return entries.FirstOrDefault(
                e => e.Text == value.Trim());
        }
    }

    // resolved emoji-form instance: which emoji,
    // which mode/fill, after pinned/explicit/sampled
    // layers and exclusion constraints.
    public sealed class PetEmojiForm
    {
        public PetEmojiEntry Entry = null!;
        public string Mode = "mosaic";
        public string Fill = "glyphs";
        public bool EmojiPinned;
    }

    public static class PetEmojiResolve
    {
        // resolve emoji+mode+fill together: exclusions
        // couple them, so sampling order matters.
        // pinned/explicit mode or fill constrains the
        // emoji sample; a sampled mode/fill that the
        // chosen emoji excludes resamples from the
        // allowed options; a pinned combination the
        // emoji excludes refuses loudly. renderable =
        // host-font-probed pool; all = registry (pin
        // validation). returns null when no renderable
        // emoji qualifies (act refuses, never faked);
        // a pinned-but-unrenderable emoji resolves
        // here and the caller refuses it by name.
        public static PetEmojiForm? Resolve(
            PetBehavior act,
            IReadOnlyDictionary<string, string>?
                pinned,
            IReadOnlyDictionary<string, string>?
                explicitParams,
            Func<double> rng,
            IReadOnlyList<PetEmojiEntry> renderable,
            IReadOnlyList<PetEmojiEntry> all)
        {
            string? Layer(string key) =>
                explicitParams != null &&
                explicitParams.TryGetValue(key,
                    out var x) ? x
                : pinned != null &&
                  pinned.TryGetValue(key, out var p)
                    ? p : null;
            var modePin = Layer("mode");
            var fillPin = Layer("fill");
            var emojiPin = Layer("emoji");
            PetActParams.CheckedChoice(act, "mode",
                modePin);
            PetActParams.CheckedChoice(act, "fill",
                fillPin);

            PetEmojiEntry? entry;
            if (emojiPin != null)
            {
                entry = PetEmojiRegistry
                    .ResolvePinned(all, emojiPin)
                    ?? throw new
                        InvalidOperationException(
                        "pet act " + act.Id +
                        " param emoji: '" + emojiPin +
                        "' is not in the emoji " +
                        "registry");
                if (modePin != null &&
                    entry.Excludes(modePin))
                    throw new InvalidOperationException(
                        "pet act " + act.Id +
                        ": emoji " +
                        entry.CodepointHex +
                        " excludes mode " + modePin);
                if (fillPin != null &&
                    entry.Excludes(fillPin))
                    throw new InvalidOperationException(
                        "pet act " + act.Id +
                        ": emoji " +
                        entry.CodepointHex +
                        " excludes fill " + fillPin);
            }
            else
            {
                entry = PetEmojiRegistry.Sample(
                    renderable, rng, modePin, fillPin);
                if (entry == null) return null;
            }

            var mode = modePin ?? SampleChoice(act,
                "mode", rng,
                v => !entry.Excludes(v));
            var fill = fillPin ?? SampleChoice(act,
                "fill", rng,
                v => !entry.Excludes(v));
            return new PetEmojiForm
            {
                Entry = entry,
                Mode = mode,
                Fill = fill,
                EmojiPinned = emojiPin != null,
            };
        }

        private static string SampleChoice(
            PetBehavior act, string key,
            Func<double> rng,
            Func<string, bool> allowed)
        {
            var spec = act.Params.FirstOrDefault(
                ps => ps.Key == key)
                ?? throw new InvalidOperationException(
                    "pet act " + act.Id +
                    " has no param " + key);
            var options = spec.Options
                .Where(o => allowed(o.Value)).ToList();
            if (options.Count == 0)
                throw new InvalidOperationException(
                    "pet act " + act.Id + " param " +
                    key + ": every option excluded");
            var total = options.Sum(o => o.Weight);
            var roll = PetMath.Clamp01(rng()) * total;
            foreach (var o in options)
            {
                roll -= o.Weight;
                if (roll <= 0) return o.Value;
            }
            return options[options.Count - 1].Value;
        }
    }

    // alpha-sampled silhouette: density grid over
    // the rendered emoji, nx/ny in -1..1. pure --
    // bitmap acquisition lives in PetEmojiBitmap.
    public sealed class PetEmojiAlpha
    {
        public int Cols;
        public int Rows;
        public double[] Density =
            Array.Empty<double>();
        // fraction of pixels with any ink
        public double Coverage;

        public double DensityAt(double nx, double ny)
        {
            if (Cols == 0 || Rows == 0) return 0;
            var fx = (nx + 1) / 2 * Cols - 0.5;
            var fy = (ny + 1) / 2 * Rows - 0.5;
            var x0 = (int)Math.Floor(fx);
            var y0 = (int)Math.Floor(fy);
            var tx = fx - x0;
            var ty = fy - y0;
            double At(int x, int y) =>
                x < 0 || y < 0 || x >= Cols ||
                y >= Rows
                    ? 0
                    : Density[y * Cols + x];
            return At(x0, y0) * (1 - tx) * (1 - ty) +
                   At(x0 + 1, y0) * tx * (1 - ty) +
                   At(x0, y0 + 1) * (1 - tx) * ty +
                   At(x0 + 1, y0 + 1) * tx * ty;
        }

        // bgra32 pixels (premultiplied or straight;
        // alpha is what matters) -> box-downsampled
        // density grid. fallback discipline: empty
        // or solid alpha is not a silhouette --
        // Renderable() says so and the entry is
        // excluded, never faked.
        public static PetEmojiAlpha FromBgra(
            byte[] pixels, int width, int height,
            int cols = 32)
        {
            var rows = Math.Max(1,
                (int)Math.Round(cols *
                    (double)height / Math.Max(1, width)));
            var grid = new double[cols * rows];
            long ink = 0;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var a = pixels[(y * width + x) * 4 + 3];
                if (a > 16) ink++;
                var gx = Math.Min(cols - 1,
                    x * cols / Math.Max(1, width));
                var gy = Math.Min(rows - 1,
                    y * rows / Math.Max(1, height));
                grid[gy * cols + gx] += a / 255.0;
            }
            var cellPx = Math.Max(1.0,
                (double)width * height /
                (cols * rows));
            for (var i = 0; i < grid.Length; i++)
                grid[i] = PetMath.Clamp01(
                    grid[i] / cellPx);
            return new PetEmojiAlpha
            {
                Cols = cols,
                Rows = rows,
                Density = grid,
                Coverage = width * height == 0
                    ? 0
                    : (double)ink / (width * height),
            };
        }

        // a silhouette has some ink and some air.
        // near-empty = missing glyph rendered as
        // nothing; near-solid = fallback box/slab.
        public bool Renderable =>
            Coverage is > 0.015 and < 0.97 &&
            Density.Any(d => d > 0.5);

        // mean absolute grid difference: near-zero
        // against the host's .notdef (tofu) reference
        // means this entry rendered as tofu.
        public double Diff(PetEmojiAlpha other)
        {
            if (Cols != other.Cols ||
                Rows != other.Rows)
                return 1;
            var sum = 0.0;
            for (var i = 0; i < Density.Length; i++)
                sum += Math.Abs(Density[i] -
                                other.Density[i]);
            return sum / Density.Length;
        }
    }

    // act phase math, pure so tests pin it.
    public static class PetEmojiPhase
    {
        public const int MorphMs = 700;

        // become/mosaic morph weight: ease in, hold
        // plateau, ease out. reduced motion holds a
        // static form (existing rule: static or skip;
        // emoji-form holds static, no travel).
        public static double MorphWeight(
            double progress, int holdMs, int durMs,
            bool reducedMotion)
        {
            if (reducedMotion) return 1;
            if (durMs <= 0) return 0;
            var t = progress * durMs;
            var inMs = Math.Min(MorphMs,
                Math.Max(1, (durMs - holdMs) / 2));
            if (t < inMs)
                return Ease(t / inMs);
            if (t > durMs - inMs)
                return Ease((durMs - t) / inMs);
            return 1;
        }

        // build assembly: elements shed and assemble
        // over the first stretch, hold, dissolve over
        // the last. returns (assemble 0..1, dissolve
        // 0..1). reduced motion: assembled, static,
        // no shed flight and no dissolve fall.
        public static (double Assemble, double Dissolve)
            Build(double progress, bool reducedMotion)
        {
            if (reducedMotion) return (1, 0);
            var assemble = Ease(
                PetMath.Clamp01(progress / 0.35));
            var dissolve = Ease(PetMath.Clamp01(
                (progress - 0.75) / 0.25));
            return (assemble, dissolve);
        }

        private static double Ease(double t)
        {
            t = PetMath.Clamp01(t);
            return t * t * (3 - 2 * t);
        }
    }

    // expected sightings/hour at defaults, same
    // model the terrarium hud reports: decision
    // cycle = mean act duration + mean idle pause,
    // share = weight/total, capped by cooldown.
    // desktop pool = idle acts the desktop sampler
    // can pick (core list; perch/examine run on
    // their own maybe-paths) + chains.
    public static class PetSightings
    {
        public static double PerHour(
            IReadOnlyList<PetBehavior> acts,
            IReadOnlyList<PetChainDef> chains,
            string actId, bool gravity = false,
            bool wrap = false)
        {
            var pool = acts.Where(a =>
                    a.Triggers.Contains("idle") &&
                    !a.OutOfCage &&
                    (a.Pages.Length == 0 ||
                     a.Pages.Contains("hub")) &&
                    (gravity || a.Id is not
                        ("cat-fall" or "cat-climb")) &&
                    (wrap || a.Id != "cat-wrap"))
                .Select(a => (a.Id, a.Weight,
                    Dur: a.DurMs, a.CooldownMs))
                .Concat(chains.Select(c =>
                    (c.Id, c.Weight, Dur: 3000,
                        c.CooldownMs)))
                .ToList();
            var total = pool.Sum(p => p.Weight);
            var meanDur = pool.Sum(p =>
                p.Dur * p.Weight) / total;
            var cycles = 3600000 / (meanDur + 6500);
            var hit = pool.First(p => p.Id == actId);
            var raw = cycles * hit.Weight / total;
            var cap = hit.CooldownMs > 0
                ? 3600000.0 / hit.CooldownMs
                : double.PositiveInfinity;
            return Math.Min(raw, cap);
        }
    }
}
