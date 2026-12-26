using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLay
{
    // pure overlay state math (oz dec 25 2026
    // spec, docs/la-lay.md): tenant ordering,
    // element identity, per-element geometry
    // placement + ini shape, exclusive-fullscreen
    // verdict. no wpf types here -- the window and
    // module own the live surfaces, this owns the
    // decisions tests can pin without a desktop.
    internal static class LayState
    {
        // tenant order matches the generated
        // lay.<tenant> commands (shell-composed,
        // alphabetical by module id) so tabs and
        // palette rows never disagree. elements
        // keep snapshot (registration) order within
        // a tenant: summon lands on the first.
        public static List<string> Tenants(
            IReadOnlyList<OverlayElementSnapshot>
                elements) =>
            elements
                .Select(e => e.TenantModuleId)
                .Distinct(StringComparer
                    .OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer
                    .OrdinalIgnoreCase)
                .ToList();

        public static OverlayElementSnapshot?
            FirstElement(
                IReadOnlyList<OverlayElementSnapshot>
                    elements, string tenant) =>
            elements.FirstOrDefault(e =>
                string.Equals(e.TenantModuleId,
                    tenant,
                    StringComparison
                        .OrdinalIgnoreCase));

        // surface identity: a tenant swap is the
        // same element id at a new generation and
        // the hosted surface must be rebuilt, never
        // carried across generations.
        public static string SurfaceKey(
            OverlayElementSnapshot entry) =>
            entry.TenantModuleId + "|" +
            entry.Generation + "|" +
            entry.Element.Id;

        // summon target resolution: explicit tenant
        // wins, then last tenant if still
        // registered, then first tenant, then ""
        // (empty state).
        public static string ResolveTenant(
            IReadOnlyList<OverlayElementSnapshot>
                elements, string? wanted,
            string? lastTenant)
        {
            var tenants = Tenants(elements);
            if (tenants.Count == 0) return "";
            foreach (var candidate in new[]
                     { wanted, lastTenant })
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;
                var hit = tenants.FirstOrDefault(t =>
                    string.Equals(t, candidate,
                        StringComparison
                            .OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            return tenants[0];
        }

        // next/prev tenant cycling over the tab
        // order, wrapping. current missing (drained
        // under us) lands on the first tenant.
        public static string CycleTenant(
            IReadOnlyList<OverlayElementSnapshot>
                elements, string current, int step)
        {
            var tenants = Tenants(elements);
            if (tenants.Count == 0) return "";
            int i = tenants.FindIndex(t =>
                string.Equals(t, current,
                    StringComparison
                        .OrdinalIgnoreCase));
            if (i < 0) return tenants[0];
            int n = tenants.Count;
            return tenants[((i + step) % n + n) % n];
        }

        // exclusive-fullscreen verdict: only
        // QUNS_RUNNING_D3D_FULL_SCREEN (3) hides
        // the pane. the shell fullscreen probe
        // (foreground covers its monitor) cannot
        // tell a borderless game -- the exact
        // surface la.lay exists for -- from
        // exclusive, so la.lay registers
        // HideOnFullscreen=false and probes the
        // notification state itself. busy (2) and
        // friends are borderless/focus-assist
        // shapes and never hide the pane; probe
        // failure (<= 0) fails open.
        public const int QunsRunningD3dFullScreen
            = 3;
        public static bool HideForExclusive(
            int notificationState) =>
            notificationState ==
            QunsRunningD3dFullScreen;

        // focus-loss dismiss verdict (oz dec 25
        // 2026 device feedback, reversing the
        // summoned-but-unfocused state): clicking
        // outside the pane exits overlay mode and
        // the click still reaches the game -- the
        // pane-sized window never sees it, focus
        // change is the signal, no mouse hook and
        // nothing swallowed. dismiss only when
        // foreground genuinely left the deck
        // family:
        // - foreground is the pane itself, a
        //   window owned by the pane (tenant file
        //   dialogs show modal with the pane as
        //   owner), or any same-process window
        //   (tenant child windows like the ansi
        //   viewer and every other deck surface
        //   live in the shell process) = tenant /
        //   deck focus, not outside.
        // - a passkey ceremony owns the foreground
        //   from another process on the tenant's
        //   behalf; the host ceremony flag keeps
        //   the pane up through it.
        // - no foreground at all (alt-tab switcher
        //   transient, desktop) fails open: the
        //   next real activation decides.
        // - hidden-for-exclusive is not dismissed
        //   by its own hide; exclusive restore
        //   stays summoned.
        // dismiss here ends overlay mode only.
        // pinned elements (slice 2) render in
        // their own layer and survive it.
        public static bool FocusLossDismisses(
            bool summoned,
            bool hiddenForExclusive,
            bool ceremonyActive,
            bool foregroundExists,
            bool foregroundIsPane,
            bool foregroundOwnedByPane,
            bool foregroundSameProcess) =>
            summoned &&
            !hiddenForExclusive &&
            !ceremonyActive &&
            foregroundExists &&
            !foregroundIsPane &&
            !foregroundOwnedByPane &&
            !foregroundSameProcess;

        // pinned state persisted per element
        // ([lay.<element-id>] pinned): only an
        // explicit 1/true pins; garbage or absence
        // is unpinned, never a surprise overlay
        // element on screen.
        public static bool ParsePinned(
            string? raw) =>
            raw != null &&
            (raw.Trim() == "1" ||
             string.Equals(raw.Trim(), "true",
                 StringComparison
                     .OrdinalIgnoreCase));

        // dim layer opacity ([lay] dim_opacity,
        // oz dec 26 2026): 0 disables the layer
        // entirely, cap below opaque so the game
        // stays legible under the pane.
        public static double ClampDimOpacity(
            double value) =>
            double.IsNaN(value) ||
            double.IsInfinity(value)
                ? 0.45
                : Math.Min(0.9,
                    Math.Max(0.0, value));
    }

    // per-element geometry + opacity, persisted
    // under [lay.<element-id>] (element ids are
    // tenant-prefixed, so lay.irc.full reads as
    // lay.<tenant>.<element>). anchor + offset,
    // not absolute left/top: the pane re-anchors
    // to whichever display the game is on, and
    // drag/resize rewrite the offset against the
    // same anchor.
    internal sealed class LayGeometry
    {
        public string Anchor { get; set; } =
            "center";
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double Width { get; set; } = 720;
        public double Height { get; set; } = 480;
        // null = inherit [lay] default_opacity;
        // drag/resize never writes this key, so a
        // default change still reaches elements
        // the user never pinned an opacity on.
        public double? Opacity { get; set; }

        public const double MinWidth = 360;
        public const double MinHeight = 280;

        public static string SectionFor(
            string elementId) => "lay." + elementId;

        public static LayGeometry Resolve(
            OverlayElementDescriptor element,
            Func<string, string?> ini)
        {
            var g = new LayGeometry
            {
                Anchor = element.Anchor,
                Width = element.PreferredWidth,
                Height = element.PreferredHeight,
            };
            var anchor = ini("anchor");
            if (!string.IsNullOrWhiteSpace(anchor))
                g.Anchor = anchor.Trim();
            g.OffsetX = Parse(ini("offset_x"),
                g.OffsetX);
            g.OffsetY = Parse(ini("offset_y"),
                g.OffsetY);
            g.Width = Parse(ini("width"), g.Width);
            g.Height = Parse(ini("height"),
                g.Height);
            var opacity = ini("opacity");
            if (opacity != null &&
                double.TryParse(opacity,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var o))
                g.Opacity = ClampOpacity(o);
            g.Width = Math.Max(MinWidth, g.Width);
            g.Height = Math.Max(MinHeight,
                g.Height);
            return g;
        }

        public static double ClampOpacity(
            double value) =>
            Math.Min(1.0, Math.Max(0.2, value));

        private static double Parse(string? raw,
            double fallback) =>
            raw != null &&
            double.TryParse(raw,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var v) &&
            !double.IsNaN(v) &&
            !double.IsInfinity(v)
                ? v
                : fallback;

        // anchor tokens: "center",
        // "center-right", "top-left", ... the
        // first token is vertical unless it is
        // left/right; unknown tokens fall back to
        // center on that axis.
        public static (string H, string V)
            AnchorAxes(string anchor)
        {
            string h = "center", v = "center";
            foreach (var token in (anchor ?? "")
                     .ToLowerInvariant()
                     .Split('-'))
            {
                switch (token)
                {
                    case "left":
                    case "right":
                        h = token; break;
                    case "top":
                    case "bottom":
                        v = token; break;
                }
            }
            return (h, v);
        }

        // pane left/top for this geometry inside a
        // work area (all in dips). size clamps to
        // the work area so a preferred 980x720
        // never hangs off a small display.
        public (double Left, double Top,
            double Width, double Height) Place(
            double workLeft, double workTop,
            double workWidth, double workHeight)
        {
            double w = Math.Min(Width, workWidth);
            double h = Math.Min(Height, workHeight);
            var (ha, va) = AnchorAxes(Anchor);
            double baseLeft = ha switch
            {
                "left" => workLeft,
                "right" => workLeft + workWidth - w,
                _ => workLeft + (workWidth - w) / 2,
            };
            double baseTop = va switch
            {
                "top" => workTop,
                "bottom" =>
                    workTop + workHeight - h,
                _ => workTop + (workHeight - h) / 2,
            };
            return (baseLeft + OffsetX,
                baseTop + OffsetY, w, h);
        }

        // inverse of Place for drag/resize: given
        // the live rect, recompute the offset
        // against the same anchor + work area.
        public void CaptureRect(
            double left, double top,
            double width, double height,
            double workLeft, double workTop,
            double workWidth, double workHeight)
        {
            Width = Math.Max(MinWidth, width);
            Height = Math.Max(MinHeight, height);
            var (ha, va) = AnchorAxes(Anchor);
            double baseLeft = ha switch
            {
                "left" => workLeft,
                "right" =>
                    workLeft + workWidth - Width,
                _ => workLeft +
                     (workWidth - Width) / 2,
            };
            double baseTop = va switch
            {
                "top" => workTop,
                "bottom" =>
                    workTop + workHeight - Height,
                _ => workTop +
                     (workHeight - Height) / 2,
            };
            OffsetX = left - baseLeft;
            OffsetY = top - baseTop;
        }

        public List<ModuleIniWrite> IniWrites(
            string elementId)
        {
            string section = SectionFor(elementId);
            ModuleIniWrite W(string key,
                string value) => new ModuleIniWrite
            {
                Section = section,
                Key = key,
                Value = value,
            };
            string F(double v) => v.ToString(
                "0.##", CultureInfo
                    .InvariantCulture);
            return new List<ModuleIniWrite>
            {
                W("anchor", Anchor),
                W("offset_x", F(OffsetX)),
                W("offset_y", F(OffsetY)),
                W("width", F(Width)),
                W("height", F(Height)),
            };
        }
    }
}
