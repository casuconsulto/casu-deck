using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Laplaya.Core.Player
{
    // 343 infinity-engine embed contract (oz dec 15 2026).
    // hosting was never the blocker -- the configured
    // [viz343] origin serves the chrome-less embed fine;
    // wpf simply had no
    // webview to put it in. webview2 hosts it in-window now,
    // this class owns the pure parts: options, url, the
    // postMessage shapes, and converting daemon analysis
    // bands into the analyser-style byte bins the engine
    // eats. browser remains the fallback when the webview2
    // runtime is missing or navigation fails.
    public sealed class Embed343Options
    {
        // [viz343] origin (config layer owns the default)
        public string Origin { get; set; } =
            ConfigResolver.DefaultViz343Origin;
        public const double MinSensitivity = 0.05;
        public const double MaxSensitivity = 2.5;

        // fallback until the embed's ready event advertises
        // its own list (same fallback the web player uses)
        public static readonly (string Id, string Label)[] DefaultModes =
        {
            ("pulse", "pulse"), ("spectrum", "spectrum"),
            ("beat", "beat"), ("calm", "calm"), ("off", "off"),
        };

        public static readonly string[] MouseModes =
        {
            "off", "smear", "xray", "ripple",
            "brush-ascii", "brush-chroma", "brush-scanlines",
            "brush-jpeg", "brush-dither", "brush-pixelsort",
            "brush-vhs", "brush-crt", "brush-bitcrush",
            "brush-slitscan",
        };

        public string Reactivity { get; set; } = "pulse";
        public double Sensitivity { get; set; } = 0.6;
        public bool AutoVj { get; set; } = true;
        public string Mouse { get; set; } = "off";

        public Embed343Options Normalized()
        {
            var o = new Embed343Options
            {
                Origin = ConfigResolver.NormalizeOrigin(Origin) is
                    { Length: > 0 } origin
                    ? origin : ConfigResolver.DefaultViz343Origin,
                Reactivity = Clean(Reactivity, "pulse"),
                Sensitivity = Math.Max(MinSensitivity,
                    Math.Min(MaxSensitivity,
                        double.IsFinite(Sensitivity) ? Sensitivity : 0.6)),
                AutoVj = AutoVj,
                Mouse = Array.IndexOf(MouseModes, Clean(Mouse, "off")) >= 0
                    ? Clean(Mouse, "off") : "off",
            };
            return o;
        }

        private static string Clean(string? value, string fallback)
        {
            var v = (value ?? "").Trim().ToLowerInvariant();
            if (v.Length == 0 || v.Length > 32) return fallback;
            foreach (var c in v)
                if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_'))
                    return fallback;
            return v;
        }

        // first load carries options in the url so they apply
        // before any postMessage can arrive (web player rule);
        // later changes go over `set`, never a reload -- the
        // embed's image library is not free to refetch.
        // embed.html directly, not /embed/ (oz dec 17 2026, same
        // change as the web player): the pretty path is a
        // vercel.json rewrite a deploy-set omission dropped --
        // /embed/ 404s live while embed.html stays 200, and
        // vercel deploys are fair-use blocked so the rewrite
        // cannot be restored from here. the file is the contract.
        public string Url()
        {
            var o = Normalized();
            return o.Origin + "/embed.html?embed=1" +
                "&autovj=" + (o.AutoVj ? "1" : "0") +
                "&mouse=" + Uri.EscapeDataString(o.Mouse) +
                "&reactivity=" + Uri.EscapeDataString(o.Reactivity) +
                "&sensitivity=" + o.Sensitivity.ToString("0.00",
                    CultureInfo.InvariantCulture);
        }

        public string SetMessageJson()
        {
            var o = Normalized();
            return new JsonObject
            {
                ["type"] = "343-viz",
                ["cmd"] = "set",
                ["reactivity"] = o.Reactivity,
                ["sensitivity"] = Math.Round(o.Sensitivity, 3),
                ["autovj"] = o.AutoVj ? 1 : 0,
                ["mouse"] = o.Mouse,
            }.ToJsonString();
        }

        public static Embed343Options FromIni(
            IDictionary<string, string> values)
        {
            var o = new Embed343Options();
            if (values.TryGetValue("origin", out var org)) o.Origin = org;
            if (values.TryGetValue("reactivity", out var r)) o.Reactivity = r;
            if (values.TryGetValue("mouse", out var m)) o.Mouse = m;
            if (values.TryGetValue("sensitivity", out var s) &&
                double.TryParse(s, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var sens))
                o.Sensitivity = sens;
            if (values.TryGetValue("autovj", out var a))
                o.AutoVj = a != "0" && !a.Equals("false",
                    StringComparison.OrdinalIgnoreCase);
            return o.Normalized();
        }

        public IEnumerable<(string Section, string Key, string? Value)>
            ToIni()
        {
            var o = Normalized();
            yield return ("viz343", "reactivity", o.Reactivity);
            yield return ("viz343", "sensitivity",
                o.Sensitivity.ToString("0.00",
                    CultureInfo.InvariantCulture));
            yield return ("viz343", "autovj", o.AutoVj ? "1" : "0");
            yield return ("viz343", "mouse", o.Mouse);
        }
    }

    public static class Embed343Feed
    {
        public const int BinCount = 128;

        // daemon bands are log-spaced dB (20hz-20khz); the
        // engine expects analyser getByteFrequencyData shape:
        // 128 linear bins 0..nyquist, byte magnitude. resample
        // by frequency (log interpolation between band
        // centers) so the engine's bass/mid/treble fractions
        // mean the same thing they mean from the web player,
        // and map -72db..0db onto 0..255 (silence reads 0).
        // post-eq bands only: actual output, like the eq
        // background.
        public static byte[] Bins(AnalysisFrame frame)
        {
            var bins = new byte[BinCount];
            if (frame == null || frame.PostDb.Length == 0)
                return bins;
            double nyquist = Math.Max(1000, frame.SampleRate / 2.0);
            for (int i = 0; i < BinCount; i++)
            {
                double hz = (i + 0.5) / BinCount * nyquist;
                double db = DbAt(frame, hz);
                double ratio = frame.DbToRatio(db);
                bins[i] = (byte)Math.Round(ratio * 255);
            }
            return bins;
        }

        private static double DbAt(AnalysisFrame frame, double hz)
        {
            var bands = frame.PostDb;
            if (bands.Length == 1) return bands[0];
            if (hz <= frame.BandCenterFreq(0)) return bands[0];
            int last = bands.Length - 1;
            if (hz >= frame.BandCenterFreq(last)) return bands[last];
            // position on the log axis, fractional band index
            double ratio = Math.Log(hz / frame.FreqMin) /
                Math.Log(frame.FreqMax / frame.FreqMin);
            double pos = ratio * last;
            int lo = Math.Max(0, Math.Min(last - 1, (int)Math.Floor(pos)));
            double frac = pos - lo;
            return bands[lo] + (bands[lo + 1] - bands[lo]) * frac;
        }

        public static string AudioMessageJson(AnalysisFrame frame)
        {
            var bins = Bins(frame);
            var data = new JsonArray();
            foreach (var b in bins) data.Add((int)b);
            return new JsonObject
            {
                ["type"] = "343-viz",
                ["cmd"] = "audio",
                ["data"] = data,
            }.ToJsonString();
        }

        public static string BurstMessageJson() => new JsonObject
        {
            ["type"] = "343-viz",
            ["cmd"] = "burst",
        }.ToJsonString();

        // parse an embed -> host event (ready/error). ready
        // advertises reactivity modes; anything else is
        // ignored, never trusted beyond display strings.
        public static bool TryParseEvent(string? json, out string ev,
            out List<(string Id, string Label)> modes,
            out string message)
        {
            ev = "";
            message = "";
            modes = new List<(string, string)>();
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return false;
                if (!root.TryGetProperty("type", out var t) ||
                    t.GetString() != "343-viz") return false;
                ev = root.TryGetProperty("event", out var e)
                    ? e.GetString() ?? "" : "";
                if (ev == "") return false;
                message = root.TryGetProperty("message", out var m)
                    ? m.GetString() ?? "" : "";
                if (root.TryGetProperty("reactivity", out var list) &&
                    list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in list.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        var id = item.TryGetProperty("id", out var idEl)
                            ? idEl.GetString() ?? "" : "";
                        var label = item.TryGetProperty("label", out var lEl)
                            ? lEl.GetString() ?? id : id;
                        if (id.Length > 0 && id.Length <= 32)
                            modes.Add((id, label));
                    }
                }
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        // only the configured embed origin may navigate the
        // webview; anything else is the browser fallback's
        // business. host allowlist derives from [viz343]
        // origin (https only, same as before).
        public static bool IsEmbedUrl(string? url,
            string? origin = null)
        {
            var allowed = ConfigResolver.NormalizeOrigin(
                origin ?? ConfigResolver.DefaultViz343Origin);
            return allowed != "" &&
                Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                uri.Scheme == Uri.UriSchemeHttps &&
                Uri.TryCreate(allowed, UriKind.Absolute,
                    out var allowedUri) &&
                uri.Host.Equals(allowedUri.Host,
                    StringComparison.OrdinalIgnoreCase) &&
                uri.Port == allowedUri.Port;
        }
    }
}
