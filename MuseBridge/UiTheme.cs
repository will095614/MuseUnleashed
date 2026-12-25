// UiTheme.cs - One shared look for MuseUnleashed-Setup.exe and MuseBridgeTray.exe:
// display scaling, fonts, colors, icons, logo, and window chrome. Compiled into both programs so
// they cannot drift apart. Pure .NET Framework 4.x (C# 5.0), zero external dependencies.
// Layout containers live in UiLayout.cs and controls in UiControls.cs.
// Keep all comments and identifiers in English; user-facing text belongs in the string tables.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuseUi
{
    // All sizes in the UI code are written for a 100% display and converted here.
    // Both programs declare system DPI awareness in their manifest, so this factor is the real one.
    static class UiScale
    {
        static float factor;

        public static float Factor
        {
            get
            {
                if (factor <= 0f) factor = Detect();
                return factor;
            }
        }

        static float Detect()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                    return Math.Max(1f, g.DpiX / 96f);
            }
            catch { return 1f; }
        }

        public static int Px(float dip)
        {
            return (int)Math.Round(dip * Factor, MidpointRounding.AwayFromZero);
        }

        public static Padding Pad(float left, float top, float right, float bottom)
        {
            return new Padding(Px(left), Px(top), Px(right), Px(bottom));
        }

        // Whole-pixel hairline and border width: 1px up to 175%, 2px from 200%.
        public static int Line { get { return Math.Max(1, (int)Math.Floor(Factor)); } }

        // Lets the automated tests draw every page at 100/125/150/200% on any machine.
        internal static void SetForTests(float value)
        {
            factor = value;
            UiFonts.Reset();
        }
    }

    enum UiFont
    {
        Title,
        Heading,
        Body,
        BodyStrong,
        Small,
        SmallStrong,
        Mono,
        PairCode
    }

    static class UiFonts
    {
        static string language = "en";
        static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();

        public static string Language
        {
            get { return language; }
            set { language = string.IsNullOrEmpty(value) ? "en" : value; }
        }

        static bool IsZhTw { get { return string.Equals(language, "zh-TW", StringComparison.OrdinalIgnoreCase); } }
        static bool IsZhCn { get { return string.Equals(language, "zh-CN", StringComparison.OrdinalIgnoreCase); } }

        // Sizes are pixels on a 100% display. Nothing goes below 12px so Chinese text stays readable.
        static float SizeOf(UiFont role)
        {
            switch (role)
            {
                case UiFont.Title: return 20f;
                case UiFont.Heading: return 15f;
                case UiFont.Small: return 12f;
                case UiFont.SmallStrong: return 12f;
                case UiFont.Mono: return 12.5f;
                case UiFont.PairCode: return 40f;
                default: return 13.5f;
            }
        }

        static bool IsStrong(UiFont role)
        {
            return role == UiFont.Title || role == UiFont.Heading ||
                role == UiFont.BodyStrong || role == UiFont.SmallStrong;
        }

        public static Font Get(UiFont role)
        {
            return GetFor(role, null);
        }

        // forLanguage overrides the UI language, for example to write a language name in its own script.
        public static Font GetFor(UiFont role, string forLanguage)
        {
            string lang = string.IsNullOrEmpty(forLanguage) ? language : forLanguage;
            string key = lang + "|" + (int)role;
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            f = Create(role, lang);
            cache[key] = f;
            return f;
        }

        static Font Create(UiFont role, string lang)
        {
            float px = SizeOf(role) * UiScale.Factor;
            if (role == UiFont.Mono) return Make("Consolas", px, FontStyle.Regular, "Courier New");
            if (role == UiFont.PairCode) return Make("Consolas", px, FontStyle.Bold, "Courier New");
            bool strong = IsStrong(role);
            if (string.Equals(lang, "zh-TW", StringComparison.OrdinalIgnoreCase))
                return Make("Microsoft JhengHei UI", px, strong ? FontStyle.Bold : FontStyle.Regular, "Segoe UI");
            if (string.Equals(lang, "zh-CN", StringComparison.OrdinalIgnoreCase))
                return Make("Microsoft YaHei UI", px, strong ? FontStyle.Bold : FontStyle.Regular, "Segoe UI");
            if (strong) return Make("Segoe UI Semibold", px, FontStyle.Regular, "Segoe UI");
            return Make("Segoe UI", px, FontStyle.Regular, "Tahoma");
        }

        static Font Make(string family, float px, FontStyle style, string fallback)
        {
            try
            {
                Font f = new Font(family, px, style, GraphicsUnit.Pixel);
                if (string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase)) return f;
                f.Dispose();
            }
            catch { }
            return new Font(fallback, px, style, GraphicsUnit.Pixel);
        }

        // Draws the Chinese inside code. Consolas has none, and what Windows picks on its own looks dated.
        internal static Font WideCompanion(Font font)
        {
            if (!ReferenceEquals(font, Get(UiFont.Mono))) return null;
            string key = language + "|wide";
            Font f;
            if (cache.TryGetValue(key, out f)) return f;
            f = Make(IsZhCn ? "Microsoft YaHei UI" : "Microsoft JhengHei UI", font.Size, FontStyle.Regular, "Segoe UI");
            cache[key] = f;
            return f;
        }

        // Chinese reads better with a little more air between lines.
        public static float LineSpacing { get { return (IsZhTw || IsZhCn) ? 1.5f : 1.42f; } }

        internal static void Reset()
        {
            UiTextMetrics.Reset();
            cache.Clear();
        }
    }

    static class UiColors
    {
        // Surfaces
        public static readonly Color Canvas = Color.FromArgb(244, 248, 255);
        public static readonly Color Surface = Color.White;
        public static readonly Color SurfaceMuted = Color.FromArgb(248, 250, 254);
        public static readonly Color SurfaceHover = Color.FromArgb(242, 247, 255);
        public static readonly Color Border = Color.FromArgb(217, 226, 240);
        public static readonly Color BorderHover = Color.FromArgb(165, 196, 240);
        public static readonly Color Hairline = Color.FromArgb(230, 236, 246);

        // Text
        public static readonly Color Ink = Color.FromArgb(15, 23, 42);
        public static readonly Color InkSoft = Color.FromArgb(71, 85, 105);
        public static readonly Color InkMuted = Color.FromArgb(94, 108, 132);
        public static readonly Color InkDisabled = Color.FromArgb(148, 163, 184);

        // Brand blue: the one main action, links, and the current selection
        public static readonly Color Primary = Color.FromArgb(0, 100, 224);
        public static readonly Color PrimaryHover = Color.FromArgb(0, 86, 198);
        public static readonly Color PrimaryPressed = Color.FromArgb(0, 70, 164);
        public static readonly Color PrimaryTint = Color.FromArgb(235, 243, 255);
        public static readonly Color PrimaryTintHover = Color.FromArgb(222, 235, 254);
        public static readonly Color PrimaryBorder = Color.FromArgb(191, 217, 254);

        // Status colors: used only for real states and warnings
        public static readonly Color Success = Color.FromArgb(22, 140, 70);
        public static readonly Color Warn = Color.FromArgb(166, 84, 0);
        public static readonly Color WarnIcon = Color.FromArgb(214, 124, 6);
        public static readonly Color WarnTint = Color.FromArgb(255, 249, 235);
        public static readonly Color WarnBorder = Color.FromArgb(246, 218, 150);
        public static readonly Color Danger = Color.FromArgb(200, 36, 36);
        public static readonly Color DangerHover = Color.FromArgb(176, 28, 28);
        public static readonly Color DangerPressed = Color.FromArgb(148, 24, 24);
        public static readonly Color DangerTint = Color.FromArgb(255, 244, 243);
        public static readonly Color DangerBorder = Color.FromArgb(247, 200, 197);
        public static readonly Color DisabledFill = Color.FromArgb(233, 238, 246);
    }

    enum UiTone { None, Info, Warn, Danger }

    enum UiIcon
    {
        None,
        // Status marks (drawn as shapes)
        CheckCircle, InfoCircle, WarnCircle, ErrorCircle, Running, Pending, Skipped,
        // Symbols (Windows icon font)
        Home, History, Repair, Link, Document, Help, Refresh, Copy, Folder, External, Power, Globe,
        ChevronRight, ChevronLeft, Check, Search, Delete, Shield, Lock, Package, Sparkle, Pc
    }

    static class UiDraw
    {
        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        public static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float rad = Math.Max(0f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
            if (r.Width <= 0f || r.Height <= 0f || rad < 0.5f)
            {
                p.AddRectangle(r);
                return p;
            }
            float d = rad * 2f;
            p.AddArc(r.X, r.Y, d, d, 180f, 90f);
            p.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            p.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            p.CloseFigure();
            return p;
        }

        // Fills a rounded box and strokes a border that sits fully inside the given rectangle.
        public static void Box(Graphics g, RectangleF r, float radius, Color fill, Color border, float borderWidth)
        {
            float half = borderWidth / 2f;
            RectangleF inner = new RectangleF(r.X + half, r.Y + half, r.Width - borderWidth, r.Height - borderWidth);
            using (GraphicsPath p = RoundedPath(inner, radius))
            {
                if (fill.A > 0)
                    using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                if (borderWidth > 0f && border.A > 0)
                    using (Pen pen = new Pen(border, borderWidth)) g.DrawPath(pen, p);
            }
        }

        public static Color BehindOf(Control c)
        {
            return c.Parent != null ? c.Parent.BackColor : UiColors.Canvas;
        }

        public static void ToneColors(UiTone tone, out Color fill, out Color border, out Color ink)
        {
            fill = UiColors.Surface; border = UiColors.Border; ink = UiColors.Ink;
            if (tone == UiTone.Info) { fill = UiColors.PrimaryTint; border = UiColors.PrimaryBorder; ink = UiColors.PrimaryPressed; }
            else if (tone == UiTone.Warn) { fill = UiColors.WarnTint; border = UiColors.WarnBorder; ink = UiColors.Warn; }
            else if (tone == UiTone.Danger) { fill = UiColors.DangerTint; border = UiColors.DangerBorder; ink = UiColors.Danger; }
        }

        public static UiIcon ToneIcon(UiTone tone)
        {
            if (tone == UiTone.Warn) return UiIcon.WarnCircle;
            if (tone == UiTone.Danger) return UiIcon.ErrorCircle;
            return UiIcon.InfoCircle;
        }
    }

    static class UiIcons
    {
        static FontFamily symbolFamily;
        static bool symbolLookupDone;

        // Windows 11 ships Segoe Fluent Icons and Windows 10 ships Segoe MDL2 Assets, with the same code points.
        static FontFamily SymbolFamily
        {
            get
            {
                if (!symbolLookupDone)
                {
                    symbolLookupDone = true;
                    foreach (string name in new string[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
                    {
                        try { symbolFamily = new FontFamily(name); break; }
                        catch (ArgumentException) { }
                    }
                }
                return symbolFamily;
            }
        }

        static string GlyphOf(UiIcon icon)
        {
            switch (icon)
            {
                case UiIcon.Home: return "\uE80F";
                case UiIcon.History: return "\uE81C";
                case UiIcon.Repair: return "\uE90F";
                case UiIcon.Link: return "\uE71B";
                case UiIcon.Document: return "\uE8A5";
                case UiIcon.Help: return "\uE897";
                case UiIcon.Refresh: return "\uE72C";
                case UiIcon.Copy: return "\uE8C8";
                case UiIcon.Folder: return "\uE8B7";
                case UiIcon.External: return "\uE8A7";
                case UiIcon.Power: return "\uE7E8";
                case UiIcon.Globe: return "\uE774";
                case UiIcon.ChevronRight: return "\uE76C";
                case UiIcon.ChevronLeft: return "\uE76B";
                case UiIcon.Check: return "\uE73E";
                case UiIcon.Search: return "\uE721";
                case UiIcon.Delete: return "\uE74D";
                case UiIcon.Shield: return "\uEA18";
                case UiIcon.Lock: return "\uE72E";
                case UiIcon.Package: return "\uE7B8";
                case UiIcon.Sparkle: return "\uE735";
                case UiIcon.Pc: return "\uE977";
                default: return "";
            }
        }

        public static void Draw(Graphics g, UiIcon icon, RectangleF r, Color tint)
        {
            Draw(g, icon, r, tint, 0f);
        }

        // spin is the start angle in degrees for the Running icon.
        public static void Draw(Graphics g, UiIcon icon, RectangleF r, Color tint, float spin)
        {
            if (icon == UiIcon.None || r.Width < 2f || r.Height < 2f) return;
            GraphicsState saved = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            string glyph = GlyphOf(icon);
            if (glyph.Length > 0) DrawGlyph(g, glyph, r, tint);
            else DrawStatus(g, icon, r, tint, spin);
            g.Restore(saved);
        }

        static void DrawGlyph(Graphics g, string glyph, RectangleF r, Color tint)
        {
            FontFamily family = SymbolFamily;
            if (family == null) return;
            float em = Math.Min(r.Width, r.Height);
            using (GraphicsPath p = new GraphicsPath())
            using (SolidBrush b = new SolidBrush(tint))
            {
                p.AddString(glyph, family, (int)FontStyle.Regular, em, new PointF(0f, 0f), StringFormat.GenericTypographic);
                RectangleF box = p.GetBounds();
                using (Matrix m = new Matrix())
                {
                    // Center on whole pixels so thin strokes stay sharp.
                    float dx = r.X + (r.Width - box.Width) / 2f - box.X;
                    float dy = r.Y + (r.Height - box.Height) / 2f - box.Y;
                    m.Translate((float)Math.Round(dx), (float)Math.Round(dy));
                    p.Transform(m);
                }
                g.FillPath(b, p);
            }
        }

        static void DrawStatus(Graphics g, UiIcon icon, RectangleF r, Color tint, float spin)
        {
            float x = r.X, y = r.Y, w = r.Width, h = r.Height;
            float cx = x + w / 2f, cy = y + h / 2f;
            float stroke = Math.Max(1.4f, w * 0.105f);
            if (icon == UiIcon.Pending)
            {
                float t = Math.Max(1.2f, w * 0.08f);
                using (Pen p = new Pen(Color.FromArgb(188, 200, 218), t))
                    g.DrawEllipse(p, x + t / 2f, y + t / 2f, w - t, h - t);
                return;
            }
            if (icon == UiIcon.Running)
            {
                float t = Math.Max(1.8f, w * 0.13f);
                RectangleF ring = new RectangleF(x + t / 2f, y + t / 2f, w - t, h - t);
                using (Pen back = new Pen(UiColors.PrimaryBorder, t)) g.DrawEllipse(back, ring);
                using (Pen front = new Pen(tint, t))
                {
                    front.StartCap = LineCap.Round;
                    front.EndCap = LineCap.Round;
                    g.DrawArc(front, ring, spin - 90f, 100f);
                }
                return;
            }

            Color fill = tint;
            if (icon == UiIcon.CheckCircle) fill = UiColors.Success;
            else if (icon == UiIcon.ErrorCircle) fill = UiColors.Danger;
            else if (icon == UiIcon.WarnCircle) fill = UiColors.WarnIcon;
            else if (icon == UiIcon.InfoCircle) fill = UiColors.Primary;
            else if (icon == UiIcon.Skipped) fill = Color.FromArgb(168, 181, 201);
            using (SolidBrush b = new SolidBrush(fill)) g.FillEllipse(b, r);

            using (Pen p = new Pen(Color.White, stroke))
            using (SolidBrush dot = new SolidBrush(Color.White))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                float dr = stroke * 0.62f;
                if (icon == UiIcon.CheckCircle)
                {
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.29f, y + h * 0.52f),
                        new PointF(x + w * 0.44f, y + h * 0.67f),
                        new PointF(x + w * 0.72f, y + h * 0.36f)
                    });
                }
                else if (icon == UiIcon.ErrorCircle)
                {
                    g.DrawLine(p, x + w * 0.34f, y + h * 0.34f, x + w * 0.66f, y + h * 0.66f);
                    g.DrawLine(p, x + w * 0.66f, y + h * 0.34f, x + w * 0.34f, y + h * 0.66f);
                }
                else if (icon == UiIcon.WarnCircle)
                {
                    g.DrawLine(p, cx, y + h * 0.27f, cx, y + h * 0.54f);
                    g.FillEllipse(dot, cx - dr, y + h * 0.73f - dr, dr * 2f, dr * 2f);
                }
                else if (icon == UiIcon.InfoCircle)
                {
                    g.FillEllipse(dot, cx - dr, y + h * 0.28f - dr, dr * 2f, dr * 2f);
                    g.DrawLine(p, cx, y + h * 0.46f, cx, y + h * 0.73f);
                }
                else if (icon == UiIcon.Skipped)
                {
                    g.DrawLine(p, x + w * 0.32f, cy, x + w * 0.68f, cy);
                }
            }
        }
    }

    // Measures, breaks, and draws text through GDI with one font handle, so what is measured is exactly
    // what is drawn, line spacing is even, and Chinese punctuation never starts a line.
    static class UiTextMetrics
    {
        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int cx; public int cy; }

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetTextExtentExPointW(IntPtr hdc, string text, int count, int maxExtent, IntPtr fit, [Out] int[] widths, out SIZE size);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("gdi32.dll")]
        static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFontIndirectW([In] LOGFONT font);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern bool TextOutW(IntPtr hdc, int x, int y, string text, int count);
        [DllImport("gdi32.dll")]
        static extern int SetBkMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")]
        static extern int SetTextColor(IntPtr hdc, int color);
        [DllImport("gdi32.dll")]
        static extern uint SetTextAlign(IntPtr hdc, uint align);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        class LOGFONT
        {
            public int lfHeight, lfWidth, lfEscapement, lfOrientation, lfWeight;
            public byte lfItalic, lfUnderline, lfStrikeOut, lfCharSet, lfOutPrecision, lfClipPrecision, lfQuality, lfPitchAndFamily;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string lfFaceName;
        }

        const byte CLEARTYPE_NATURAL_QUALITY = 6;
        const int TRANSPARENT = 1;

        static IntPtr HandleOf(Font font)
        {
            IntPtr h;
            if (handles.TryGetValue(font, out h)) return h;
            LOGFONT lf = new LOGFONT();
            font.ToLogFont(lf);
            lf.lfHeight = -(int)Math.Round(font.Size, MidpointRounding.AwayFromZero);
            lf.lfWidth = 0;
            lf.lfQuality = CLEARTYPE_NATURAL_QUALITY;
            h = CreateFontIndirectW(lf);
            handles[font] = h;
            return h;
        }

        static IntPtr measureDc;
        static readonly Dictionary<Font, IntPtr> handles = new Dictionary<Font, IntPtr>();
        static readonly Dictionary<Font, int> heights = new Dictionary<Font, int>();

        const string NoLineStart = "!%),.:;?]}\u2019\u201D\u2026\u3001\u3002\u3009\u300B\u300D\u300F\u3011\u3015\uFF01\uFF05\uFF09\uFF0C\uFF0E\uFF1A\uFF1B\uFF1F\uFF5D\u2014\u00B7";
        const string NoLineEnd = "([{\u2018\u201C\u3008\u300A\u300C\u300E\u3010\u3014\uFF08\uFF5B$#";

        internal static void Reset()
        {
            foreach (IntPtr h in handles.Values) DeleteObject(h);
            handles.Clear();
            heights.Clear();
        }

        // A new memory DC holds a black-and-white bitmap, which switches ClearType off and changes the
        // widths. Give it a color bitmap so it measures like the screen.
        static IntPtr CreateMeasureDc()
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr dc = CreateCompatibleDC(screen);
            SelectObject(dc, CreateCompatibleBitmap(screen, 1, 1));
            ReleaseDC(IntPtr.Zero, screen);
            return dc;
        }

        static int[] Widths(string s, Font font)
        {
            int height;
            return Widths(s, font, out height);
        }

        // Where the text switches between the code font and the one that draws its Chinese.
        static List<int> RunStarts(string s)
        {
            List<int> starts = new List<int>();
            for (int i = 0; i < s.Length; i++)
                if (i == 0 || IsWide(s[i]) != IsWide(s[i - 1])) starts.Add(i);
            starts.Add(s.Length);
            return starts;
        }

        static bool HasWide(string s)
        {
            foreach (char c in s) if (IsWide(c)) return true;
            return false;
        }

        static int[] Widths(string s, Font font, out int height)
        {
            Font wide = HasWide(s) ? UiFonts.WideCompanion(font) : null;
            if (wide == null) return PlainWidths(s, font, out height);
            height = GlyphHeight(font);
            int[] all = new int[s.Length];
            List<int> starts = RunStarts(s);
            int offset = 0, ignored;
            for (int r = 0; r + 1 < starts.Count; r++)
            {
                int[] part = PlainWidths(s.Substring(starts[r], starts[r + 1] - starts[r]), IsWide(s[starts[r]]) ? wide : font, out ignored);
                for (int i = 0; i < part.Length; i++) all[starts[r] + i] = offset + part[i];
                offset += part[part.Length - 1];
            }
            return all;
        }

        static int[] PlainWidths(string s, Font font, out int height)
        {
            height = 0;
            int[] dx = new int[s.Length];
            if (s.Length == 0) return dx;
            if (measureDc == IntPtr.Zero) measureDc = CreateMeasureDc();
            IntPtr old = SelectObject(measureDc, HandleOf(font));
            SIZE size;
            GetTextExtentExPointW(measureDc, s, s.Length, 0, IntPtr.Zero, dx, out size);
            SelectObject(measureDc, old);
            height = size.cy;
            return dx;
        }

        public static int WidthOf(string s, Font font)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int[] dx = Widths(s, font);
            return dx[dx.Length - 1];
        }

        public static int GlyphHeight(Font font)
        {
            int h;
            if (!heights.TryGetValue(font, out h))
            {
                Widths("Ag", font, out h);
                heights[font] = h;
            }
            return h;
        }

        public static int LineHeight(Font font)
        {
            return Math.Max(GlyphHeight(font), (int)Math.Round(font.Size * UiFonts.LineSpacing));
        }

        // Shows characters that are invisible or that reorder text (a known way to disguise code) as escapes.
        public static string Visible(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            System.Text.StringBuilder sb = null;
            for (int i = 0; i < s.Length; i++)
            {
                bool pair = char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]);
                bool hidden = IsHidden(s, i);
                if (hidden && sb == null) sb = new System.Text.StringBuilder(s, 0, i, s.Length + 16);
                if (sb != null)
                {
                    if (hidden) sb.Append(pair ? "\\U" + char.ConvertToUtf32(s, i).ToString("x8") : "\\u" + ((int)s[i]).ToString("x4"));
                    else sb.Append(s, i, pair ? 2 : 1);
                }
                if (pair) i++;
            }
            return sb == null ? s : sb.ToString();
        }

        static bool IsHidden(string s, int i)
        {
            char c = s[i];
            if (c < '\u007F') return c < ' ' && c != '\n' && c != '\r' && c != '\t';
            switch (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(s, i))
            {
                case System.Globalization.UnicodeCategory.Control:
                case System.Globalization.UnicodeCategory.Format:
                case System.Globalization.UnicodeCategory.LineSeparator:
                case System.Globalization.UnicodeCategory.ParagraphSeparator:
                    return true;
            }
            return "\u034F\u115F\u1160\u2800\u3164\uFFA0".IndexOf(c) >= 0; // Letters and marks that draw nothing.
        }

        internal static bool IsWide(char c)
        {
            return (c >= '\u2E80' && c <= '\u9FFF') || (c >= '\uF900' && c <= '\uFAFF') || (c >= '\uFF00' && c <= '\uFFEF');
        }

        static bool CanBreakBefore(string s, int i)
        {
            if (i <= 0 || i >= s.Length) return true;
            char prev = s[i - 1], cur = s[i];
            if (char.IsLowSurrogate(cur)) return false;
            if (prev == ' ' || cur == ' ') return true;
            if (NoLineStart.IndexOf(cur) >= 0 || NoLineEnd.IndexOf(prev) >= 0) return false;
            if (IsWide(prev) || IsWide(cur)) return true;
            return prev == '\\' || prev == '/';
        }

        public static List<string> Break(string text, Font font, int maxWidth, int maxLines)
        {
            List<string> lines = new List<string>();
            string all = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ');
            bool cut = false;
            foreach (string para in all.Split('\n'))
            {
                if (maxLines > 0 && lines.Count >= maxLines) { cut = true; break; }
                if (para.Length == 0) { lines.Add(""); continue; }
                int[] dx = Widths(para, font);
                int start = 0;
                while (start < para.Length)
                {
                    if (maxLines > 0 && lines.Count >= maxLines) { cut = true; break; }
                    int origin = start > 0 ? dx[start - 1] : 0;
                    int end = start;
                    while (end < para.Length && dx[end] - origin <= maxWidth) end++;
                    if (end >= para.Length) { lines.Add(para.Substring(start)); break; }
                    if (end == start) end = start + 1;
                    int at = end;
                    while (at > start && !CanBreakBefore(para, at)) at--;
                    if (at == start) at = end;
                    lines.Add(para.Substring(start, at - start).TrimEnd(' '));
                    start = at;
                    while (start < para.Length && para[start] == ' ') start++;
                }
                if (cut) break;
            }
            if (cut && lines.Count > 0)
                lines[lines.Count - 1] = Ellipsize(lines[lines.Count - 1] + "\u2026", font, maxWidth, true);
            return lines;
        }

        public static string Ellipsize(string s, Font font, int maxWidth)
        {
            return Ellipsize(s, font, maxWidth, false);
        }

        static string Ellipsize(string s, Font font, int maxWidth, bool alreadyMarked)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (WidthOf(s, font) <= maxWidth) return s;
            string body = alreadyMarked ? s.Substring(0, s.Length - 1) : s;
            int[] dx = Widths(body, font);
            int room = maxWidth - WidthOf("\u2026", font);
            int keep = 0;
            while (keep < body.Length && dx[keep] <= room) keep++;
            if (keep > 0 && keep < body.Length && char.IsLowSurrogate(body[keep])) keep--;
            return body.Substring(0, keep).TrimEnd(' ') + "\u2026";
        }

        public static void DrawLine(Graphics g, string s, Font font, int x, int top, int lineHeight, Color color)
        {
            if (string.IsNullOrEmpty(s)) return;
            Font wide = HasWide(s) ? UiFonts.WideCompanion(font) : null;
            if (wide != null)
            {
                List<int> starts = RunStarts(s);
                int[] dx = Widths(s, font);
                for (int r = 0; r + 1 < starts.Count; r++)
                    DrawPlain(g, s.Substring(starts[r], starts[r + 1] - starts[r]), IsWide(s[starts[r]]) ? wide : font,
                        x + (r == 0 ? 0 : dx[starts[r] - 1]), top, lineHeight, color);
                return;
            }
            DrawPlain(g, s, font, x, top, lineHeight, color);
        }

        static void DrawPlain(Graphics g, string s, Font font, int x, int top, int lineHeight, Color color)
        {
            int y = top + (lineHeight - GlyphHeight(font)) / 2;
            IntPtr hdc = g.GetHdc();
            try
            {
                IntPtr old = SelectObject(hdc, HandleOf(font));
                int oldMode = SetBkMode(hdc, TRANSPARENT);
                int oldColor = SetTextColor(hdc, ColorTranslator.ToWin32(color));
                uint oldAlign = SetTextAlign(hdc, 0);
                TextOutW(hdc, x, y, s, s.Length);
                SetTextAlign(hdc, oldAlign);
                SetTextColor(hdc, oldColor);
                SetBkMode(hdc, oldMode);
                SelectObject(hdc, old);
            }
            finally { g.ReleaseHdc(hdc); }
        }
    }

    static class UiLogo
    {
        static Bitmap cached;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        static Stream OpenAsset(string extension)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (name.EndsWith(".app-icon" + extension, StringComparison.OrdinalIgnoreCase))
                    return asm.GetManifestResourceStream(name);
            }
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(dir); depth++)
            {
                string file = Path.Combine(dir, "assets", "muse-unleashed-icon" + extension);
                if (File.Exists(file)) return new MemoryStream(File.ReadAllBytes(file));
                DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\'));
                dir = parent != null ? parent.FullName : null;
            }
            return null;
        }

        public static Bitmap Bitmap
        {
            get
            {
                if (cached != null) return cached;
                try
                {
                    using (Stream s = OpenAsset(".png"))
                    {
                        if (s != null)
                            using (Image img = Image.FromStream(s)) cached = new Bitmap(img);
                    }
                }
                catch { }
                if (cached == null) cached = DrawFallback(256);
                return cached;
            }
        }

        // Only used if the image resource is missing: a plain red tile with the white wave.
        static Bitmap DrawFallback(int size)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.HighQuality;
                UiDraw.Box(g, new RectangleF(0, 0, size, size), size * 0.22f, Color.FromArgb(218, 16, 24), Color.Transparent, 0f);
                using (Pen p = new Pen(Color.White, size * 0.09f))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(size * 0.22f, size * 0.70f), new PointF(size * 0.36f, size * 0.34f),
                        new PointF(size * 0.50f, size * 0.58f), new PointF(size * 0.64f, size * 0.34f),
                        new PointF(size * 0.78f, size * 0.70f)
                    });
                }
            }
            return bmp;
        }

        public static Icon CreateWindowIcon()
        {
            try
            {
                using (Stream s = OpenAsset(".ico"))
                {
                    if (s != null)
                        using (Icon ico = new Icon(s)) return (Icon)ico.Clone();
                }
            }
            catch { }
            return CreateTrayIcon("none");
        }

        static Icon titleIcon; // Kept for as long as the program runs, because every window uses it.

        // The red mark without its tile.
        public static Icon TitleIcon
        {
            get
            {
                if (titleIcon != null) return titleIcon;
                Size size = SystemInformation.SmallIconSize;
                using (Bitmap bmp = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        UiMark.Fill(g, new RectangleF(0, 0, size.Width, size.Height), UiMark.Red);
                    }
                    return titleIcon = IconFrom(bmp);
                }
            }
        }

        static Icon IconFrom(Bitmap bmp)
        {
            IntPtr handle = bmp.GetHicon();
            try
            {
                using (Icon tmp = Icon.FromHandle(handle)) return (Icon)tmp.Clone();
            }
            finally { DestroyIcon(handle); }
        }

        // Taskbar icon with a status dot. statusKind: running, warning, error, stopped, or none for no dot.
        public static Icon CreateTrayIcon(string statusKind)
        {
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    Rectangle dest = statusKind == "none" ? new Rectangle(0, 0, 32, 32) : new Rectangle(0, 0, 29, 29);
                    if (statusKind == "stopped")
                    {
                        ColorMatrix gray = new ColorMatrix(new float[][]
                        {
                            new float[] { 0.35f, 0.35f, 0.35f, 0f, 0f },
                            new float[] { 0.45f, 0.45f, 0.45f, 0f, 0f },
                            new float[] { 0.15f, 0.15f, 0.15f, 0f, 0f },
                            new float[] { 0f, 0f, 0f, 0.85f, 0f },
                            new float[] { 0.05f, 0.05f, 0.05f, 0f, 1f }
                        });
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(gray);
                            g.DrawImage(Bitmap, dest, 0, 0, Bitmap.Width, Bitmap.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                    else
                    {
                        g.DrawImage(Bitmap, dest);
                    }
                    if (statusKind != "none")
                    {
                        RectangleF ring = new RectangleF(16.5f, 16.5f, 14.5f, 14.5f);
                        RectangleF dot = new RectangleF(19f, 19f, 9.5f, 9.5f);
                        using (SolidBrush white = new SolidBrush(Color.White)) g.FillEllipse(white, ring);
                        using (Pen edge = new Pen(Color.FromArgb(130, 15, 23, 42), 1f)) g.DrawEllipse(edge, ring);
                        using (SolidBrush b = new SolidBrush(TrayDotColor(statusKind))) g.FillEllipse(b, dot);
                    }
                }
                return IconFrom(bmp);
            }
        }

        public static Color TrayDotColor(string statusKind)
        {
            if (statusKind == "running") return Color.FromArgb(34, 197, 94);
            if (statusKind == "error") return Color.FromArgb(220, 38, 38);
            if (statusKind == "stopped") return Color.FromArgb(100, 116, 139);
            return Color.FromArgb(245, 158, 11);
        }
    }

    // The brush mark of the logo without its tile. It is kept as an outline instead of an image, so it stays
    // sharp at every size and can be drawn filled or as a line, in any color.
    static class UiMark
    {
        public static readonly Color Red = Color.FromArgb(237, 20, 29);
        public static readonly Color Black = Color.FromArgb(17, 17, 19);
        public const float Aspect = 0.672f; // Height for a width of 1

        // Three brush strokes, 1000 units wide.
        const string Strokes =
            "200,319 204,318 214,319 222,322 237,329 244,334 264,353 274,367 283,385 288,412 303,516 309,580 309,605 307,623 300,640 292,652 287,658 273,666 " +
            "260,671 250,672 235,671 224,668 209,662 196,654 173,636 151,613 97,546 61,497 24,441 8,410 3,396 0,382 0,370 4,355 13,340 27,331 33,328 42,327 53,327 " +
            "63,329 73,334 81,340 91,350 99,361 149,437 195,510 202,521 204,521 174,351 174,339 178,330 181,326 187,322 194,319 | 184,1 202,0 219,4 232,10 247,21 " +
            "255,29 275,56 292,82 305,107 363,221 421,340 466,438 468,437 467,426 460,385 460,377 438,197 427,80 427,55 429,40 434,26 440,17 446,11 455,5 465,2 " +
            "472,0 485,0 499,3 509,7 518,12 525,17 539,33 568,76 606,138 711,330 713,330 713,327 697,229 696,216 696,202 699,193 703,188 708,186 718,186 723,188 " +
            "728,191 735,199 743,211 756,236 771,272 786,316 798,357 809,401 816,445 816,462 812,480 805,493 795,504 789,508 776,514 765,517 748,517 736,514 " +
            "729,511 711,500 699,487 688,473 677,457 617,357 549,236 548,234 546,234 546,239 548,254 551,289 557,342 557,352 563,405 567,457 568,461 568,475 " +
            "570,479 571,515 572,521 572,555 570,578 566,590 558,603 550,611 535,619 521,623 501,623 489,621 475,614 464,606 457,599 436,569 409,525 346,412 " +
            "279,299 236,231 177,143 143,88 138,75 136,67 136,48 139,37 145,25 155,14 171,4 | 715,7 730,6 739,8 753,12 768,18 795,34 824,55 865,90 899,122 926,152 " +
            "960,194 978,220 987,235 993,247 998,262 1000,271 1000,292 997,300 992,308 987,313 978,318 972,319 964,319 958,318 949,314 934,303 894,260 837,202 " +
            "793,163 753,132 704,100 689,86 682,73 679,62 679,47 681,41 686,28 696,16 705,10 ";

        static PointF[][] strokes;

        static PointF[][] Points
        {
            get
            {
                if (strokes != null) return strokes;
                string[] parts = Strokes.Split('|');
                PointF[][] all = new PointF[parts.Length][];
                for (int i = 0; i < parts.Length; i++)
                {
                    string[] pairs = parts[i].Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    all[i] = new PointF[pairs.Length];
                    for (int j = 0; j < pairs.Length; j++)
                    {
                        int comma = pairs[j].IndexOf(',');
                        all[i][j] = new PointF(int.Parse(pairs[j].Substring(0, comma)), int.Parse(pairs[j].Substring(comma + 1)));
                    }
                }
                return strokes = all;
            }
        }

        static GraphicsPath PathIn(RectangleF r)
        {
            GraphicsPath path = new GraphicsPath(FillMode.Winding);
            foreach (PointF[] stroke in Points) path.AddPolygon(stroke);
            float scale = Math.Min(r.Width / 1000f, r.Height / (1000f * Aspect));
            using (Matrix m = new Matrix())
            {
                m.Translate(r.X + (r.Width - 1000f * scale) / 2f, r.Y + (r.Height - 1000f * Aspect * scale) / 2f);
                m.Scale(scale, scale);
                path.Transform(m);
            }
            return path;
        }

        public static void Fill(Graphics g, RectangleF r, Color color)
        {
            using (GraphicsPath p = PathIn(r))
            using (SolidBrush b = new SolidBrush(color)) g.FillPath(b, p);
        }

        public static void Line(Graphics g, RectangleF r, Color color)
        {
            float width = Math.Max(1.2f, r.Width * 0.03f);
            r.Inflate(-width / 2f, -width / 2f);
            using (GraphicsPath p = PathIn(r))
            using (Pen pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, p);
            }
        }
    }

    static class UiChrome
    {
        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        static void Set(IntPtr hwnd, int attr, int value)
        {
            try { DwmSetWindowAttribute(hwnd, attr, ref value, sizeof(int)); } catch { }
        }

        // Windows 11 only (ignored elsewhere): rounded corners, white title bar, soft border, dark title text.
        public static void Apply(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            Set(hwnd, 33, 2);
            Set(hwnd, 34, 0x00F0E2D9);
            Set(hwnd, 35, 0x00FFFFFF);
            Set(hwnd, 36, 0x002A170F);
        }
    }

    // The frame of every window of both programs.
    class UiWindow : Form
    {
        const int WM_SETICON = 0x80;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            UiChrome.Apply(Handle);
        }

        // The title bar uses the small icon, the taskbar the large one. Windows Forms sets both from Icon.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SETICON && m.WParam == IntPtr.Zero) m.LParam = UiLogo.TitleIcon.Handle;
            base.WndProc(ref m);
        }
    }

    // Flat menus that match the rest of the app.
    class UiMenuRenderer : ToolStripProfessionalRenderer
    {
        class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return UiColors.Surface; } }
            public override Color ImageMarginGradientBegin { get { return UiColors.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return UiColors.Surface; } }
            public override Color ImageMarginGradientEnd { get { return UiColors.Surface; } }
            public override Color MenuBorder { get { return UiColors.Border; } }
            public override Color MenuItemBorder { get { return UiColors.PrimaryTint; } }
            public override Color MenuItemSelected { get { return UiColors.PrimaryTint; } }
            public override Color SeparatorDark { get { return UiColors.Hairline; } }
            public override Color SeparatorLight { get { return UiColors.Surface; } }
        }

        public UiMenuRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? UiColors.Ink : UiColors.InkMuted;
            base.OnRenderItemText(e);
        }

        public static void Style(ContextMenuStrip menu)
        {
            menu.Renderer = new UiMenuRenderer();
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = false;
            menu.Font = UiFonts.Get(UiFont.Body);
            menu.BackColor = UiColors.Surface;
            foreach (ToolStripItem item in menu.Items)
            {
                if (!(item is ToolStripSeparator)) item.Padding = UiScale.Pad(4, 4, 4, 4);
                ToolStripMenuItem sub = item as ToolStripMenuItem;
                if (sub == null || sub.DropDownItems.Count == 0) continue;
                ToolStripDropDownMenu drop = sub.DropDown as ToolStripDropDownMenu;
                if (drop == null) continue;
                drop.Renderer = menu.Renderer;
                drop.ShowImageMargin = false;
                drop.BackColor = UiColors.Surface;
                foreach (ToolStripItem child in drop.Items) child.Padding = UiScale.Pad(4, 4, 4, 4);
            }
        }
    }
}
