using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CasuDeck.LaPet
{
    // rendered emoji bitmaps (oz dec 31 slice 6
    // part 1): the silhouette/density source and
    // the full-color fill element. wpf text renders
    // color fonts monochrome (dotnet/wpf#91), so
    // the color path is direct2d DrawTextLayout
    // with ENABLE_COLOR_FONT onto a wic bitmap --
    // the documented color-font route, handling
    // COLR/CBDT/SVG as the host font provides.
    // alpha sampled from the same bitmap feeds
    // PetEmojiAlpha. if the d2d path fails on a
    // host, a monochrome FormattedText bitmap is
    // the fallback and Color=false names it --
    // shape still honest, color gap logged, never
    // silently claimed.
    //
    // renderability probe: glyph index 0 (.notdef),
    // empty/solid alpha, or a grid indistinguishable
    // from the host's private-use tofu reference all
    // exclude the entry at load. excluded entries
    // are never sampled and a pin refuses by name.
    public sealed class PetEmojiRender
    {
        public PetEmojiEntry Entry = null!;
        public BitmapSource? Image;
        public PetEmojiAlpha Alpha = new();
        public bool Color;
        public bool Renderable;
        public string Reason = "";
    }

    public static class PetEmojiBitmap
    {
        public const int BitmapPx = 128;
        private static readonly Dictionary<int,
            PetEmojiRender> Cache = new();
        private static PetEmojiAlpha? _tofu;
        private static bool _probed;
        private static List<PetEmojiEntry>
            _renderable = new();
        public static int ExcludedCount
        { get; private set; }
        public static bool ColorPath
        { get; private set; }

        // probe every registry entry once (first
        // emoji-form start / preview): returns the
        // renderable pool sampling may draw from
        public static IReadOnlyList<PetEmojiEntry>
            RenderablePool(
                IReadOnlyList<PetEmojiEntry> entries)
        {
            if (_probed) return _renderable;
            _probed = true;
            foreach (var e in entries)
            {
                var r = Get(e);
                if (r.Renderable)
                    _renderable.Add(e);
                else
                    ExcludedCount++;
            }
            return _renderable;
        }

        public static bool IsRenderable(
            PetEmojiEntry entry) =>
            Get(entry).Renderable;

        public static PetEmojiRender Get(
            PetEmojiEntry entry)
        {
            if (Cache.TryGetValue(entry.Codepoint,
                    out var hit))
                return hit;
            var render = Render(entry);
            Cache[entry.Codepoint] = render;
            return render;
        }

        private static PetEmojiRender Render(
            PetEmojiEntry entry)
        {
            var result = new PetEmojiRender
            {
                Entry = entry,
            };
            byte[]? pixels = null;
            try
            {
                pixels = RenderColor(entry.Text,
                    out var glyphIndex);
                if (glyphIndex == 0)
                {
                    result.Reason =
                        "host font has no glyph " +
                        "(.notdef)";
                    return result;
                }
                result.Color = pixels != null;
                ColorPath = result.Color;
            }
            catch
            {
                pixels = null;
            }
            if (pixels == null)
            {
                // monochrome fallback: shape honest,
                // color gap named via Color=false
                pixels = RenderMono(entry.Text);
                result.Color = false;
            }
            if (pixels == null)
            {
                result.Reason = "render failed";
                return result;
            }
            result.Alpha = PetEmojiAlpha.FromBgra(
                pixels, BitmapPx, BitmapPx);
            if (!result.Alpha.Renderable)
            {
                result.Reason =
                    "alpha coverage " +
                    result.Alpha.Coverage.ToString(
                        "0.000",
                        CultureInfo.InvariantCulture) +
                    " is not a silhouette";
                return result;
            }
            var tofu = TofuAlpha();
            if (tofu != null &&
                result.Alpha.Diff(tofu) < 0.02)
            {
                result.Reason =
                    "renders as host tofu (.notdef)";
                return result;
            }
            var image = BitmapSource.Create(
                BitmapPx, BitmapPx, 96, 96,
                PixelFormats.Pbgra32, null, pixels,
                BitmapPx * 4);
            image.Freeze();
            result.Image = image;
            result.Renderable = true;
            return result;
        }

        private static PetEmojiAlpha? TofuAlpha()
        {
            if (_tofu != null) return _tofu;
            try
            {
                // private-use codepoint: no emoji
                // font carries it, so this is the
                // host's .notdef box
                var px = RenderColor("\uE000",
                    out _) ?? RenderMono("\uE000");
                if (px != null)
                    _tofu = PetEmojiAlpha.FromBgra(
                        px, BitmapPx, BitmapPx);
            }
            catch
            {
                _tofu = null;
            }
            return _tofu;
        }

        private static byte[]? RenderMono(string text)
        {
            try
            {
                var typeface = new Typeface(
                    new FontFamily("Segoe UI Emoji"),
                    FontStyles.Normal,
                    FontWeights.Normal,
                    FontStretches.Normal);
                var ft = new FormattedText(text,
                    CultureInfo.InvariantCulture,
                    FlowDirection.LeftToRight,
                    typeface, BitmapPx * 0.78,
                    Brushes.White, 1.0);
                var visual = new DrawingVisual();
                using (var dc =
                       visual.RenderOpen())
                    dc.DrawText(ft, new Point(
                        BitmapPx * 0.11,
                        BitmapPx * 0.11));
                var bmp = new RenderTargetBitmap(
                    BitmapPx, BitmapPx, 96, 96,
                    PixelFormats.Pbgra32);
                bmp.Render(visual);
                var pixels = new byte[
                    BitmapPx * BitmapPx * 4];
                bmp.CopyPixels(pixels,
                    BitmapPx * 4, 0);
                return pixels;
            }
            catch
            {
                return null;
            }
        }

        // ---- directwrite + direct2d interop ----
        // raw vtable calls: only the interfaces and
        // slots this path needs, no package
        // dependency ships with the module.
        private static readonly Guid IidWriteFactory =
            new("b859ee5a-d838-4b5b-a2e8-" +
                "1adc7d93db48");
        private static readonly Guid IidD2DFactory =
            new("06152247-6f50-465a-9245-" +
                "118bfd3b6007");
        private static readonly Guid ClsWicFactory =
            new("cacaf262-9370-4615-a13b-" +
                "9f5539da4c0a");
        private static readonly Guid IidWicFactory =
            new("ec5ec8a9-c395-4314-9c77-" +
                "54d7a935ff70");
        private static readonly Guid FmtPbgra32 =
            new("6fddc324-4e03-4bfe-b185-" +
                "3d77768d8e90");

        [DllImport("dwrite.dll")]
        private static extern int DWriteCreateFactory(
            int factoryType, ref Guid iid,
            out IntPtr factory);

        [DllImport("d2d1.dll")]
        private static extern int D2D1CreateFactory(
            int factoryType, ref Guid iid,
            IntPtr options, out IntPtr factory);

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(
            ref Guid clsid, IntPtr outer,
            int context, ref Guid iid,
            out IntPtr instance);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrOut(IntPtr self,
            out IntPtr result);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrOutBool(IntPtr self,
            out IntPtr result, int flag);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrFindFamily(IntPtr self,
            IntPtr name, out uint index,
            out int exists);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrGetFamily(IntPtr self,
            uint index, out IntPtr family);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrHasChar(IntPtr self,
            uint codepoint, out int exists);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrGlyphIndices(
            IntPtr self, uint[] codepoints,
            uint count, ushort[] indices);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCreateBitmap(
            IntPtr self, uint width, uint height,
            ref Guid format, int cache,
            out IntPtr bitmap);

        [StructLayout(LayoutKind.Sequential)]
        private struct RtProps
        {
            public int Type;
            public int Format;
            public int AlphaMode;
            public float DpiX;
            public float DpiY;
            public int Usage;
            public int MinLevel;
        }

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCreateWicRt(
            IntPtr self, IntPtr bitmap,
            ref RtProps props, out IntPtr target);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCreateTextFormat(
            IntPtr self, IntPtr family,
            IntPtr collection, int weight,
            int style, int stretch, float size,
            IntPtr locale, out IntPtr format);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCreateTextLayout(
            IntPtr self, IntPtr text, uint length,
            IntPtr format, float maxWidth,
            float maxHeight, out IntPtr layout);

        [StructLayout(LayoutKind.Sequential)]
        private struct ColorF
        {
            public float R, G, B, A;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PointF
        {
            public float X, Y;
        }

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCreateBrush(
            IntPtr self, ref ColorF color,
            IntPtr props, out IntPtr brush);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate void VoidCall(IntPtr self);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate void ClearCall(IntPtr self,
            ref ColorF color);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate void DrawLayoutCall(
            IntPtr self, PointF origin,
            IntPtr layout, IntPtr brush,
            uint options);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrEndDraw(IntPtr self,
            out ulong tag1, out ulong tag2);

        [UnmanagedFunctionPointer(
            CallingConvention.StdCall)]
        private delegate int HrCopyPixels(
            IntPtr self, IntPtr rect, uint stride,
            uint bufferSize, byte[] buffer);

        private static T Slot<T>(IntPtr obj, int index)
            where T : Delegate
        {
            var vtable = Marshal.ReadIntPtr(obj);
            var fn = Marshal.ReadIntPtr(vtable,
                index * IntPtr.Size);
            return Marshal
                .GetDelegateForFunctionPointer<T>(fn);
        }

        private static void Release(IntPtr obj)
        {
            if (obj != IntPtr.Zero)
                Marshal.Release(obj);
        }

        private static void Check(int hr, string what)
        {
            if (hr < 0)
                throw new InvalidOperationException(
                    what + " hr=0x" +
                    hr.ToString("X8",
                        CultureInfo
                            .InvariantCulture));
        }

        // full-color render; glyphIndex out = the
        // host font's glyph for the codepoint (0 =
        // .notdef, entry excluded by caller)
        private static byte[]? RenderColor(
            string text, out ushort glyphIndex)
        {
            glyphIndex = 0;
            var owned = new List<IntPtr>();
            var strings = new List<IntPtr>();
            IntPtr Str(string s)
            {
                var p = Marshal.StringToHGlobalUni(s);
                strings.Add(p);
                return p;
            }
            try
            {
                var iid = IidWriteFactory;
                Check(DWriteCreateFactory(0, ref iid,
                    out var factory), "dwrite factory");
                owned.Add(factory);
                // IDWriteFactory slots: 3 system
                // collection, 15 text format,
                // 18 text layout
                Check(Slot<HrOutBool>(factory, 3)(
                    factory, out var collection, 0),
                    "font collection");
                owned.Add(collection);
                // IDWriteFontCollection: 4 get
                // family, 5 find family name
                Check(Slot<HrFindFamily>(collection,
                        5)(collection,
                        Str("Segoe UI Emoji"),
                        out var familyIndex,
                        out var familyExists),
                    "find emoji family");
                if (familyExists == 0) return null;
                Check(Slot<HrGetFamily>(collection,
                        4)(collection, familyIndex,
                        out var family),
                    "emoji family");
                owned.Add(family);
                // IDWriteFontList: 4 get font
                Check(Slot<HrGetFamily>(family, 4)(
                    family, 0, out var font),
                    "emoji font");
                owned.Add(font);
                var cp = char.ConvertToUtf32(text, 0);
                // IDWriteFont: 12 has character,
                // 13 create font face
                Check(Slot<HrHasChar>(font, 12)(
                    font, (uint)cp, out var has),
                    "has character");
                if (has == 0) return null;
                Check(Slot<HrOut>(font, 13)(
                    font, out var face), "font face");
                owned.Add(face);
                // IDWriteFontFace: 11 glyph indices
                var indices = new ushort[1];
                Check(Slot<HrGlyphIndices>(face, 11)(
                    face, new[] { (uint)cp }, 1,
                    indices), "glyph indices");
                glyphIndex = indices[0];
                if (glyphIndex == 0) return null;

                var d2dIid = IidD2DFactory;
                Check(D2D1CreateFactory(0, ref d2dIid,
                    IntPtr.Zero, out var d2d),
                    "d2d factory");
                owned.Add(d2d);
                var cls = ClsWicFactory;
                var wicIid = IidWicFactory;
                Check(CoCreateInstance(ref cls,
                    IntPtr.Zero, 1, ref wicIid,
                    out var wic), "wic factory");
                owned.Add(wic);
                // IWICImagingFactory: 17 create bitmap
                var fmt = FmtPbgra32;
                Check(Slot<HrCreateBitmap>(wic, 17)(
                    wic, BitmapPx, BitmapPx, ref fmt,
                    0, out var bitmap), "wic bitmap");
                owned.Add(bitmap);
                // ID2D1Factory: 13 wic render target
                var props = new RtProps
                {
                    Type = 0,
                    Format = 87, // B8G8R8A8_UNORM
                    AlphaMode = 1, // premultiplied
                    DpiX = 96,
                    DpiY = 96,
                    Usage = 0,
                    MinLevel = 0,
                };
                Check(Slot<HrCreateWicRt>(d2d, 13)(
                    d2d, bitmap, ref props,
                    out var target), "wic target");
                owned.Add(target);
                Check(Slot<HrCreateTextFormat>(
                        factory, 15)(factory,
                        Str("Segoe UI Emoji"),
                        IntPtr.Zero, 400, 0, 5,
                        BitmapPx * 0.78f,
                        Str("en-us"), out var format),
                    "text format");
                owned.Add(format);
                Check(Slot<HrCreateTextLayout>(
                        factory, 18)(factory,
                        Str(text), (uint)text.Length,
                        format, BitmapPx, BitmapPx,
                        out var layout), "text layout");
                owned.Add(layout);
                // ID2D1RenderTarget: 7 solid brush,
                // 27 draw text layout, 46 clear,
                // 47 begin draw, 48 end draw
                var white = new ColorF
                {
                    R = 1, G = 1, B = 1, A = 1,
                };
                Check(Slot<HrCreateBrush>(target, 7)(
                    target, ref white, IntPtr.Zero,
                    out var brush), "brush");
                owned.Add(brush);
                Slot<VoidCall>(target, 47)(target);
                var clear = new ColorF();
                Slot<ClearCall>(target, 46)(
                    target, ref clear);
                // ENABLE_COLOR_FONT = 4: the whole
                // point -- color glyphs, not outline
                Slot<DrawLayoutCall>(target, 27)(
                    target,
                    new PointF
                    {
                        X = BitmapPx * 0.11f,
                        Y = BitmapPx * 0.11f,
                    },
                    layout, brush, 4);
                Check(Slot<HrEndDraw>(target, 48)(
                    target, out _, out _), "end draw");
                // IWICBitmapSource: 7 copy pixels
                var pixels = new byte[
                    BitmapPx * BitmapPx * 4];
                Check(Slot<HrCopyPixels>(bitmap, 7)(
                    bitmap, IntPtr.Zero,
                    BitmapPx * 4,
                    (uint)pixels.Length, pixels),
                    "copy pixels");
                return pixels;
            }
            finally
            {
                foreach (var p in owned) Release(p);
                foreach (var p in strings)
                    Marshal.FreeHGlobal(p);
            }
        }
    }
}
