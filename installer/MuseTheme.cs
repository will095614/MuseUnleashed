// MuseTheme.cs - Refined blue-and-white rounded Muse-style GDI+ theme and controls
// for MuseUnleashed-Setup.exe (pure .NET Framework 4.x, C# 5.0, zero external dependencies).
// All identifiers, comments, and logs stay strictly English.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuseUnleashedSetup
{
    static class MuseFonts
    {
        static Font CreateFont(string family, float size, FontStyle style, string fallback)
        {
            try
            {
                Font f = new Font(family, size, style);
                if (string.Equals(f.Name, family, StringComparison.OrdinalIgnoreCase))
                    return f;
                f.Dispose();
            }
            catch { }
            return new Font(fallback, size, style);
        }

        static Font CreateEnSemibold(float size)
        {
            try
            {
                Font f = new Font("Segoe UI Semibold", size, FontStyle.Regular);
                if (string.Equals(f.Name, "Segoe UI Semibold", StringComparison.OrdinalIgnoreCase))
                    return f;
                f.Dispose();
            }
            catch { }
            return new Font("Segoe UI", size, FontStyle.Bold);
        }

        static Font CreateZhRegular(float size)
        {
            return CreateFont("Microsoft JhengHei UI", size, FontStyle.Regular, "Segoe UI");
        }

        static Font CreateZhBold(float size)
        {
            return CreateFont("Microsoft JhengHei UI", size, FontStyle.Bold, "Segoe UI");
        }

        static Font CreateZhCnRegular(float size)
        {
            return CreateFont("Microsoft YaHei UI", size, FontStyle.Regular, "Microsoft JhengHei UI");
        }

        static Font CreateZhCnBold(float size)
        {
            return CreateFont("Microsoft YaHei UI", size, FontStyle.Bold, "Microsoft JhengHei UI");
        }

        static bool IsZhTw { get { return string.Equals(UiStrings.CurrentLang, "zh-TW", StringComparison.OrdinalIgnoreCase); } }
        static bool IsZhCn { get { return string.Equals(UiStrings.CurrentLang, "zh-CN", StringComparison.OrdinalIgnoreCase); } }

        static readonly Font bodyEn = new Font("Segoe UI", 9.5f, FontStyle.Regular);
        static readonly Font bodyZh = CreateZhRegular(9.4f);
        static readonly Font bodyZhCn = CreateZhCnRegular(9.4f);
        static readonly Font bodyMedEn = CreateEnSemibold(9.5f);
        static readonly Font bodyMedZh = CreateZhBold(9.4f);
        static readonly Font bodyMedZhCn = CreateZhCnBold(9.4f);
        static readonly Font bodyLargeEn = new Font("Segoe UI", 10.0f, FontStyle.Regular);
        static readonly Font bodyLargeZh = CreateZhRegular(9.8f);
        static readonly Font bodyLargeZhCn = CreateZhCnRegular(9.8f);
        static readonly Font sectionTitleEn = CreateEnSemibold(10.0f);
        static readonly Font sectionTitleZh = CreateZhBold(9.8f);
        static readonly Font sectionTitleZhCn = CreateZhCnBold(9.8f);
        static readonly Font cardTitleEn = CreateEnSemibold(10.2f);
        static readonly Font cardTitleZh = CreateZhBold(10.0f);
        static readonly Font cardTitleZhCn = CreateZhCnBold(10.0f);
        static readonly Font pageTitleEn = CreateEnSemibold(13.8f);
        static readonly Font pageTitleZh = CreateZhBold(13.2f);
        static readonly Font pageTitleZhCn = CreateZhCnBold(13.2f);
        static readonly Font brandKickerEn = CreateEnSemibold(8.3f);
        static readonly Font brandKickerZh = CreateEnSemibold(8.3f);
        static readonly Font brandKickerZhCn = CreateEnSemibold(8.3f);
        static readonly Font smallEn = new Font("Segoe UI", 8.8f, FontStyle.Regular);
        static readonly Font smallZh = CreateZhRegular(8.8f);
        static readonly Font smallZhCn = CreateZhCnRegular(8.8f);
        static readonly Font smallBoldEn = CreateEnSemibold(8.7f);
        static readonly Font smallBoldZh = CreateZhBold(8.7f);
        static readonly Font smallBoldZhCn = CreateZhCnBold(8.7f);
        static readonly Font badgeEn = CreateEnSemibold(8.2f);
        static readonly Font badgeZh = CreateZhBold(8.3f);
        static readonly Font badgeZhCn = CreateZhCnBold(8.3f);
        static readonly Font buttonEn = CreateEnSemibold(9.5f);
        static readonly Font buttonZh = CreateZhBold(9.4f);
        static readonly Font buttonZhCn = CreateZhCnBold(9.4f);
        static readonly Font buttonPillEn = CreateEnSemibold(8.8f);
        static readonly Font buttonPillZh = CreateZhBold(8.8f);
        static readonly Font buttonPillZhCn = CreateZhCnBold(8.8f);

        public static Font Body { get { return IsZhCn ? bodyZhCn : (IsZhTw ? bodyZh : bodyEn); } }
        public static Font BodyMedium { get { return IsZhCn ? bodyMedZhCn : (IsZhTw ? bodyMedZh : bodyMedEn); } }
        public static Font BodyLarge { get { return IsZhCn ? bodyLargeZhCn : (IsZhTw ? bodyLargeZh : bodyLargeEn); } }
        public static Font SectionTitle { get { return IsZhCn ? sectionTitleZhCn : (IsZhTw ? sectionTitleZh : sectionTitleEn); } }
        public static Font CardTitle { get { return IsZhCn ? cardTitleZhCn : (IsZhTw ? cardTitleZh : cardTitleEn); } }
        public static Font PageTitle { get { return IsZhCn ? pageTitleZhCn : (IsZhTw ? pageTitleZh : pageTitleEn); } }
        public static Font BrandKicker { get { return IsZhCn ? brandKickerZhCn : (IsZhTw ? brandKickerZh : brandKickerEn); } }
        public static Font Small { get { return IsZhCn ? smallZhCn : (IsZhTw ? smallZh : smallEn); } }
        public static Font SmallBold { get { return IsZhCn ? smallBoldZhCn : (IsZhTw ? smallBoldZh : smallBoldEn); } }
        public static Font Badge { get { return IsZhCn ? badgeZhCn : (IsZhTw ? badgeZh : badgeEn); } }
        static bool ContainsCjk(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch >= 0x4E00 && ch <= 0x9FFF) return true;
            }
            return false;
        }

        public static Font Button { get { return IsZhCn ? buttonZhCn : (IsZhTw ? buttonZh : buttonEn); } }
        public static Font ButtonPill { get { return IsZhCn ? buttonPillZhCn : (IsZhTw ? buttonPillZh : buttonPillEn); } }
        public static Font ButtonPillFor(string text)
        {
            if (IsZhCn) return buttonPillZhCn;
            if (IsZhTw) return buttonPillZh;
            if (!string.IsNullOrEmpty(text) && (text.IndexOf('\u7b80') >= 0 || text.IndexOf('\u4f53') >= 0))
                return buttonPillZhCn;
            return ContainsCjk(text) ? buttonPillZh : buttonPillEn;
        }
        public static readonly Font Mono = new Font("Consolas", 9.3f, FontStyle.Regular);
        public static readonly Font MonoLog = new Font("Consolas", 8.6f, FontStyle.Regular);
        public static readonly Font PairCode = new Font("Consolas", 18.5f, FontStyle.Bold);
    }

    enum MuseIconKind
    {
        None,
        CheckCircle,
        InfoCircle,
        WarnCircle,
        ErrorCircle,
        RunningDot,
        SkipCircle,
        Folder,
        Shield,
        Lock,
        Sparkle,
        Globe,
        StepBadge,
        ChevronLeft,
        ChevronRight,
        Copy,
        FolderOpen,
        Terminal,
        Link
    }

    static class MusePalette
    {
        public static readonly Color CanvasBg = Color.FromArgb(244, 248, 255);
        public static readonly Color Surface = Color.White;
        public static readonly Color SurfaceMuted = Color.FromArgb(248, 250, 254);
        public static readonly Color SurfaceHover = Color.FromArgb(242, 247, 255);
        public static readonly Color HeaderRowBg = Color.FromArgb(244, 248, 255);
        public static readonly Color Border = Color.FromArgb(220, 231, 248);
        public static readonly Color BorderHover = Color.FromArgb(165, 204, 252);
        public static readonly Color BorderStrong = Color.FromArgb(147, 197, 253);
        public static readonly Color Hairline = Color.FromArgb(226, 236, 250);
        public static readonly Color RowDivider = Color.FromArgb(237, 243, 252);

        public static readonly Color Primary = Color.FromArgb(0, 100, 224);
        public static readonly Color PrimaryHover = Color.FromArgb(0, 82, 191);
        public static readonly Color PrimaryPressed = Color.FromArgb(0, 66, 158);
        public static readonly Color PrimaryLight = Color.FromArgb(235, 243, 255);
        public static readonly Color PrimaryLightHover = Color.FromArgb(219, 234, 254);
        public static readonly Color PrimaryGradientStart = Color.FromArgb(43, 140, 255);
        public static readonly Color PrimaryGradientEnd = Color.FromArgb(0, 90, 214);
        public static readonly Color PrimaryHoverStart = Color.FromArgb(26, 123, 245);
        public static readonly Color PrimaryHoverEnd = Color.FromArgb(0, 76, 184);

        public static readonly Color SandboxCardBg = Color.FromArgb(245, 249, 255);
        public static readonly Color SandboxCardSelectedBg = Color.FromArgb(236, 244, 255);
        public static readonly Color SandboxCardBorder = Color.FromArgb(191, 217, 254);

        public static readonly Color InkPrimary = Color.FromArgb(15, 23, 42);
        public static readonly Color InkSecondary = Color.FromArgb(71, 85, 105);
        public static readonly Color InkMuted = Color.FromArgb(100, 116, 139);

        public static readonly Color Success = Color.FromArgb(22, 163, 74);
        public static readonly Color SuccessHover = Color.FromArgb(21, 128, 61);
        public static readonly Color SuccessPressed = Color.FromArgb(22, 101, 52);
        public static readonly Color SuccessGradientStart = Color.FromArgb(34, 197, 94);
        public static readonly Color SuccessBg = Color.FromArgb(236, 253, 245);
        public static readonly Color SuccessBorder = Color.FromArgb(167, 243, 208);

        public static readonly Color Danger = Color.FromArgb(220, 38, 38);
        public static readonly Color DangerHover = Color.FromArgb(185, 28, 28);
        public static readonly Color DangerPressed = Color.FromArgb(153, 27, 27);
        public static readonly Color DangerGradientStart = Color.FromArgb(239, 68, 68);
        public static readonly Color DangerBg = Color.FromArgb(255, 246, 246);
        public static readonly Color DangerSelectedBg = Color.FromArgb(254, 240, 240);
        public static readonly Color DangerBorder = Color.FromArgb(254, 202, 202);

        public static readonly Color Warn = Color.FromArgb(180, 83, 9);
        public static readonly Color WarnAccent = Color.FromArgb(217, 119, 6);
        public static readonly Color WarnBg = Color.FromArgb(255, 251, 235);
        public static readonly Color WarnBorder = Color.FromArgb(253, 230, 138);

        public static readonly Color TrackBg = Color.FromArgb(226, 236, 252);
        public static readonly Color DisabledBg = Color.FromArgb(230, 236, 245);
        public static readonly Color DisabledInk = Color.FromArgb(148, 163, 184);

        public const string AppIconIcoResource = "MuseUnleashed.app-icon.ico";
        public const string AppIconPngResource = "MuseUnleashed.app-icon.png";

        static readonly object glyphLock = new object();
        static Bitmap cachedGlyph256;

        public static float DpiScale(Graphics g)
        {
            if (g == null) return 1f;
            return Math.Max(1f, g.DpiX / 96f);
        }

        public static float ControlDpiScale(Control c)
        {
            if (c == null) return 1f;
            try
            {
                using (Graphics g = c.CreateGraphics())
                    return DpiScale(g);
            }
            catch { return 1f; }
        }

        public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0f || rect.Height <= 0f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float maxR = Math.Min(rect.Width, rect.Height) / 2f;
            float r = Math.Max(0f, Math.Min(radius, maxR));
            if (r < 0.5f)
            {
                path.AddRectangle(rect);
                return path;
            }
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

        public static void ApplyWindows11Chrome(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int roundPref = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int));
            }
            catch { }
            try
            {
                int borderColor = 0x00F8E7DC; // #DCE7F8 in COLORREF BGR
                DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(int));
            }
            catch { }
            try
            {
                int captionColor = 0x00FFFFFF; // Pure white title bar (COLORREF BGR)
                DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
            }
            catch { }
            try
            {
                int textColor = 0x002A170F; // #0F172A in COLORREF BGR
                DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int));
            }
            catch { }
        }

        // High-craft 256x256 supersampled original geometric Muse emblem
        // (luminous Muse-blue squircle + fluid double-arch bridge ribbon + sharp 4-point sparkle star).
        static void RenderMuseGlyphHighRes(Graphics g, int size)
        {
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float pad = size * 0.03f;
            RectangleF rect = new RectangleF(pad, pad, size - pad * 2f, size - pad * 2f);
            float radius = rect.Width * 0.28f;
            float s = size;

            using (GraphicsPath bg = CreateRoundedRect(rect, radius))
            {
                // 1. Rich 4-stop luminous Muse-blue diagonal gradient
                using (LinearGradientBrush grad = new LinearGradientBrush(
                    rect, Color.FromArgb(90, 178, 255), Color.FromArgb(0, 62, 166), 44f))
                {
                    ColorBlend blend = new ColorBlend(4);
                    blend.Colors = new Color[]
                    {
                        Color.FromArgb(86, 174, 255),  // #56AEFF luminous sky highlight
                        Color.FromArgb(26, 122, 248),  // #1A7AF8 vivid Muse blue
                        Color.FromArgb(0, 88, 214),    // #0058D6 core Muse blue
                        Color.FromArgb(0, 58, 158)     // #003A9E deep sapphire anchor
                    };
                    blend.Positions = new float[] { 0f, 0.34f, 0.72f, 1f };
                    grad.InterpolationColors = blend;
                    g.FillPath(grad, bg);
                }

                // 2. Soft radial glass glow in upper-left + subtle bottom depth (clipped cleanly)
                GraphicsState gs = g.Save();
                g.SetClip(bg, CombineMode.Intersect);
                using (GraphicsPath radialPath = new GraphicsPath())
                {
                    radialPath.AddEllipse(-s * 0.22f, -s * 0.28f, s * 1.24f, s * 0.96f);
                    using (PathGradientBrush pgb = new PathGradientBrush(radialPath))
                    {
                        pgb.CenterPoint = new PointF(s * 0.30f, s * 0.14f);
                        pgb.CenterColor = Color.FromArgb(62, 255, 255, 255);
                        pgb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 255, 255) };
                        g.FillPath(pgb, radialPath);
                    }
                }
                using (GraphicsPath lowPath = new GraphicsPath())
                {
                    lowPath.AddEllipse(s * 0.22f, s * 0.44f, s * 1.00f, s * 0.88f);
                    using (PathGradientBrush pgb = new PathGradientBrush(lowPath))
                    {
                        pgb.CenterPoint = new PointF(s * 0.86f, s * 0.90f);
                        pgb.CenterColor = Color.FromArgb(46, 0, 24, 84);
                        pgb.SurroundColors = new Color[] { Color.FromArgb(0, 0, 24, 84) };
                        g.FillPath(pgb, lowPath);
                    }
                }
                g.Restore(gs);

                // 3. Hairline satin specular edge (sleek modern finish, zero clunky inner ring)
                float rimInset = size * 0.008f;
                RectangleF rimRect = new RectangleF(
                    rect.X + rimInset, rect.Y + rimInset,
                    rect.Width - rimInset * 2f, rect.Height - rimInset * 2f);
                using (GraphicsPath rimPath = CreateRoundedRect(rimRect, Math.Max(4f, radius - rimInset)))
                using (Pen rimPen = new Pen(Color.FromArgb(42, 255, 255, 255), Math.Max(1.2f, size * 0.008f)))
                    g.DrawPath(rimPen, rimPath);
            }

            // 4. Fluid symmetric bridge/M-wave cubic Bezier ribbon with feathered soft shadow + pure white core
            using (GraphicsPath ribbon = new GraphicsPath())
            {
                ribbon.AddBezier(
                    s * 0.205f, s * 0.715f,
                    s * 0.300f, s * 0.395f,
                    s * 0.422f, s * 0.395f,
                    s * 0.500f, s * 0.585f);
                ribbon.AddBezier(
                    s * 0.500f, s * 0.585f,
                    s * 0.578f, s * 0.395f,
                    s * 0.700f, s * 0.395f,
                    s * 0.795f, s * 0.715f);

                // Feathered 3-pass soft sapphire drop shadow (smooth depth, zero hard outline)
                float[] shOffsets = new float[] { 0.036f, 0.024f, 0.014f };
                float[] shWidths = new float[] { 0.132f, 0.112f, 0.098f };
                int[] shAlphas = new int[] { 16, 24, 30 };
                for (int si = 0; si < shOffsets.Length; si++)
                {
                    GraphicsState shState = g.Save();
                    g.TranslateTransform(0f, s * shOffsets[si]);
                    using (Pen dropPen = new Pen(Color.FromArgb(shAlphas[si], 0, 22, 82), s * shWidths[si]))
                    {
                        dropPen.StartCap = LineCap.Round;
                        dropPen.EndCap = LineCap.Round;
                        dropPen.LineJoin = LineJoin.Round;
                        g.DrawPath(dropPen, ribbon);
                    }
                    g.Restore(shState);
                }

                // Crisp pure-white sculpted core stroke
                using (Pen whitePen = new Pen(Color.White, s * 0.084f))
                {
                    whitePen.StartCap = LineCap.Round;
                    whitePen.EndCap = LineCap.Round;
                    whitePen.LineJoin = LineJoin.Round;
                    g.DrawPath(whitePen, ribbon);
                }
            }

            // 5. Crisp concave 4-point sparkle star above the center crest with soft wide radial aura
            float cx = s * 0.50f;
            float cy = s * 0.265f;
            float ro = s * 0.110f;
            float ctrl = s * 0.016f;

            using (GraphicsPath halo = new GraphicsPath())
            {
                halo.AddEllipse(cx - ro * 1.9f, cy - ro * 1.9f, ro * 3.8f, ro * 3.8f);
                using (PathGradientBrush hb = new PathGradientBrush(halo))
                {
                    hb.CenterPoint = new PointF(cx, cy);
                    hb.CenterColor = Color.FromArgb(68, 255, 255, 255);
                    hb.SurroundColors = new Color[] { Color.FromArgb(0, 255, 255, 255) };
                    g.FillPath(hb, halo);
                }
            }

            using (GraphicsPath starPath = new GraphicsPath())
            {
                PointF top = new PointF(cx, cy - ro);
                PointF right = new PointF(cx + ro, cy);
                PointF bottom = new PointF(cx, cy + ro);
                PointF left = new PointF(cx - ro, cy);
                starPath.AddBezier(top, new PointF(cx + ctrl, cy - ctrl), new PointF(cx + ctrl, cy - ctrl), right);
                starPath.AddBezier(right, new PointF(cx + ctrl, cy + ctrl), new PointF(cx + ctrl, cy + ctrl), bottom);
                starPath.AddBezier(bottom, new PointF(cx - ctrl, cy + ctrl), new PointF(cx - ctrl, cy + ctrl), left);
                starPath.AddBezier(left, new PointF(cx - ctrl, cy - ctrl), new PointF(cx - ctrl, cy - ctrl), top);
                starPath.CloseFigure();
                using (SolidBrush sb = new SolidBrush(Color.White))
                    g.FillPath(sb, starPath);
            }
        }

        static string FindAssetFileOnDisk(string fileName)
        {
            try
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(dir); depth++)
                {
                    string cand = Path.Combine(dir, Path.Combine("assets", fileName));
                    if (File.Exists(cand)) return cand;
                    DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\'));
                    dir = parent != null ? parent.FullName : null;
                }
            }
            catch { }
            return null;
        }

        static Bitmap LoadAppIconPngDetached()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(AppIconPngResource))
                {
                    if (s != null)
                    {
                        using (Image img = Image.FromStream(s))
                        {
                            Bitmap copy = new Bitmap(img.Width, img.Height);
                            using (Graphics g = Graphics.FromImage(copy))
                            {
                                g.Clear(Color.Transparent);
                                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                                g.SmoothingMode = SmoothingMode.HighQuality;
                                g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
                            }
                            return copy;
                        }
                    }
                }
            }
            catch { }
            try
            {
                string diskPath = FindAssetFileOnDisk("muse-unleashed-icon.png");
                if (!string.IsNullOrEmpty(diskPath))
                {
                    using (Image img = Image.FromFile(diskPath))
                    {
                        Bitmap copy = new Bitmap(img.Width, img.Height);
                        using (Graphics g = Graphics.FromImage(copy))
                        {
                            g.Clear(Color.Transparent);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.SmoothingMode = SmoothingMode.HighQuality;
                            g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height));
                        }
                        return copy;
                    }
                }
            }
            catch { }
            return null;
        }

        static Bitmap GetCachedGlyph256()
        {
            lock (glyphLock)
            {
                if (cachedGlyph256 == null)
                {
                    Bitmap fromAsset = LoadAppIconPngDetached();
                    if (fromAsset != null)
                    {
                        cachedGlyph256 = fromAsset;
                    }
                    else
                    {
                        Bitmap bmp = new Bitmap(256, 256);
                        using (Graphics bg = Graphics.FromImage(bmp))
                        {
                            bg.Clear(Color.Transparent);
                            RenderMuseGlyphHighRes(bg, 256);
                        }
                        cachedGlyph256 = bmp;
                    }
                }
                return cachedGlyph256;
            }
        }

        public static void DrawMuseGlyph(Graphics g, Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            Bitmap bmp = GetCachedGlyph256();
            GraphicsState gs = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(bmp, bounds);
            g.Restore(gs);
        }

        public static Icon CreateMuseAppIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream(AppIconIcoResource))
                {
                    if (s != null)
                    {
                        using (Icon ico = new Icon(s))
                            return (Icon)ico.Clone();
                    }
                }
            }
            catch { }
            try
            {
                string diskIco = FindAssetFileOnDisk("muse-unleashed-icon.ico");
                if (!string.IsNullOrEmpty(diskIco))
                {
                    using (Icon ico = new Icon(diskIco))
                        return (Icon)ico.Clone();
                }
            }
            catch { }

            Bitmap hi = GetCachedGlyph256();
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.DrawImage(hi, new Rectangle(0, 0, 32, 32));
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        // Pure anti-aliased GDI+ vector icon renderer (zero emoji tofu, zero external bitmaps).
        public static void DrawVectorIcon(Graphics g, MuseIconKind kind, RectangleF bounds, int stepNumber)
        {
            DrawVectorIcon(g, kind, bounds, stepNumber, Primary);
        }

        public static void DrawVectorIcon(Graphics g, MuseIconKind kind, RectangleF bounds, int stepNumber, Color tint)
        {
            if (kind == MuseIconKind.None || bounds.Width <= 1f || bounds.Height <= 1f) return;
            GraphicsState gs = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float x = bounds.X;
            float y = bounds.Y;
            float w = bounds.Width;
            float h = bounds.Height;
            float cx = x + w / 2f;
            float cy = y + h / 2f;

            if (kind == MuseIconKind.CheckCircle)
            {
                using (SolidBrush b = new SolidBrush(Success))
                    g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.12f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.27f, y + h * 0.52f),
                        new PointF(x + w * 0.44f, y + h * 0.69f),
                        new PointF(x + w * 0.74f, y + h * 0.34f)
                    });
                }
            }
            else if (kind == MuseIconKind.InfoCircle)
            {
                using (SolidBrush b = new SolidBrush(PrimaryLight))
                    g.FillEllipse(b, bounds);
                using (Pen rp = new Pen(BorderStrong, Math.Max(1f, w * 0.06f)))
                    g.DrawEllipse(rp, bounds);
                float dotR = Math.Max(1.1f, w * 0.075f);
                using (SolidBrush db = new SolidBrush(Primary))
                    g.FillEllipse(db, cx - dotR, y + h * 0.25f - dotR, dotR * 2f, dotR * 2f);
                using (Pen lp = new Pen(Primary, Math.Max(1.5f, w * 0.11f)))
                {
                    lp.StartCap = LineCap.Round;
                    lp.EndCap = LineCap.Round;
                    g.DrawLine(lp, cx, y + h * 0.45f, cx, y + h * 0.74f);
                }
            }
            else if (kind == MuseIconKind.WarnCircle)
            {
                using (SolidBrush b = new SolidBrush(WarnBg))
                    g.FillEllipse(b, bounds);
                using (Pen rp = new Pen(WarnBorder, Math.Max(1f, w * 0.065f)))
                    g.DrawEllipse(rp, bounds);
                using (Pen lp = new Pen(WarnAccent, Math.Max(1.6f, w * 0.115f)))
                {
                    lp.StartCap = LineCap.Round;
                    lp.EndCap = LineCap.Round;
                    g.DrawLine(lp, cx, y + h * 0.26f, cx, y + h * 0.56f);
                }
                float dotR = Math.Max(1.1f, w * 0.075f);
                using (SolidBrush db = new SolidBrush(WarnAccent))
                    g.FillEllipse(db, cx - dotR, y + h * 0.73f - dotR, dotR * 2f, dotR * 2f);
            }
            else if (kind == MuseIconKind.ErrorCircle)
            {
                using (SolidBrush b = new SolidBrush(Danger))
                    g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.115f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    g.DrawLine(p, x + w * 0.32f, y + h * 0.32f, x + w * 0.68f, y + h * 0.68f);
                    g.DrawLine(p, x + w * 0.68f, y + h * 0.32f, x + w * 0.32f, y + h * 0.68f);
                }
            }
            else if (kind == MuseIconKind.RunningDot)
            {
                using (SolidBrush outer = new SolidBrush(Color.FromArgb(65, Primary)))
                    g.FillEllipse(outer, bounds);
                float ir = w * 0.26f;
                using (SolidBrush inner = new SolidBrush(Primary))
                    g.FillEllipse(inner, cx - ir, cy - ir, ir * 2f, ir * 2f);
            }
            else if (kind == MuseIconKind.SkipCircle)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(203, 213, 225)))
                    g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.12f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    g.DrawLine(p, x + w * 0.30f, cy, x + w * 0.70f, cy);
                }
            }
            else if (kind == MuseIconKind.Folder)
            {
                DrawSoftIconBadgeBg(g, bounds);
                using (GraphicsPath fp = new GraphicsPath())
                {
                    float fx = x + w * 0.22f;
                    float fy = y + h * 0.30f;
                    float fw = w * 0.56f;
                    float fh = h * 0.42f;
                    fp.AddLine(fx, fy + fh * 0.18f, fx, fy + fh);
                    fp.AddLine(fx, fy + fh, fx + fw, fy + fh);
                    fp.AddLine(fx + fw, fy + fh, fx + fw, fy + fh * 0.22f);
                    fp.AddLine(fx + fw, fy + fh * 0.22f, fx + fw * 0.48f, fy + fh * 0.22f);
                    fp.AddLine(fx + fw * 0.48f, fy + fh * 0.22f, fx + fw * 0.38f, fy);
                    fp.AddLine(fx + fw * 0.38f, fy, fx, fy);
                    fp.CloseFigure();
                    using (Pen p = new Pen(Primary, Math.Max(1.4f, w * 0.068f)))
                    {
                        p.LineJoin = LineJoin.Round;
                        g.DrawPath(p, fp);
                    }
                }
            }
            else if (kind == MuseIconKind.Shield)
            {
                DrawSoftIconBadgeBg(g, bounds);
                using (GraphicsPath sp = new GraphicsPath())
                {
                    sp.AddLines(new PointF[]
                    {
                        new PointF(cx, y + h * 0.21f),
                        new PointF(x + w * 0.75f, y + h * 0.32f),
                        new PointF(x + w * 0.72f, y + h * 0.60f),
                        new PointF(cx, y + h * 0.79f),
                        new PointF(x + w * 0.28f, y + h * 0.60f),
                        new PointF(x + w * 0.25f, y + h * 0.32f)
                    });
                    sp.CloseFigure();
                    using (Pen p = new Pen(Primary, Math.Max(1.4f, w * 0.068f)))
                    {
                        p.LineJoin = LineJoin.Round;
                        g.DrawPath(p, sp);
                    }
                }
                using (Pen ck = new Pen(Primary, Math.Max(1.3f, w * 0.068f)))
                {
                    ck.StartCap = LineCap.Round;
                    ck.EndCap = LineCap.Round;
                    ck.LineJoin = LineJoin.Round;
                    g.DrawLines(ck, new PointF[]
                    {
                        new PointF(x + w * 0.39f, y + h * 0.51f),
                        new PointF(x + w * 0.47f, y + h * 0.59f),
                        new PointF(x + w * 0.62f, y + h * 0.43f)
                    });
                }
            }
            else if (kind == MuseIconKind.Lock)
            {
                DrawSoftIconBadgeBg(g, bounds);
                using (Pen arcPen = new Pen(Primary, Math.Max(1.4f, w * 0.068f)))
                {
                    g.DrawArc(arcPen, x + w * 0.34f, y + h * 0.23f, w * 0.32f, h * 0.30f, 180f, 180f);
                    g.DrawLine(arcPen, x + w * 0.34f, y + h * 0.38f, x + w * 0.34f, y + h * 0.47f);
                    g.DrawLine(arcPen, x + w * 0.66f, y + h * 0.38f, x + w * 0.66f, y + h * 0.47f);
                }
                RectangleF body = new RectangleF(x + w * 0.27f, y + h * 0.46f, w * 0.46f, h * 0.31f);
                using (GraphicsPath bp = CreateRoundedRect(body, Math.Max(2f, w * 0.08f)))
                using (Pen pen = new Pen(Primary, Math.Max(1.4f, w * 0.068f)))
                    g.DrawPath(pen, bp);
                float kr = Math.Max(1.2f, w * 0.055f);
                using (SolidBrush kb = new SolidBrush(Primary))
                    g.FillEllipse(kb, cx - kr, y + h * 0.61f - kr, kr * 2f, kr * 2f);
            }
            else if (kind == MuseIconKind.Sparkle)
            {
                DrawSoftIconBadgeBg(g, bounds);
                float ro = w * 0.26f;
                float ctrl = w * 0.045f;
                using (GraphicsPath star = new GraphicsPath())
                {
                    PointF top = new PointF(cx, cy - ro);
                    PointF right = new PointF(cx + ro, cy);
                    PointF bottom = new PointF(cx, cy + ro);
                    PointF left = new PointF(cx - ro, cy);
                    star.AddBezier(top, new PointF(cx + ctrl, cy - ctrl), new PointF(cx + ctrl, cy - ctrl), right);
                    star.AddBezier(right, new PointF(cx + ctrl, cy + ctrl), new PointF(cx + ctrl, cy + ctrl), bottom);
                    star.AddBezier(bottom, new PointF(cx - ctrl, cy + ctrl), new PointF(cx - ctrl, cy + ctrl), left);
                    star.AddBezier(left, new PointF(cx - ctrl, cy - ctrl), new PointF(cx - ctrl, cy - ctrl), top);
                    star.CloseFigure();
                    using (SolidBrush sb = new SolidBrush(Primary))
                        g.FillPath(sb, star);
                }
            }
            else if (kind == MuseIconKind.Globe)
            {
                float r = Math.Min(w, h) * 0.42f;
                RectangleF cr = new RectangleF(cx - r, cy - r, r * 2f, r * 2f);
                using (Pen p = new Pen(tint, Math.Max(1.15f, w * 0.095f)))
                {
                    g.DrawEllipse(p, cr);
                    g.DrawEllipse(p, cx - r * 0.46f, cy - r, r * 0.92f, r * 2f);
                    g.DrawLine(p, cx - r * 0.94f, cy, cx + r * 0.94f, cy);
                }
            }
            else if (kind == MuseIconKind.ChevronLeft)
            {
                using (Pen p = new Pen(tint, Math.Max(1.5f, w * 0.135f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.64f, y + h * 0.22f),
                        new PointF(x + w * 0.34f, cy),
                        new PointF(x + w * 0.64f, y + h * 0.78f)
                    });
                }
            }
            else if (kind == MuseIconKind.ChevronRight)
            {
                using (Pen p = new Pen(tint, Math.Max(1.5f, w * 0.135f)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.36f, y + h * 0.22f),
                        new PointF(x + w * 0.66f, cy),
                        new PointF(x + w * 0.36f, y + h * 0.78f)
                    });
                }
            }
            else if (kind == MuseIconKind.Copy)
            {
                float sw = Math.Max(1.25f, w * 0.10f);
                using (Pen p = new Pen(tint, sw))
                {
                    p.LineJoin = LineJoin.Round;
                    RectangleF front = new RectangleF(x + w * 0.34f, y + h * 0.34f, w * 0.50f, h * 0.52f);
                    using (GraphicsPath fp = CreateRoundedRect(front, Math.Max(1.5f, w * 0.10f)))
                        g.DrawPath(p, fp);
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.28f, y + h * 0.66f),
                        new PointF(x + w * 0.18f, y + h * 0.66f),
                        new PointF(x + w * 0.18f, y + h * 0.16f),
                        new PointF(x + w * 0.66f, y + h * 0.16f),
                        new PointF(x + w * 0.66f, y + h * 0.28f)
                    });
                }
            }
            else if (kind == MuseIconKind.FolderOpen)
            {
                float sw = Math.Max(1.25f, w * 0.10f);
                using (GraphicsPath fp = new GraphicsPath())
                {
                    float fx = x + w * 0.12f;
                    float fy = y + h * 0.22f;
                    float fw = w * 0.76f;
                    float fh = h * 0.56f;
                    fp.AddLine(fx, fy + fh * 0.22f, fx, fy + fh);
                    fp.AddLine(fx, fy + fh, fx + fw, fy + fh);
                    fp.AddLine(fx + fw, fy + fh, fx + fw, fy + fh * 0.24f);
                    fp.AddLine(fx + fw, fy + fh * 0.24f, fx + fw * 0.50f, fy + fh * 0.24f);
                    fp.AddLine(fx + fw * 0.50f, fy + fh * 0.24f, fx + fw * 0.38f, fy);
                    fp.AddLine(fx + fw * 0.38f, fy, fx, fy);
                    fp.CloseFigure();
                    using (Pen p = new Pen(tint, sw))
                    {
                        p.LineJoin = LineJoin.Round;
                        g.DrawPath(p, fp);
                    }
                }
            }
            else if (kind == MuseIconKind.Terminal)
            {
                float sw = Math.Max(1.3f, w * 0.105f);
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    RectangleF frame = new RectangleF(x + w * 0.12f, y + h * 0.18f, w * 0.76f, h * 0.64f);
                    using (GraphicsPath rp = CreateRoundedRect(frame, Math.Max(1.8f, w * 0.12f)))
                        g.DrawPath(p, rp);
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(x + w * 0.28f, y + h * 0.38f),
                        new PointF(x + w * 0.44f, cy),
                        new PointF(x + w * 0.28f, y + h * 0.62f)
                    });
                    g.DrawLine(p, x + w * 0.52f, y + h * 0.62f, x + w * 0.70f, y + h * 0.62f);
                }
            }
            else if (kind == MuseIconKind.Link)
            {
                float sw = Math.Max(1.35f, w * 0.11f);
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    GraphicsState lgs = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(-45f);
                    float rw = w * 0.34f;
                    float rh = h * 0.24f;
                    using (GraphicsPath p1 = CreateRoundedRect(new RectangleF(-rw * 1.15f, -rh / 2f, rw, rh), rh / 2f))
                        g.DrawPath(p, p1);
                    using (GraphicsPath p2 = CreateRoundedRect(new RectangleF(rw * 0.15f, -rh / 2f, rw, rh), rh / 2f))
                        g.DrawPath(p, p2);
                    g.DrawLine(p, -rw * 0.35f, 0f, rw * 0.35f, 0f);
                    g.Restore(lgs);
                }
            }
            else if (kind == MuseIconKind.StepBadge)
            {
                using (SolidBrush b = new SolidBrush(PrimaryLight))
                    g.FillEllipse(b, bounds);
                using (Pen rp = new Pen(BorderStrong, Math.Max(1f, w * 0.055f)))
                    g.DrawEllipse(rp, bounds);
                Rectangle tr = Rectangle.Round(bounds);
                tr.Offset(0, -1);
                TextRenderer.DrawText(
                    g, stepNumber.ToString(), MuseFonts.SmallBold, tr, Primary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }

            g.Restore(gs);
        }

        static void DrawSoftIconBadgeBg(Graphics g, RectangleF bounds)
        {
            using (GraphicsPath p = CreateRoundedRect(bounds, bounds.Width * 0.28f))
            {
                using (SolidBrush b = new SolidBrush(PrimaryLight))
                    g.FillPath(b, p);
                using (Pen rp = new Pen(Color.FromArgb(207, 226, 253), 1f))
                    g.DrawPath(rp, p);
            }
        }

        public static Color GetOpaqueParentColor(Control c)
        {
            Control cur = c != null ? c.Parent : null;
            while (cur != null)
            {
                if (cur.BackColor.A == 255 && cur.BackColor != Color.Transparent)
                    return cur.BackColor;
                cur = cur.Parent;
            }
            return CanvasBg;
        }
    }

    class RoundedCardPanel : Panel
    {
        float cornerRadius = 14f;
        Color fillColor = MusePalette.Surface;
        Color borderColor = MusePalette.Border;
        float borderThickness = 1f;
        bool drawSoftShadow = true;
        Color accentBarColor = Color.Transparent;
        float accentBarWidth = 4f;

        public RoundedCardPanel()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = MusePalette.Surface;
            Padding = new Padding(16);
        }

        public float CornerRadius
        {
            get { return cornerRadius; }
            set { cornerRadius = Math.Max(0f, value); Invalidate(); }
        }

        public Color FillColor
        {
            get { return fillColor; }
            set
            {
                fillColor = value;
                BackColor = value;
                Invalidate();
            }
        }

        public Color BorderColor
        {
            get { return borderColor; }
            set { borderColor = value; Invalidate(); }
        }

        public float BorderThickness
        {
            get { return borderThickness; }
            set { borderThickness = Math.Max(0f, value); Invalidate(); }
        }

        public bool DrawSoftShadow
        {
            get { return drawSoftShadow; }
            set { drawSoftShadow = value; Invalidate(); }
        }

        public Color AccentBarColor
        {
            get { return accentBarColor; }
            set { accentBarColor = value; Invalidate(); }
        }

        public float AccentBarWidth
        {
            get { return accentBarWidth; }
            set { accentBarWidth = Math.Max(0f, value); Invalidate(); }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Color outer = MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush b = new SolidBrush(outer))
            {
                e.Graphics.FillRectangle(b, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float dpi = MusePalette.DpiScale(g);
            float scaledR = cornerRadius * dpi;
            float shPadY = drawSoftShadow ? (3f * dpi) : 0f;
            float shPadX = drawSoftShadow ? (1f * dpi) : 0f;
            float inset = Math.Max(0.6f, (borderThickness * dpi) / 2f);
            RectangleF cardRect = new RectangleF(
                inset + shPadX,
                inset,
                Width - (inset + shPadX) * 2f - 0.5f,
                Height - inset * 2f - shPadY - 0.5f);
            if (cardRect.Width <= 2f || cardRect.Height <= 2f) return;

            if (drawSoftShadow)
            {
                RectangleF sh2 = new RectangleF(cardRect.X - 0.5f * dpi, cardRect.Y + 2.4f * dpi, cardRect.Width + 1.0f * dpi, cardRect.Height);
                using (GraphicsPath p2 = MusePalette.CreateRoundedRect(sh2, scaledR))
                using (SolidBrush b2 = new SolidBrush(Color.FromArgb(14, 15, 45, 110)))
                    g.FillPath(b2, p2);

                RectangleF sh1 = new RectangleF(cardRect.X, cardRect.Y + 1.2f * dpi, cardRect.Width, cardRect.Height);
                using (GraphicsPath p1 = MusePalette.CreateRoundedRect(sh1, scaledR))
                using (SolidBrush b1 = new SolidBrush(Color.FromArgb(20, 15, 45, 110)))
                    g.FillPath(b1, p1);
            }

            using (GraphicsPath path = MusePalette.CreateRoundedRect(cardRect, scaledR))
            {
                using (SolidBrush fill = new SolidBrush(fillColor))
                    g.FillPath(fill, path);

                if (accentBarColor != Color.Transparent && accentBarWidth > 0f)
                {
                    // Sleek inset pill-rounded accent bar (avoids corner-crescent distortion on rounded cards)
                    float barW = Math.Max(2.5f, accentBarWidth * dpi);
                    float padV = Math.Min(cardRect.Height * 0.22f, 10f * dpi);
                    float barH = Math.Max(barW, cardRect.Height - padV * 2f);
                    RectangleF barRect = new RectangleF(
                        cardRect.X + 4.5f * dpi,
                        cardRect.Y + (cardRect.Height - barH) / 2f,
                        barW,
                        barH);
                    using (GraphicsPath bp = MusePalette.CreateRoundedRect(barRect, barW / 2f))
                    using (SolidBrush ab = new SolidBrush(accentBarColor))
                        g.FillPath(ab, bp);
                }

                if (borderThickness > 0f && borderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(borderColor, borderThickness))
                        g.DrawPath(pen, path);
                }
            }
        }
    }

    enum MuseButtonVariant
    {
        Primary,
        Secondary,
        Success,
        Danger,
        GhostPill
    }

    class MuseButton : Button
    {
        MuseButtonVariant variant = MuseButtonVariant.Secondary;
        MuseIconKind iconKind = MuseIconKind.None;
        bool iconOnRight = false;
        float cornerRadius = 10f;
        bool isHovered = false;
        bool isPressed = false;

        public MuseButton()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = MuseFonts.Button;
            UseVisualStyleBackColor = false;
        }

        public MuseButtonVariant Variant
        {
            get { return variant; }
            set
            {
                variant = value;
                if (variant == MuseButtonVariant.GhostPill)
                {
                    cornerRadius = 16f;
                    Font = MuseFonts.ButtonPill;
                }
                else
                {
                    cornerRadius = 10f;
                    Font = MuseFonts.Button;
                }
                Invalidate();
            }
        }

        public void RefreshThemeFont()
        {
            Font = (variant == MuseButtonVariant.GhostPill) ? MuseFonts.ButtonPillFor(Text) : MuseFonts.Button;
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            if (variant == MuseButtonVariant.GhostPill)
            {
                Font desired = MuseFonts.ButtonPillFor(Text);
                if (Font != desired) Font = desired;
            }
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
            base.OnTextChanged(e);
        }

        public MuseIconKind IconKind
        {
            get { return iconKind; }
            set
            {
                iconKind = value;
                if (AutoSize) Size = GetPreferredSize(Size.Empty);
                Invalidate();
            }
        }

        public bool IconOnRight
        {
            get { return iconOnRight; }
            set { iconOnRight = value; Invalidate(); }
        }

        public float CornerRadius
        {
            get { return cornerRadius; }
            set { cornerRadius = Math.Max(0f, value); Invalidate(); }
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            float dpi = MusePalette.ControlDpiScale(this);
            Size textSz = TextRenderer.MeasureText(Text ?? "", Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int iconW = iconKind != MuseIconKind.None ? (int)Math.Ceiling(20f * dpi) : 0;
            int padW = (int)Math.Ceiling((variant == MuseButtonVariant.GhostPill ? 28f : 34f) * dpi);
            int minH = (int)Math.Ceiling((variant == MuseButtonVariant.GhostPill ? 30f : 38f) * dpi);
            int w = Math.Max(MinimumSize.Width, textSz.Width + iconW + padW);
            int h = Math.Max(MinimumSize.Height, Math.Max(minH, textSz.Height + (int)Math.Ceiling((variant == MuseButtonVariant.GhostPill ? 10f : 14f) * dpi)));
            return new Size(w, h);
        }

        protected override void OnMouseEnter(EventArgs e) { isHovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { isHovered = false; isPressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { isPressed = true; Invalidate(); } base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { isPressed = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnKeyDown(KeyEventArgs kevent) { if (kevent.KeyCode == Keys.Space) { isPressed = true; Invalidate(); } base.OnKeyDown(kevent); }
        protected override void OnKeyUp(KeyEventArgs kevent) { if (kevent.KeyCode == Keys.Space) { isPressed = false; Invalidate(); } base.OnKeyUp(kevent); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { isPressed = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (!Enabled) { isHovered = false; isPressed = false; }
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpi = MusePalette.DpiScale(g);
            Color outer = MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush clearBrush = new SolidBrush(outer))
                g.FillRectangle(clearBrush, ClientRectangle);

            bool filledCta = Enabled && (variant == MuseButtonVariant.Primary || variant == MuseButtonVariant.Success || variant == MuseButtonVariant.Danger);
            float shOff = (filledCta && !isPressed) ? (1.5f * dpi) : 0f;
            float r = cornerRadius * dpi;
            RectangleF rect = new RectangleF(1f, 1f + (isPressed ? 0.6f * dpi : 0f), Width - 2.5f, Height - 2.5f - shOff);
            if (rect.Width <= 2f || rect.Height <= 2f) return;

            if (filledCta && !isPressed)
            {
                RectangleF shRect = new RectangleF(rect.X, rect.Y + 1.5f * dpi, rect.Width, rect.Height);
                Color shColor = variant == MuseButtonVariant.Primary
                    ? Color.FromArgb(46, 0, 90, 214)
                    : (variant == MuseButtonVariant.Success ? Color.FromArgb(42, 22, 163, 74) : Color.FromArgb(42, 220, 38, 38));
                using (GraphicsPath sp = MusePalette.CreateRoundedRect(shRect, r))
                using (SolidBrush sb = new SolidBrush(shColor))
                    g.FillPath(sb, sp);
            }

            Color textColor = Color.White;
            Color borderColor = Color.Transparent;
            float borderWidth = 0f;

            using (GraphicsPath path = MusePalette.CreateRoundedRect(rect, r))
            {
                if (!Enabled)
                {
                    using (SolidBrush b = new SolidBrush(MusePalette.DisabledBg))
                        g.FillPath(b, path);
                    textColor = MusePalette.DisabledInk;
                }
                else if (variant == MuseButtonVariant.Primary)
                {
                    if (isPressed)
                    {
                        using (SolidBrush b = new SolidBrush(MusePalette.PrimaryPressed))
                            g.FillPath(b, path);
                    }
                    else if (isHovered)
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(
                            rect, MusePalette.PrimaryHoverStart, MusePalette.PrimaryHoverEnd, 90f))
                            g.FillPath(b, path);
                    }
                    else
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(
                            rect, MusePalette.PrimaryGradientStart, MusePalette.PrimaryGradientEnd, 90f))
                            g.FillPath(b, path);
                    }
                    if (!isPressed)
                    {
                        RectangleF topRim = new RectangleF(rect.X + 1f, rect.Y + 1f, rect.Width - 2f, rect.Height - 2f);
                        using (GraphicsPath trp = MusePalette.CreateRoundedRect(topRim, Math.Max(2f, r - 1f)))
                        using (Pen sheen = new Pen(Color.FromArgb(52, 255, 255, 255), 1f))
                            g.DrawPath(sheen, trp);
                    }
                    textColor = Color.White;
                }
                else if (variant == MuseButtonVariant.Success)
                {
                    if (isPressed)
                    {
                        using (SolidBrush b = new SolidBrush(MusePalette.SuccessPressed)) g.FillPath(b, path);
                    }
                    else
                    {
                        Color topC = isHovered ? MusePalette.Success : MusePalette.SuccessGradientStart;
                        Color botC = isHovered ? MusePalette.SuccessHover : MusePalette.Success;
                        using (LinearGradientBrush b = new LinearGradientBrush(rect, topC, botC, 90f))
                            g.FillPath(b, path);
                    }
                    textColor = Color.White;
                }
                else if (variant == MuseButtonVariant.Danger)
                {
                    if (isPressed)
                    {
                        using (SolidBrush b = new SolidBrush(MusePalette.DangerPressed)) g.FillPath(b, path);
                    }
                    else
                    {
                        Color topC = isHovered ? MusePalette.Danger : MusePalette.DangerGradientStart;
                        Color botC = isHovered ? MusePalette.DangerHover : MusePalette.Danger;
                        using (LinearGradientBrush b = new LinearGradientBrush(rect, topC, botC, 90f))
                            g.FillPath(b, path);
                    }
                    textColor = Color.White;
                }
                else if (variant == MuseButtonVariant.GhostPill)
                {
                    Color c = isPressed ? Color.FromArgb(204, 226, 254) : (isHovered ? MusePalette.PrimaryLightHover : MusePalette.PrimaryLight);
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, path);
                    borderColor = isHovered ? MusePalette.BorderStrong : Color.FromArgb(196, 220, 253);
                    borderWidth = 1.0f;
                    textColor = MusePalette.Primary;
                }
                else
                {
                    Color c = isPressed ? MusePalette.PrimaryLight : (isHovered ? MusePalette.SurfaceHover : Color.White);
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, path);
                    borderColor = isHovered ? MusePalette.Primary : MusePalette.Border;
                    borderWidth = 1.15f;
                    textColor = isHovered ? MusePalette.Primary : MusePalette.InkPrimary;
                }

                if (borderWidth > 0f && borderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(borderColor, borderWidth))
                        g.DrawPath(pen, path);
                }

                if (Focused && ShowFocusCues && Enabled)
                {
                    RectangleF focusRect = new RectangleF(rect.X + 2.5f, rect.Y + 2.5f, rect.Width - 5f, rect.Height - 5f);
                    using (GraphicsPath fp = MusePalette.CreateRoundedRect(focusRect, Math.Max(2f, r - 2.5f)))
                    using (Pen fpen = new Pen(filledCta ? Color.FromArgb(205, 255, 255, 255) : MusePalette.Primary, 1.2f))
                    {
                        fpen.DashStyle = DashStyle.Dot;
                        g.DrawPath(fpen, fp);
                    }
                }
            }

            string label = Text ?? "";
            if (iconKind != MuseIconKind.None)
            {
                float iconSize = 13.5f * dpi;
                float gap = 5.5f * dpi;
                Size textSz = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                float totalW = iconSize + gap + textSz.Width;
                float startX = rect.X + (rect.Width - totalW) / 2f;
                float iconY = rect.Y + (rect.Height - iconSize) / 2f;
                if (iconOnRight)
                {
                    Rectangle textRect = new Rectangle(
                        (int)Math.Round(startX),
                        (int)Math.Round(rect.Y),
                        Math.Max(10, (int)Math.Ceiling(textSz.Width + 4f)),
                        (int)Math.Round(rect.Height));
                    TextRenderer.DrawText(
                        g, label, Font, textRect, textColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                    MusePalette.DrawVectorIcon(g, iconKind, new RectangleF(startX + textSz.Width + gap, iconY, iconSize, iconSize), 0, textColor);
                }
                else
                {
                    MusePalette.DrawVectorIcon(g, iconKind, new RectangleF(startX, iconY, iconSize, iconSize), 0, textColor);
                    Rectangle textRect = new Rectangle(
                        (int)Math.Round(startX + iconSize + gap),
                        (int)Math.Round(rect.Y),
                        Math.Max(10, (int)Math.Ceiling(textSz.Width + 6f)),
                        (int)Math.Round(rect.Height));
                    TextRenderer.DrawText(
                        g, label, Font, textRect, textColor,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }
            }
            else
            {
                TextRenderer.DrawText(
                    g, label, Font, Rectangle.Round(rect), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    enum MuseProgressState
    {
        Running,
        Success,
        Error
    }

    class MuseProgressBar : Control
    {
        int minimum = 0;
        int maximum = 100;
        int val = 0;
        MuseProgressState state = MuseProgressState.Running;
        System.Windows.Forms.Timer shimmerTimer;
        float shimmerPos = -0.35f;

        public MuseProgressBar()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            Height = 14;
            MinimumSize = new Size(40, 10);
        }

        public int Minimum
        {
            get { return minimum; }
            set { minimum = value; if (val < minimum) val = minimum; Invalidate(); }
        }

        public int Maximum
        {
            get { return maximum; }
            set { maximum = Math.Max(minimum + 1, value); if (val > maximum) val = maximum; Invalidate(); }
        }

        public int Value
        {
            get { return val; }
            set
            {
                int clamped = Math.Max(minimum, Math.Min(maximum, value));
                if (clamped != val)
                {
                    val = clamped;
                    SyncShimmerTimer();
                    Invalidate();
                }
            }
        }

        public MuseProgressState State
        {
            get { return state; }
            set
            {
                state = value;
                SyncShimmerTimer();
                Invalidate();
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SyncShimmerTimer();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            SyncShimmerTimer();
        }

        void SyncShimmerTimer()
        {
            bool shouldRun = IsHandleCreated && Visible && !IsDisposed && state == MuseProgressState.Running && val > minimum;
            if (shouldRun)
            {
                if (shimmerTimer == null)
                {
                    shimmerTimer = new System.Windows.Forms.Timer();
                    shimmerTimer.Interval = 50;
                    shimmerTimer.Tick += delegate
                    {
                        if (IsDisposed || !Visible || state != MuseProgressState.Running)
                        {
                            StopShimmerTimer();
                            return;
                        }
                        shimmerPos += 0.045f;
                        if (shimmerPos > 1.35f) shimmerPos = -0.35f;
                        Invalidate();
                    };
                }
                if (!shimmerTimer.Enabled) shimmerTimer.Start();
            }
            else
            {
                StopShimmerTimer();
            }
        }

        void StopShimmerTimer()
        {
            if (shimmerTimer != null)
            {
                try { shimmerTimer.Stop(); } catch { }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && shimmerTimer != null)
            {
                try { shimmerTimer.Stop(); shimmerTimer.Dispose(); } catch { }
                shimmerTimer = null;
            }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            Color outer = MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush clear = new SolidBrush(outer))
                g.FillRectangle(clear, ClientRectangle);

            RectangleF track = new RectangleF(0.5f, 1f, Width - 1.5f, Height - 2f);
            if (track.Width <= 4f || track.Height <= 3f) return;
            float radius = track.Height / 2f;

            using (GraphicsPath tp = MusePalette.CreateRoundedRect(track, radius))
            {
                using (SolidBrush tb = new SolidBrush(MusePalette.TrackBg))
                    g.FillPath(tb, tp);
                using (Pen tpen = new Pen(Color.FromArgb(207, 223, 248), 0.9f))
                    g.DrawPath(tpen, tp);
            }

            float ratio = (float)(val - minimum) / (float)(maximum - minimum);
            if (ratio <= 0f) return;
            float fillW = Math.Max(track.Height, track.Width * ratio);
            if (fillW > track.Width) fillW = track.Width;
            RectangleF fillRect = new RectangleF(track.X, track.Y, fillW, track.Height);

            using (GraphicsPath fp = MusePalette.CreateRoundedRect(fillRect, radius))
            {
                if (state == MuseProgressState.Success)
                {
                    using (LinearGradientBrush fb = new LinearGradientBrush(
                        fillRect, MusePalette.SuccessGradientStart, MusePalette.Success, 0f))
                        g.FillPath(fb, fp);
                }
                else if (state == MuseProgressState.Error)
                {
                    using (LinearGradientBrush fb = new LinearGradientBrush(
                        fillRect, MusePalette.DangerGradientStart, MusePalette.Danger, 0f))
                        g.FillPath(fb, fp);
                }
                else
                {
                    using (LinearGradientBrush fb = new LinearGradientBrush(
                        fillRect, MusePalette.PrimaryGradientStart, MusePalette.PrimaryGradientEnd, 0f))
                        g.FillPath(fb, fp);

                    if (fillW > 24f)
                    {
                        GraphicsState gs = g.Save();
                        g.SetClip(fp, CombineMode.Intersect);
                        float bandW = Math.Max(28f, fillW * 0.34f);
                        float bandX = fillRect.X + shimmerPos * (fillW + bandW) - bandW;
                        RectangleF band = new RectangleF(bandX, fillRect.Y, bandW, fillRect.Height);
                        using (LinearGradientBrush sb = new LinearGradientBrush(
                            band, Color.FromArgb(0, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 0f))
                        {
                            ColorBlend cb = new ColorBlend(3);
                            cb.Colors = new Color[]
                            {
                                Color.FromArgb(0, 255, 255, 255),
                                Color.FromArgb(90, 255, 255, 255),
                                Color.FromArgb(0, 255, 255, 255)
                            };
                            cb.Positions = new float[] { 0f, 0.5f, 1f };
                            sb.InterpolationColors = cb;
                            g.FillRectangle(sb, band);
                        }
                        g.Restore(gs);
                    }
                }
            }
        }
    }

    class RoundedInputBox : RoundedCardPanel
    {
        readonly TextBox inner;
        bool isHovered = false;
        Color readOnlyFillColor = Color.FromArgb(243, 246, 252);

        public RoundedInputBox()
        {
            CornerRadius = 9f;
            DrawSoftShadow = false;
            BorderColor = MusePalette.Border;
            BorderThickness = 1.15f;
            FillColor = Color.White;
            Padding = new Padding(10, 4, 10, 4);
            Height = 36;

            inner = new TextBox();
            inner.BorderStyle = BorderStyle.None;
            inner.BackColor = Color.White;
            inner.ForeColor = MusePalette.InkPrimary;
            inner.Font = MuseFonts.Body;
            inner.Enter += delegate { RefreshBorderStyle(); };
            inner.Leave += delegate { RefreshBorderStyle(); };
            inner.MouseEnter += delegate { isHovered = true; RefreshBorderStyle(); };
            inner.MouseLeave += delegate { UpdateHoverFromCursor(); };
            inner.ReadOnlyChanged += delegate { SyncSurfaceColor(); };
            inner.FontChanged += delegate { CenterInnerTextBox(); };
            Controls.Add(inner);

            MouseEnter += delegate { isHovered = true; RefreshBorderStyle(); };
            MouseLeave += delegate { UpdateHoverFromCursor(); };
            Click += delegate { if (inner.Enabled) inner.Focus(); };
        }

        public TextBox InnerTextBox { get { return inner; } }

        public Color ReadOnlyFillColor
        {
            get { return readOnlyFillColor; }
            set { readOnlyFillColor = value; SyncSurfaceColor(); }
        }

        void UpdateHoverFromCursor()
        {
            if (IsDisposed) return;
            Point pt = PointToClient(Control.MousePosition);
            bool inside = ClientRectangle.Contains(pt);
            if (isHovered != inside)
            {
                isHovered = inside;
                RefreshBorderStyle();
            }
        }

        public void SetInputEnabled(bool enabled)
        {
            Enabled = enabled;
            inner.Enabled = enabled;
            SyncSurfaceColor();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            CenterInnerTextBox();
        }

        protected override void OnResize(EventArgs eventargs)
        {
            base.OnResize(eventargs);
            CenterInnerTextBox();
        }

        void CenterInnerTextBox()
        {
            if (inner == null || inner.IsDisposed) return;
            int padL = Math.Max(8, Padding.Left);
            int padR = Math.Max(8, Padding.Right);
            int availW = Math.Max(16, Width - padL - padR);
            if (inner.Multiline)
            {
                int padT = Math.Max(6, Padding.Top);
                int padB = Math.Max(6, Padding.Bottom);
                int availH = Math.Max(18, Height - padT - padB);
                inner.Bounds = new Rectangle(padL, padT, availW, availH);
            }
            else
            {
                int tbH = inner.PreferredHeight;
                int top = Math.Max(2, (Height - tbH) / 2);
                inner.Bounds = new Rectangle(padL, top, availW, tbH);
            }
        }

        void RefreshBorderStyle()
        {
            if (!Enabled)
            {
                BorderColor = Color.FromArgb(226, 232, 240);
                BorderThickness = 1.0f;
            }
            else if (inner.Focused && !inner.ReadOnly)
            {
                BorderColor = MusePalette.Primary;
                BorderThickness = 1.7f;
            }
            else if (isHovered && !inner.ReadOnly)
            {
                BorderColor = MusePalette.BorderHover;
                BorderThickness = 1.25f;
            }
            else
            {
                BorderColor = MusePalette.Border;
                BorderThickness = 1.15f;
            }
        }

        void SyncSurfaceColor()
        {
            Color bg = (!Enabled || inner.ReadOnly) ? readOnlyFillColor : Color.White;
            FillColor = bg;
            inner.BackColor = bg;
            inner.ForeColor = Enabled ? MusePalette.InkPrimary : MusePalette.InkMuted;
            RefreshBorderStyle();
        }
    }

    class MusePillBadge : Control
    {
        Color fillColor = MusePalette.PrimaryLight;
        Color borderColor = MusePalette.BorderStrong;
        Color textColor = MusePalette.Primary;
        MuseIconKind iconKind = MuseIconKind.None;

        public MusePillBadge()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            Font = MuseFonts.Badge;
            Height = 24;
            AutoSize = true;
        }

        public Color FillColor { get { return fillColor; } set { fillColor = value; Invalidate(); } }
        public Color BorderColor { get { return borderColor; } set { borderColor = value; Invalidate(); } }
        public Color TextColor { get { return textColor; } set { textColor = value; Invalidate(); } }

        public MuseIconKind IconKind
        {
            get { return iconKind; }
            set
            {
                iconKind = value;
                if (AutoSize) Size = GetPreferredSize(Size.Empty);
                Invalidate();
            }
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            float dpi = MusePalette.ControlDpiScale(this);
            Font f = MuseFonts.Badge;
            if (Font != f) Font = f;
            Size sz = TextRenderer.MeasureText(Text ?? "", f, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int iconW = iconKind != MuseIconKind.None ? (int)Math.Ceiling(18f * dpi) : 0;
            int w = sz.Width + iconW + (int)Math.Ceiling(22f * dpi);
            int h = Math.Max((int)Math.Ceiling(25f * dpi), sz.Height + (int)Math.Ceiling(8f * dpi));
            return new Size(w, h);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
            base.OnTextChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpi = MusePalette.DpiScale(g);
            Font f = MuseFonts.Badge;
            Color outer = MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush clear = new SolidBrush(outer))
                g.FillRectangle(clear, ClientRectangle);

            RectangleF rect = new RectangleF(0.7f, 0.7f, Width - 1.6f, Height - 1.6f);
            if (rect.Width <= 2f || rect.Height <= 2f) return;

            using (GraphicsPath path = MusePalette.CreateRoundedRect(rect, rect.Height / 2f))
            {
                using (SolidBrush b = new SolidBrush(fillColor))
                    g.FillPath(b, path);
                if (borderColor != Color.Transparent)
                {
                    using (Pen pen = new Pen(borderColor, 1.0f))
                        g.DrawPath(pen, path);
                }
            }

            string label = Text ?? "";
            if (iconKind != MuseIconKind.None)
            {
                float iconSize = 13.5f * dpi;
                float gap = 5.5f * dpi;
                Size tsz = TextRenderer.MeasureText(g, label, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                float totalW = iconSize + gap + tsz.Width;
                float sx = rect.X + (rect.Width - totalW) / 2f;
                float iy = rect.Y + (rect.Height - iconSize) / 2f;
                MusePalette.DrawVectorIcon(g, iconKind, new RectangleF(sx, iy, iconSize, iconSize), 0, textColor);
                Rectangle tr = new Rectangle(
                    (int)Math.Round(sx + iconSize + gap),
                    (int)Math.Round(rect.Y),
                    Math.Max(10, (int)Math.Ceiling(tsz.Width + 4f)),
                    (int)Math.Round(rect.Height));
                TextRenderer.DrawText(
                    g, label, f, tr, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(
                    g, label, f, Rectangle.Round(rect), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    class MuseStepperBar : Control
    {
        string[] labels = new string[] { "Welcome", "Setup", "Install", "Connect", "Done" };
        int activeIndex = 0;

        public MuseStepperBar()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            Font = MuseFonts.Small;
            Height = 36;
        }

        public void SetSteps(string[] stepLabels, int currentStepIndex)
        {
            if (stepLabels != null && stepLabels.Length > 0)
                labels = stepLabels;
            activeIndex = Math.Max(0, Math.Min(labels.Length - 1, currentStepIndex));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpi = MusePalette.DpiScale(g);
            Color outer = MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush clear = new SolidBrush(outer))
                g.FillRectangle(clear, ClientRectangle);

            int n = labels.Length;
            if (n == 0) return;

            float pillH = Math.Min(Height - 2f, 28f * dpi);
            float pillY = (Height - pillH) / 2f;
            float circleD = 19f * dpi;
            float padLeft = 8f * dpi;
            float padGap = 7f * dpi;
            float padRight = 11f * dpi;
            float minGap = 16f * dpi;

            float[] widths = new float[n];
            float sumPillW = 0f;
            Font regularFont = MuseFonts.Small;
            Font activeFont = MuseFonts.SmallBold;

            for (int i = 0; i < n; i++)
            {
                Font f = (i == activeIndex) ? activeFont : regularFont;
                Size ts = TextRenderer.MeasureText(g, labels[i], f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                widths[i] = padLeft + circleD + padGap + ts.Width + padRight;
                sumPillW += widths[i];
            }

            float usableW = Math.Max(40f, Width - 4f);
            float lineGap;
            float scale = 1f;
            if (n > 1)
            {
                float rem = usableW - sumPillW;
                if (rem >= minGap * (n - 1))
                {
                    lineGap = rem / (n - 1);
                }
                else
                {
                    scale = usableW / (sumPillW + minGap * (n - 1));
                    lineGap = minGap * scale;
                }
            }
            else
            {
                lineGap = 0f;
            }

            float x = 2f;
            for (int i = 0; i < n; i++)
            {
                float pw = widths[i] * scale;
                bool done = i < activeIndex;
                bool active = i == activeIndex;
                RectangleF pillRect = new RectangleF(x, pillY, pw, pillH);

                if (active)
                {
                    using (GraphicsPath pp = MusePalette.CreateRoundedRect(pillRect, pillH / 2f))
                    {
                        using (SolidBrush pb = new SolidBrush(MusePalette.PrimaryLight))
                            g.FillPath(pb, pp);
                        using (Pen ppen = new Pen(Color.FromArgb(191, 219, 254), 1.0f))
                            g.DrawPath(ppen, pp);
                    }
                }

                float cx = x + padLeft * scale;
                float cy = pillY + (pillH - circleD) / 2f;
                RectangleF cRect = new RectangleF(cx, cy, circleD, circleD);
                if (done)
                {
                    MusePalette.DrawVectorIcon(g, MuseIconKind.CheckCircle, cRect, 0);
                }
                else if (active)
                {
                    // Soft luminous halo around active step dot
                    RectangleF haloRect = new RectangleF(cx - 2f * dpi, cy - 2f * dpi, circleD + 4f * dpi, circleD + 4f * dpi);
                    using (SolidBrush hb = new SolidBrush(Color.FromArgb(52, MusePalette.Primary)))
                        g.FillEllipse(hb, haloRect);
                    using (SolidBrush cb = new SolidBrush(MusePalette.Primary))
                        g.FillEllipse(cb, cRect);
                    Rectangle numRect = Rectangle.Round(cRect);
                    numRect.Offset(0, -1);
                    TextRenderer.DrawText(
                        g, (i + 1).ToString(), MuseFonts.Badge, numRect, Color.White,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
                else
                {
                    using (SolidBrush cb = new SolidBrush(Color.White))
                        g.FillEllipse(cb, cRect);
                    using (Pen cp = new Pen(Color.FromArgb(203, 213, 225), 1.2f))
                        g.DrawEllipse(cp, cRect);
                    Rectangle numRect = Rectangle.Round(cRect);
                    numRect.Offset(0, -1);
                    TextRenderer.DrawText(
                        g, (i + 1).ToString(), MuseFonts.Badge, numRect, MusePalette.InkMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }

                float textX = cx + circleD + padGap * scale;
                Rectangle labelRect = new Rectangle(
                    (int)Math.Round(textX),
                    (int)Math.Round(pillY),
                    Math.Max(10, (int)Math.Floor(x + pw - textX - 4f)),
                    (int)Math.Round(pillH));
                Color lc = active ? MusePalette.Primary : (done ? MusePalette.InkPrimary : MusePalette.InkMuted);
                TextRenderer.DrawText(
                    g, labels[i], active ? activeFont : regularFont, labelRect, lc,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

                x += pw;
                if (i < n - 1)
                {
                    float midY = pillY + pillH / 2f;
                    float segStart = x + 6f * dpi;
                    float segEnd = x + lineGap - 6f * dpi;
                    if (segEnd > segStart + 2f)
                    {
                        Color lineCol = done ? MusePalette.Success : Color.FromArgb(215, 228, 248);
                        using (Pen lp = new Pen(lineCol, done ? 2.0f : 1.5f))
                        {
                            lp.StartCap = LineCap.Round;
                            lp.EndCap = LineCap.Round;
                            g.DrawLine(lp, segStart, midY, segEnd, midY);
                        }
                    }
                    x += lineGap;
                }
            }
        }
    }

    // Lightweight flicker-free icon + wrapped text row (for Welcome highlights, readiness checks, Finish steps).
    class MuseIconRow : Control
    {
        MuseIconKind iconKind = MuseIconKind.CheckCircle;
        int stepNumber = 0;
        string titleText = "";
        string bodyText = "";
        Color titleColor = MusePalette.InkPrimary;
        Color bodyColor = MusePalette.InkSecondary;
        int iconSizeDip = 20;
        int verticalPadDip = 4;

        public MuseIconRow()
        {
            SetStyle(
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = MusePalette.Surface;
            TabStop = false;
        }

        public MuseIconKind IconKind { get { return iconKind; } set { iconKind = value; Invalidate(); } }
        public int StepNumber { get { return stepNumber; } set { stepNumber = value; Invalidate(); } }
        public string TitleText { get { return titleText; } set { titleText = value ?? ""; Invalidate(); } }
        public string BodyText { get { return bodyText; } set { bodyText = value ?? ""; Invalidate(); } }
        public Color TitleColor { get { return titleColor; } set { titleColor = value; Invalidate(); } }
        public Color BodyColor { get { return bodyColor; } set { bodyColor = value; Invalidate(); } }
        public int IconSizeDip { get { return iconSizeDip; } set { iconSizeDip = Math.Max(14, value); Invalidate(); } }
        public int VerticalPadDip { get { return verticalPadDip; } set { verticalPadDip = Math.Max(1, value); Invalidate(); } }

        public int MeasureHeightForWidth(int width)
        {
            float dpi = MusePalette.ControlDpiScale(this);
            int iconPx = (int)Math.Ceiling(iconSizeDip * dpi);
            int gapPx = (int)Math.Ceiling(11f * dpi);
            int padV = (int)Math.Ceiling(verticalPadDip * dpi);
            int textW = Math.Max(80, width - iconPx - gapPx - 8);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            int textH = 0;
            using (Graphics g = CreateGraphics())
            {
                if (!string.IsNullOrEmpty(titleText))
                {
                    Size ts = TextRenderer.MeasureText(g, titleText, MuseFonts.BodyMedium, new Size(textW, 2000), flags);
                    textH += ts.Height;
                }
                if (!string.IsNullOrEmpty(bodyText))
                {
                    if (textH > 0) textH += (int)Math.Ceiling(3f * dpi);
                    Size bs = TextRenderer.MeasureText(g, bodyText, MuseFonts.Body, new Size(textW, 2000), flags);
                    textH += bs.Height;
                }
            }
            return Math.Max(iconPx, textH) + padV * 2 + (int)Math.Ceiling(2f * dpi);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            int w = proposedSize.Width > 80 ? proposedSize.Width : (Width > 80 ? Width : 400);
            return new Size(w, MeasureHeightForWidth(w));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bg = BackColor.A == 255 ? BackColor : MusePalette.GetOpaqueParentColor(this);
            using (SolidBrush b = new SolidBrush(bg))
                g.FillRectangle(b, ClientRectangle);

            float dpi = MusePalette.DpiScale(g);
            float iconPx = iconSizeDip * dpi;
            float gapPx = 11f * dpi;
            float padV = verticalPadDip * dpi;

            bool singleLine = string.IsNullOrEmpty(titleText) || string.IsNullOrEmpty(bodyText);
            float iconY = singleLine
                ? Math.Max(padV, (Height - iconPx) / 2f)
                : padV + 1f * dpi;
            MusePalette.DrawVectorIcon(g, iconKind, new RectangleF(1f, iconY, iconPx, iconPx), stepNumber);

            int textX = (int)Math.Ceiling(1f + iconPx + gapPx);
            int textW = Math.Max(40, Width - textX - 4);
            TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

            if (!string.IsNullOrEmpty(titleText) && !string.IsNullOrEmpty(bodyText))
            {
                Size ts = TextRenderer.MeasureText(g, titleText, MuseFonts.BodyMedium, new Size(textW, 2000), flags);
                Rectangle tr = new Rectangle(textX, (int)Math.Round(padV), textW, ts.Height + 2);
                TextRenderer.DrawText(g, titleText, MuseFonts.BodyMedium, tr, titleColor, flags);

                int by = tr.Bottom + (int)Math.Ceiling(2f * dpi);
                Rectangle br = new Rectangle(textX, by, textW, Math.Max(18, Height - by));
                TextRenderer.DrawText(g, bodyText, MuseFonts.Body, br, bodyColor, flags);
            }
            else
            {
                string only = !string.IsNullOrEmpty(titleText) ? titleText : bodyText;
                Font f = !string.IsNullOrEmpty(titleText) ? MuseFonts.BodyMedium : MuseFonts.Body;
                Color c = !string.IsNullOrEmpty(titleText) ? titleColor : bodyColor;
                Size sz = TextRenderer.MeasureText(g, only, f, new Size(textW, 2000), flags);
                int ty = Math.Max((int)Math.Round(padV), (Height - sz.Height) / 2);
                Rectangle r = new Rectangle(textX, ty, textW, Math.Max(18, Height - ty));
                TextRenderer.DrawText(g, only, f, r, c, flags);
            }
        }
    }

    // Modern double-buffered owner-drawn ListView for install steps (crisp rounded status pills,
    // soft column headers, subtle row dividers, hover detail tooltips, zero horizontal scrollbar).
    class MuseStepsListView : ListView
    {
        readonly ImageList rowHeightSizer;
        readonly ToolTip rowTip;
        int lastHoveredIndex = -1;
        bool fittingColumns = false;

        public MuseStepsListView()
        {
            DoubleBuffered = true;
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            GridLines = false;
            BorderStyle = BorderStyle.None;
            BackColor = MusePalette.Surface;
            ForeColor = MusePalette.InkPrimary;
            HeaderStyle = ColumnHeaderStyle.Nonclickable;
            HideSelection = true;

            rowHeightSizer = new ImageList();
            rowHeightSizer.ImageSize = new Size(1, 34);
            rowHeightSizer.ColorDepth = ColorDepth.Depth32Bit;
            SmallImageList = rowHeightSizer;

            rowTip = new ToolTip();
            rowTip.AutoPopDelay = 12000;
            rowTip.InitialDelay = 350;
            rowTip.ReshowDelay = 150;

            DrawColumnHeader += OnDrawHeader;
            DrawItem += OnDrawItem;
            DrawSubItem += OnDrawSubItem;
            Resize += delegate { AutoFitColumns(); };
            ClientSizeChanged += delegate { AutoFitColumns(); };
            ColumnWidthChanging += delegate(object s, ColumnWidthChangingEventArgs ev)
            {
                if (!fittingColumns) { ev.Cancel = true; ev.NewWidth = Columns[ev.ColumnIndex].Width; }
            };
            MouseMove += OnHoverMouseMove;
            MouseLeave += delegate { lastHoveredIndex = -1; rowTip.SetToolTip(this, ""); };
        }

        void OnHoverMouseMove(object sender, MouseEventArgs e)
        {
            ListViewHitTestInfo hi = HitTest(e.Location);
            int idx = (hi != null && hi.Item != null) ? hi.Item.Index : -1;
            if (idx == lastHoveredIndex) return;
            lastHoveredIndex = idx;
            if (idx >= 0 && idx < Items.Count && Items[idx].SubItems.Count >= 3)
            {
                string stepTitle = Items[idx].SubItems[1].Text ?? "";
                string detail = Items[idx].SubItems[2].Text ?? "";
                rowTip.SetToolTip(this, string.IsNullOrEmpty(detail) ? stepTitle : (stepTitle + ": " + detail));
            }
            else
            {
                rowTip.SetToolTip(this, "");
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            float dpi = MusePalette.ControlDpiScale(this);
            int targetH = Math.Max(30, (int)Math.Round(34f * dpi));
            if (rowHeightSizer.ImageSize.Height != targetH)
            {
                rowHeightSizer.ImageSize = new Size(1, targetH);
            }
            AutoFitColumns();
        }

        public void AutoFitColumns()
        {
            if (fittingColumns || Columns.Count < 3 || ClientSize.Width <= 40) return;
            fittingColumns = true;
            try
            {
                float dpi = MusePalette.ControlDpiScale(this);
                int avail = Math.Max(120, ClientSize.Width - 2);
                int col0 = Math.Min((int)Math.Round(106f * dpi), Math.Max(74, avail / 4));
                int col1 = Math.Min((int)Math.Round(224f * dpi), Math.Max(110, (int)(avail * 0.34f)));
                int col2 = Math.Max(60, avail - col0 - col1);
                if (col0 + col1 + col2 > avail)
                    col2 = Math.Max(20, avail - col0 - col1);
                if (Columns[0].Width != col0) Columns[0].Width = col0;
                if (Columns[1].Width != col1) Columns[1].Width = col1;
                if (Columns[2].Width != col2) Columns[2].Width = col2;
            }
            finally
            {
                fittingColumns = false;
            }
        }

        void OnDrawHeader(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (SolidBrush bg = new SolidBrush(MusePalette.HeaderRowBg))
                g.FillRectangle(bg, e.Bounds);
            using (Pen sep = new Pen(MusePalette.Border, 1f))
                g.DrawLine(sep, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            Rectangle tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 14), e.Bounds.Height);
            TextRenderer.DrawText(
                g, e.Header.Text ?? "", MuseFonts.SmallBold, tr, MusePalette.InkSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void OnDrawItem(object sender, DrawListViewItemEventArgs e)
        {
            Color rowBg = (e.ItemIndex % 2 == 1) ? Color.FromArgb(250, 252, 255) : MusePalette.Surface;
            using (SolidBrush b = new SolidBrush(rowBg))
                e.Graphics.FillRectangle(b, e.Bounds);
            using (Pen div = new Pen(MusePalette.RowDivider, 1f))
                e.Graphics.DrawLine(div, e.Bounds.Left + 4, e.Bounds.Bottom - 1, e.Bounds.Right - 4, e.Bounds.Bottom - 1);
        }

        void OnDrawSubItem(object sender, DrawListViewSubItemEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpi = MusePalette.DpiScale(g);
            Color rowBg = (e.ItemIndex % 2 == 1) ? Color.FromArgb(250, 252, 255) : MusePalette.Surface;
            using (SolidBrush b = new SolidBrush(rowBg))
                g.FillRectangle(b, e.Bounds);
            using (Pen div = new Pen(MusePalette.RowDivider, 1f))
                g.DrawLine(div, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

            // Detect status kind from item's ForeColor tag conventions
            Color itemCol = e.Item.ForeColor;
            bool isPass = itemCol == MusePalette.SuccessHover;
            bool isFail = itemCol == MusePalette.DangerHover;
            bool isSkip = itemCol == MusePalette.InkMuted;

            if (e.ColumnIndex == 0)
            {
                Color pillBg;
                Color pillBorder;
                Color pillInk;
                MuseIconKind ik;
                if (isPass)
                {
                    pillBg = MusePalette.SuccessBg;
                    pillBorder = MusePalette.SuccessBorder;
                    pillInk = MusePalette.SuccessHover;
                    ik = MuseIconKind.CheckCircle;
                }
                else if (isFail)
                {
                    pillBg = MusePalette.DangerBg;
                    pillBorder = MusePalette.DangerBorder;
                    pillInk = MusePalette.DangerHover;
                    ik = MuseIconKind.ErrorCircle;
                }
                else if (isSkip)
                {
                    pillBg = Color.FromArgb(241, 245, 249);
                    pillBorder = Color.FromArgb(226, 232, 240);
                    pillInk = MusePalette.InkMuted;
                    ik = MuseIconKind.SkipCircle;
                }
                else
                {
                    pillBg = MusePalette.PrimaryLight;
                    pillBorder = MusePalette.SandboxCardBorder;
                    pillInk = MusePalette.Primary;
                    ik = MuseIconKind.RunningDot;
                }

                string stText = e.SubItem.Text ?? "";
                Font badgeFont = MuseFonts.Badge;
                float iconD = 12.5f * dpi;
                Size tsz = TextRenderer.MeasureText(g, stText, badgeFont, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                float ph = Math.Min(e.Bounds.Height - 6f, 23f * dpi);
                float desiredW = Math.Max(68f * dpi, iconD + tsz.Width + 22f * dpi);
                float pw = Math.Min(e.Bounds.Width - 10f, desiredW);
                float px = e.Bounds.X + 6f;
                float py = e.Bounds.Y + (e.Bounds.Height - ph) / 2f;
                RectangleF pr = new RectangleF(px, py, pw, ph);

                using (GraphicsPath pp = MusePalette.CreateRoundedRect(pr, ph / 2f))
                {
                    using (SolidBrush pb = new SolidBrush(pillBg)) g.FillPath(pb, pp);
                    using (Pen pen = new Pen(pillBorder, 0.9f)) g.DrawPath(pen, pp);
                }

                MusePalette.DrawVectorIcon(g, ik, new RectangleF(px + 6.5f * dpi, py + (ph - iconD) / 2f, iconD, iconD), 0);
                Rectangle tr = new Rectangle(
                    (int)Math.Round(px + 6.5f * dpi + iconD + 4.5f * dpi),
                    (int)Math.Round(py),
                    Math.Max(10, (int)Math.Floor(pw - 13f * dpi - iconD)),
                    (int)Math.Round(ph));
                TextRenderer.DrawText(
                    g, stText, badgeFont, tr, pillInk,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            else if (e.ColumnIndex == 1)
            {
                Color ink = isFail ? MusePalette.DangerHover : (isSkip ? MusePalette.InkMuted : (!isPass ? MusePalette.Primary : MusePalette.InkPrimary));
                Rectangle tr = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 12), e.Bounds.Height);
                TextRenderer.DrawText(
                    g, e.SubItem.Text ?? "", MuseFonts.BodyMedium, tr, ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            else
            {
                Color ink = isFail ? MusePalette.DangerHover : MusePalette.InkSecondary;
                Rectangle tr = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(10, e.Bounds.Width - 14), e.Bounds.Height);
                TextRenderer.DrawText(
                    g, e.SubItem.Text ?? "", MuseFonts.Small, tr, ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SmallImageList = null;
                rowHeightSizer.Dispose();
                rowTip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
