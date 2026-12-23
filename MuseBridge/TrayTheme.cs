// TrayTheme.cs - Blue-and-white rounded Muse-style GDI+ theme, controls, and app/tray icon
// rendering for the MuseUnleashed Tray Companion App (.NET Framework 4.x, C# 5.0, zero external deps).
// Keep all comments, identifiers, and text strictly English (bilingual copy lives only in TrayStrings.cs).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuseBridgeTray
{
    static class TrayFonts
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

        static Font CreateZhRegular(float size) { return CreateFont("Microsoft JhengHei UI", size, FontStyle.Regular, "Segoe UI"); }
        static Font CreateZhBold(float size) { return CreateFont("Microsoft JhengHei UI", size, FontStyle.Bold, "Segoe UI"); }

        static bool IsZh { get { return string.Equals(TrayStrings.CurrentLang, "zh-TW", StringComparison.OrdinalIgnoreCase); } }

        static readonly Font bodyEn = new Font("Segoe UI", 9.3f, FontStyle.Regular);
        static readonly Font bodyZh = CreateZhRegular(9.2f);
        static readonly Font bodyMedEn = CreateEnSemibold(9.3f);
        static readonly Font bodyMedZh = CreateZhBold(9.2f);
        static readonly Font cardTitleEn = CreateEnSemibold(10.0f);
        static readonly Font cardTitleZh = CreateZhBold(9.8f);
        static readonly Font pageTitleEn = CreateEnSemibold(13.0f);
        static readonly Font pageTitleZh = CreateZhBold(12.6f);
        static readonly Font smallEn = new Font("Segoe UI", 8.6f, FontStyle.Regular);
        static readonly Font smallZh = CreateZhRegular(8.6f);
        static readonly Font smallBoldEn = CreateEnSemibold(8.6f);
        static readonly Font smallBoldZh = CreateZhBold(8.6f);
        static readonly Font badgeEn = CreateEnSemibold(8.1f);
        static readonly Font badgeZh = CreateZhBold(8.2f);
        static readonly Font buttonEn = CreateEnSemibold(9.1f);
        static readonly Font buttonZh = CreateZhBold(9.0f);
        static readonly Font buttonPillEn = CreateEnSemibold(8.7f);
        static readonly Font buttonPillZh = CreateZhBold(8.7f);
        static readonly Font navTabEn = CreateEnSemibold(9.2f);
        static readonly Font navTabZh = CreateZhBold(9.1f);

        public static Font Body { get { return IsZh ? bodyZh : bodyEn; } }
        public static Font BodyMedium { get { return IsZh ? bodyMedZh : bodyMedEn; } }
        public static Font CardTitle { get { return IsZh ? cardTitleZh : cardTitleEn; } }
        public static Font PageTitle { get { return IsZh ? pageTitleZh : pageTitleEn; } }
        public static Font Small { get { return IsZh ? smallZh : smallEn; } }
        public static Font SmallBold { get { return IsZh ? smallBoldZh : smallBoldEn; } }
        public static Font Badge { get { return IsZh ? badgeZh : badgeEn; } }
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

        public static Font Button { get { return IsZh ? buttonZh : buttonEn; } }
        public static Font ButtonPill { get { return IsZh ? buttonPillZh : buttonPillEn; } }
        public static Font ButtonPillFor(string text) { return (IsZh || ContainsCjk(text)) ? buttonPillZh : buttonPillEn; }
        public static Font NavTab { get { return IsZh ? navTabZh : navTabEn; } }
        public static readonly Font Mono = new Font("Consolas", 9.1f, FontStyle.Regular);
        public static readonly Font MonoLog = new Font("Consolas", 8.6f, FontStyle.Regular);
        public static readonly Font PairCode = new Font("Consolas", 17.5f, FontStyle.Bold);
    }

    enum TrayIconKind
    {
        None,
        CheckCircle,
        InfoCircle,
        WarnCircle,
        ErrorCircle,
        RunningDot,
        SkipCircle,
        Globe,
        Copy,
        FolderOpen,
        Terminal,
        Refresh,
        Link,
        Shield,
        Home,
        Wrench,
        Book,
        Power,
        External
    }

    static class TrayPalette
    {
        public const string AppIconIcoResource = "MuseBridgeTray.app-icon.ico";
        public const string AppIconPngResource = "MuseBridgeTray.app-icon.png";

        public static readonly Color CanvasBg = Color.FromArgb(244, 248, 255);
        public static readonly Color Surface = Color.White;
        public static readonly Color SurfaceMuted = Color.FromArgb(248, 250, 254);
        public static readonly Color SurfaceHover = Color.FromArgb(242, 247, 255);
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
        public static readonly Color DangerBorder = Color.FromArgb(254, 202, 202);

        public static readonly Color Warn = Color.FromArgb(180, 83, 9);
        public static readonly Color WarnAccent = Color.FromArgb(217, 119, 6);
        public static readonly Color WarnBg = Color.FromArgb(255, 251, 235);
        public static readonly Color WarnBorder = Color.FromArgb(253, 230, 138);

        public static readonly Color DisabledBg = Color.FromArgb(230, 236, 245);
        public static readonly Color DisabledInk = Color.FromArgb(148, 163, 184);

        static readonly object logoLock = new object();
        static Bitmap cachedLogo;

        [DllImport("dwmapi.dll", PreserveSig = true)]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);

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

        public static void ApplyWindows11Chrome(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try { int roundPref = 2; DwmSetWindowAttribute(hwnd, 33, ref roundPref, sizeof(int)); } catch { }
            try { int borderColor = 0x00F8E7DC; DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(int)); } catch { }
            try { int captionColor = 0x00FFFFFF; DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int)); } catch { }
            try { int textColor = 0x002A170F; DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int)); } catch { }
        }

        public static GraphicsPath CreateRoundedRect(RectangleF rect, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (rect.Width <= 0f || rect.Height <= 0f) { path.AddRectangle(rect); return path; }
            float maxR = Math.Min(rect.Width, rect.Height) / 2f;
            float r = Math.Max(0f, Math.Min(radius, maxR));
            if (r < 0.5f) { path.AddRectangle(rect); return path; }
            float d = r * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180f, 90f);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270f, 90f);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0f, 90f);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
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

        static string FindAssetOnDisk(string fileName)
        {
            try
            {
                string[] roots = new string[] { Core.InstallRoot, Core.BaseDir, AppDomain.CurrentDomain.BaseDirectory };
                foreach (string r in roots)
                {
                    string dir = r;
                    for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(dir); depth++)
                    {
                        string cand = Path.Combine(dir, Path.Combine("assets", fileName));
                        if (File.Exists(cand)) return cand;
                        DirectoryInfo parent = Directory.GetParent(dir.TrimEnd('\\'));
                        dir = parent != null ? parent.FullName : null;
                    }
                }
            }
            catch { }
            return null;
        }

        static Bitmap LoadAppLogoBitmapDetached()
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
                string p = FindAssetOnDisk("muse-unleashed-icon.png");
                if (!string.IsNullOrEmpty(p))
                {
                    using (Image img = Image.FromFile(p))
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
            return RenderProceduralFallbackLogo(256);
        }

        static Bitmap RenderProceduralFallbackLogo(int size)
        {
            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.HighQuality;
                RectangleF rect = new RectangleF(size * 0.04f, size * 0.04f, size * 0.92f, size * 0.92f);
                using (GraphicsPath bg = CreateRoundedRect(rect, size * 0.24f))
                using (LinearGradientBrush grad = new LinearGradientBrush(rect, PrimaryGradientStart, PrimaryGradientEnd, 45f))
                    g.FillPath(grad, bg);
                using (Pen wp = new Pen(Color.White, size * 0.09f))
                {
                    wp.StartCap = LineCap.Round;
                    wp.EndCap = LineCap.Round;
                    wp.LineJoin = LineJoin.Round;
                    g.DrawLines(wp, new PointF[]
                    {
                        new PointF(size * 0.22f, size * 0.70f),
                        new PointF(size * 0.36f, size * 0.34f),
                        new PointF(size * 0.50f, size * 0.58f),
                        new PointF(size * 0.64f, size * 0.34f),
                        new PointF(size * 0.78f, size * 0.70f)
                    });
                }
            }
            return bmp;
        }

        public static Bitmap GetAppLogoBitmap()
        {
            lock (logoLock)
            {
                if (cachedLogo == null)
                    cachedLogo = LoadAppLogoBitmapDetached();
                return cachedLogo;
            }
        }

        public static void DrawAppLogo(Graphics g, Rectangle bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            Bitmap bmp = GetAppLogoBitmap();
            GraphicsState gs = g.Save();
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.DrawImage(bmp, bounds);
            g.Restore(gs);
        }

        public static Icon CreateAppIcon()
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
                string diskIco = FindAssetOnDisk("muse-unleashed-icon.ico");
                if (!string.IsNullOrEmpty(diskIco))
                {
                    using (Icon ico = new Icon(diskIco))
                        return (Icon)ico.Clone();
                }
            }
            catch { }
            return CreateStatusTrayIcon("none");
        }

        // Creates a 32x32 taskbar tray icon from the MuseUnleashed app icon with a high-contrast status dot overlay.
        public static Icon CreateStatusTrayIcon(string statusKind)
        {
            Bitmap logo = GetAppLogoBitmap();
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;

                    Rectangle dest = (statusKind == "none") ? new Rectangle(0, 0, 32, 32) : new Rectangle(0, 0, 29, 29);
                    if (statusKind == "stopped")
                    {
                        ColorMatrix cm = new ColorMatrix(new float[][]
                        {
                            new float[] { 0.35f, 0.35f, 0.35f, 0f, 0f },
                            new float[] { 0.45f, 0.45f, 0.45f, 0f, 0f },
                            new float[] { 0.15f, 0.15f, 0.15f, 0f, 0f },
                            new float[] { 0f,    0f,    0f,    0.85f, 0f },
                            new float[] { 0.05f, 0.05f, 0.05f, 0f, 1f }
                        });
                        using (ImageAttributes ia = new ImageAttributes())
                        {
                            ia.SetColorMatrix(cm);
                            g.DrawImage(logo, dest, 0, 0, logo.Width, logo.Height, GraphicsUnit.Pixel, ia);
                        }
                    }
                    else
                    {
                        g.DrawImage(logo, dest);
                    }

                    if (statusKind != "none")
                    {
                        Color dotColor;
                        if (statusKind == "running") dotColor = Color.FromArgb(34, 197, 94);
                        else if (statusKind == "error") dotColor = Color.FromArgb(220, 38, 38);
                        else if (statusKind == "stopped") dotColor = Color.FromArgb(100, 116, 139);
                        else dotColor = Color.FromArgb(245, 158, 11);

                        RectangleF outerRing = new RectangleF(16.5f, 16.5f, 14.5f, 14.5f);
                        RectangleF innerDot = new RectangleF(19.0f, 19.0f, 9.5f, 9.5f);
                        using (SolidBrush whiteBg = new SolidBrush(Color.White))
                            g.FillEllipse(whiteBg, outerRing);
                        using (Pen edgePen = new Pen(Color.FromArgb(130, 15, 23, 42), 1.0f))
                            g.DrawEllipse(edgePen, outerRing);
                        using (SolidBrush dotBrush = new SolidBrush(dotColor))
                            g.FillEllipse(dotBrush, innerDot);
                    }
                }
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                        return (Icon)tmp.Clone();
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static void DrawVectorIcon(Graphics g, TrayIconKind kind, RectangleF bounds, Color tint)
        {
            if (kind == TrayIconKind.None || bounds.Width <= 1f || bounds.Height <= 1f) return;
            GraphicsState gs = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float x = bounds.X, y = bounds.Y, w = bounds.Width, h = bounds.Height;
            float cx = x + w / 2f, cy = y + h / 2f;
            float sw = Math.Max(1.3f, w * 0.11f);

            if (kind == TrayIconKind.CheckCircle)
            {
                using (SolidBrush b = new SolidBrush(Success)) g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.12f)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.27f, y + h * 0.52f),
                        new PointF(x + w * 0.44f, y + h * 0.69f),
                        new PointF(x + w * 0.74f, y + h * 0.34f)
                    });
                }
            }
            else if (kind == TrayIconKind.InfoCircle)
            {
                using (SolidBrush b = new SolidBrush(PrimaryLight)) g.FillEllipse(b, bounds);
                using (Pen rp = new Pen(BorderStrong, Math.Max(1f, w * 0.06f))) g.DrawEllipse(rp, bounds);
                float dr = Math.Max(1.1f, w * 0.075f);
                using (SolidBrush db = new SolidBrush(Primary)) g.FillEllipse(db, cx - dr, y + h * 0.25f - dr, dr * 2f, dr * 2f);
                using (Pen lp = new Pen(Primary, Math.Max(1.5f, w * 0.11f)))
                {
                    lp.StartCap = LineCap.Round; lp.EndCap = LineCap.Round;
                    g.DrawLine(lp, cx, y + h * 0.45f, cx, y + h * 0.74f);
                }
            }
            else if (kind == TrayIconKind.WarnCircle)
            {
                using (SolidBrush b = new SolidBrush(WarnBg)) g.FillEllipse(b, bounds);
                using (Pen rp = new Pen(WarnBorder, Math.Max(1f, w * 0.065f))) g.DrawEllipse(rp, bounds);
                using (Pen lp = new Pen(WarnAccent, Math.Max(1.6f, w * 0.115f)))
                {
                    lp.StartCap = LineCap.Round; lp.EndCap = LineCap.Round;
                    g.DrawLine(lp, cx, y + h * 0.26f, cx, y + h * 0.56f);
                }
                float dr = Math.Max(1.1f, w * 0.075f);
                using (SolidBrush db = new SolidBrush(WarnAccent)) g.FillEllipse(db, cx - dr, y + h * 0.73f - dr, dr * 2f, dr * 2f);
            }
            else if (kind == TrayIconKind.ErrorCircle)
            {
                using (SolidBrush b = new SolidBrush(Danger)) g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.115f)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, x + w * 0.32f, y + h * 0.32f, x + w * 0.68f, y + h * 0.68f);
                    g.DrawLine(p, x + w * 0.68f, y + h * 0.32f, x + w * 0.32f, y + h * 0.68f);
                }
            }
            else if (kind == TrayIconKind.RunningDot)
            {
                using (SolidBrush outer = new SolidBrush(Color.FromArgb(65, tint))) g.FillEllipse(outer, bounds);
                float ir = w * 0.27f;
                using (SolidBrush inner = new SolidBrush(tint)) g.FillEllipse(inner, cx - ir, cy - ir, ir * 2f, ir * 2f);
            }
            else if (kind == TrayIconKind.SkipCircle)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(203, 213, 225))) g.FillEllipse(b, bounds);
                using (Pen p = new Pen(Color.White, Math.Max(1.5f, w * 0.12f)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawLine(p, x + w * 0.30f, cy, x + w * 0.70f, cy);
                }
            }
            else if (kind == TrayIconKind.Globe)
            {
                float r = Math.Min(w, h) * 0.42f;
                using (Pen p = new Pen(tint, Math.Max(1.15f, w * 0.095f)))
                {
                    g.DrawEllipse(p, cx - r, cy - r, r * 2f, r * 2f);
                    g.DrawEllipse(p, cx - r * 0.46f, cy - r, r * 0.92f, r * 2f);
                    g.DrawLine(p, cx - r * 0.94f, cy, cx + r * 0.94f, cy);
                }
            }
            else if (kind == TrayIconKind.Copy)
            {
                using (Pen p = new Pen(tint, Math.Max(1.25f, w * 0.10f)))
                {
                    p.LineJoin = LineJoin.Round;
                    RectangleF front = new RectangleF(x + w * 0.34f, y + h * 0.34f, w * 0.50f, h * 0.52f);
                    using (GraphicsPath fp = CreateRoundedRect(front, Math.Max(1.5f, w * 0.10f))) g.DrawPath(p, fp);
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.28f, y + h * 0.66f),
                        new PointF(x + w * 0.18f, y + h * 0.66f),
                        new PointF(x + w * 0.18f, y + h * 0.16f),
                        new PointF(x + w * 0.66f, y + h * 0.16f),
                        new PointF(x + w * 0.66f, y + h * 0.28f)
                    });
                }
            }
            else if (kind == TrayIconKind.FolderOpen)
            {
                using (GraphicsPath fp = new GraphicsPath())
                {
                    float fx = x + w * 0.12f, fy = y + h * 0.22f, fw = w * 0.76f, fh = h * 0.56f;
                    fp.AddLine(fx, fy + fh * 0.22f, fx, fy + fh);
                    fp.AddLine(fx, fy + fh, fx + fw, fy + fh);
                    fp.AddLine(fx + fw, fy + fh, fx + fw, fy + fh * 0.24f);
                    fp.AddLine(fx + fw, fy + fh * 0.24f, fx + fw * 0.50f, fy + fh * 0.24f);
                    fp.AddLine(fx + fw * 0.50f, fy + fh * 0.24f, fx + fw * 0.38f, fy);
                    fp.AddLine(fx + fw * 0.38f, fy, fx, fy);
                    fp.CloseFigure();
                    using (Pen p = new Pen(tint, Math.Max(1.25f, w * 0.10f))) { p.LineJoin = LineJoin.Round; g.DrawPath(p, fp); }
                }
            }
            else if (kind == TrayIconKind.Terminal)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    using (GraphicsPath rp = CreateRoundedRect(new RectangleF(x + w * 0.12f, y + h * 0.18f, w * 0.76f, h * 0.64f), Math.Max(1.8f, w * 0.12f)))
                        g.DrawPath(p, rp);
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.28f, y + h * 0.38f),
                        new PointF(x + w * 0.44f, cy),
                        new PointF(x + w * 0.28f, y + h * 0.62f)
                    });
                    g.DrawLine(p, x + w * 0.52f, y + h * 0.62f, x + w * 0.70f, y + h * 0.62f);
                }
            }
            else if (kind == TrayIconKind.Refresh)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    RectangleF ar = new RectangleF(x + w * 0.18f, y + h * 0.18f, w * 0.64f, h * 0.64f);
                    g.DrawArc(p, ar, -40f, 295f);
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.66f, y + h * 0.16f),
                        new PointF(x + w * 0.80f, y + h * 0.30f),
                        new PointF(x + w * 0.63f, y + h * 0.36f)
                    });
                }
            }
            else if (kind == TrayIconKind.Link)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    GraphicsState lgs = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(-45f);
                    float rw = w * 0.34f, rh = h * 0.24f;
                    using (GraphicsPath p1 = CreateRoundedRect(new RectangleF(-rw * 1.15f, -rh / 2f, rw, rh), rh / 2f)) g.DrawPath(p, p1);
                    using (GraphicsPath p2 = CreateRoundedRect(new RectangleF(rw * 0.15f, -rh / 2f, rw, rh), rh / 2f)) g.DrawPath(p, p2);
                    g.DrawLine(p, -rw * 0.35f, 0f, rw * 0.35f, 0f);
                    g.Restore(lgs);
                }
            }
            else if (kind == TrayIconKind.Shield)
            {
                using (GraphicsPath sp = new GraphicsPath())
                {
                    sp.AddLines(new PointF[] {
                        new PointF(cx, y + h * 0.14f),
                        new PointF(x + w * 0.82f, y + h * 0.27f),
                        new PointF(x + w * 0.78f, y + h * 0.62f),
                        new PointF(cx, y + h * 0.86f),
                        new PointF(x + w * 0.22f, y + h * 0.62f),
                        new PointF(x + w * 0.18f, y + h * 0.27f)
                    });
                    sp.CloseFigure();
                    using (Pen p = new Pen(tint, sw)) { p.LineJoin = LineJoin.Round; g.DrawPath(p, sp); }
                }
            }
            else if (kind == TrayIconKind.Home)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.16f, y + h * 0.48f),
                        new PointF(cx, y + h * 0.16f),
                        new PointF(x + w * 0.84f, y + h * 0.48f)
                    });
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.26f, y + h * 0.45f),
                        new PointF(x + w * 0.26f, y + h * 0.82f),
                        new PointF(x + w * 0.74f, y + h * 0.82f),
                        new PointF(x + w * 0.74f, y + h * 0.45f)
                    });
                }
            }
            else if (kind == TrayIconKind.Wrench)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawArc(p, x + w * 0.48f, y + h * 0.14f, w * 0.36f, h * 0.36f, 20f, 265f);
                    g.DrawLine(p, x + w * 0.54f, y + h * 0.46f, x + w * 0.22f, y + h * 0.78f);
                }
            }
            else if (kind == TrayIconKind.Book)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawRectangle(p, x + w * 0.20f, y + h * 0.16f, w * 0.60f, h * 0.68f);
                    g.DrawLine(p, x + w * 0.34f, y + h * 0.16f, x + w * 0.34f, y + h * 0.84f);
                    g.DrawLine(p, x + w * 0.46f, y + h * 0.38f, x + w * 0.68f, y + h * 0.38f);
                    g.DrawLine(p, x + w * 0.46f, y + h * 0.54f, x + w * 0.64f, y + h * 0.54f);
                }
            }
            else if (kind == TrayIconKind.Power)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                    g.DrawArc(p, x + w * 0.20f, y + h * 0.22f, w * 0.60f, h * 0.60f, -55f, 290f);
                    g.DrawLine(p, cx, y + h * 0.14f, cx, y + h * 0.48f);
                }
            }
            else if (kind == TrayIconKind.External)
            {
                using (Pen p = new Pen(tint, sw))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.52f, y + h * 0.24f),
                        new PointF(x + w * 0.20f, y + h * 0.24f),
                        new PointF(x + w * 0.20f, y + h * 0.80f),
                        new PointF(x + w * 0.76f, y + h * 0.80f),
                        new PointF(x + w * 0.76f, y + h * 0.48f)
                    });
                    g.DrawLine(p, x + w * 0.48f, y + h * 0.52f, x + w * 0.82f, y + h * 0.18f);
                    g.DrawLines(p, new PointF[] {
                        new PointF(x + w * 0.60f, y + h * 0.18f),
                        new PointF(x + w * 0.82f, y + h * 0.18f),
                        new PointF(x + w * 0.82f, y + h * 0.40f)
                    });
                }
            }
            g.Restore(gs);
        }
    }

    class TrayRoundedCard : Panel
    {
        float cornerRadius = 13f;
        Color fillColor = TrayPalette.Surface;
        Color borderColor = TrayPalette.Border;
        float borderThickness = 1f;
        bool drawSoftShadow = true;
        Color accentBarColor = Color.Transparent;
        float accentBarWidth = 4f;

        public TrayRoundedCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = TrayPalette.Surface;
            Padding = new Padding(14);
        }

        public float CornerRadius { get { return cornerRadius; } set { cornerRadius = Math.Max(0f, value); Invalidate(); } }
        public Color FillColor { get { return fillColor; } set { fillColor = value; BackColor = value; Invalidate(); } }
        public Color BorderColor { get { return borderColor; } set { borderColor = value; Invalidate(); } }
        public float BorderThickness { get { return borderThickness; } set { borderThickness = Math.Max(0f, value); Invalidate(); } }
        public bool DrawSoftShadow { get { return drawSoftShadow; } set { drawSoftShadow = value; Invalidate(); } }
        public Color AccentBarColor { get { return accentBarColor; } set { accentBarColor = value; Invalidate(); } }
        public float AccentBarWidth { get { return accentBarWidth; } set { accentBarWidth = Math.Max(0f, value); Invalidate(); } }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(TrayPalette.GetOpaqueParentColor(this)))
                e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;

            float dpi = TrayPalette.DpiScale(g);
            float scaledR = cornerRadius * dpi;
            float shPadY = drawSoftShadow ? (2.5f * dpi) : 0f;
            float shPadX = drawSoftShadow ? (1f * dpi) : 0f;
            float inset = Math.Max(0.6f, (borderThickness * dpi) / 2f);
            RectangleF rect = new RectangleF(inset + shPadX, inset, Width - (inset + shPadX) * 2f - 0.5f, Height - inset * 2f - shPadY - 0.5f);
            if (rect.Width <= 2f || rect.Height <= 2f) return;

            if (drawSoftShadow)
            {
                RectangleF sh = new RectangleF(rect.X, rect.Y + 1.5f * dpi, rect.Width, rect.Height);
                using (GraphicsPath sp = TrayPalette.CreateRoundedRect(sh, scaledR))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(18, 15, 45, 110)))
                    g.FillPath(sb, sp);
            }

            using (GraphicsPath path = TrayPalette.CreateRoundedRect(rect, scaledR))
            {
                using (SolidBrush fill = new SolidBrush(fillColor)) g.FillPath(fill, path);
                if (accentBarColor != Color.Transparent && accentBarWidth > 0f)
                {
                    float barW = Math.Max(2.5f, accentBarWidth * dpi);
                    float padV = Math.Min(rect.Height * 0.22f, 10f * dpi);
                    float barH = Math.Max(barW, rect.Height - padV * 2f);
                    RectangleF barRect = new RectangleF(rect.X + 4.5f * dpi, rect.Y + (rect.Height - barH) / 2f, barW, barH);
                    using (GraphicsPath bp = TrayPalette.CreateRoundedRect(barRect, barW / 2f))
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

    enum TrayButtonVariant
    {
        Primary,
        Secondary,
        Success,
        Danger,
        GhostPill,
        NavTab
    }

    class TrayButton : Button
    {
        TrayButtonVariant variant = TrayButtonVariant.Secondary;
        TrayIconKind iconKind = TrayIconKind.None;
        float cornerRadius = 9f;
        bool isHovered = false;
        bool isPressed = false;
        bool isSelected = false;

        public TrayButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            Font = TrayFonts.Button;
            UseVisualStyleBackColor = false;
        }

        public TrayButtonVariant Variant
        {
            get { return variant; }
            set
            {
                variant = value;
                if (variant == TrayButtonVariant.GhostPill) { cornerRadius = 15f; Font = TrayFonts.ButtonPill; }
                else if (variant == TrayButtonVariant.NavTab) { cornerRadius = 10f; Font = TrayFonts.NavTab; }
                else { cornerRadius = 9f; Font = TrayFonts.Button; }
                Invalidate();
            }
        }

        public TrayIconKind IconKind { get { return iconKind; } set { iconKind = value; if (AutoSize) Size = GetPreferredSize(Size.Empty); Invalidate(); } }
        public bool Selected { get { return isSelected; } set { isSelected = value; Invalidate(); } }

        public void RefreshThemeFont()
        {
            if (variant == TrayButtonVariant.GhostPill) Font = TrayFonts.ButtonPillFor(Text);
            else if (variant == TrayButtonVariant.NavTab) Font = TrayFonts.NavTab;
            else Font = TrayFonts.Button;
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            if (variant == TrayButtonVariant.GhostPill)
            {
                Font desired = TrayFonts.ButtonPillFor(Text);
                if (Font != desired) Font = desired;
            }
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
            base.OnTextChanged(e);
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            float dpi = TrayPalette.ControlDpiScale(this);
            Size textSz = TextRenderer.MeasureText(Text ?? "", Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int iconW = iconKind != TrayIconKind.None ? (int)Math.Ceiling(18f * dpi) : 0;
            int padW = (int)Math.Ceiling((variant == TrayButtonVariant.GhostPill ? 20f : (variant == TrayButtonVariant.NavTab ? 22f : 22f)) * dpi);
            int minH = (int)Math.Ceiling((variant == TrayButtonVariant.GhostPill ? 29f : 34f) * dpi);
            return new Size(Math.Max(MinimumSize.Width, textSz.Width + iconW + padW), Math.Max(MinimumSize.Height, Math.Max(minH, textSz.Height + (int)Math.Ceiling(12f * dpi))));
        }

        protected override void OnMouseEnter(EventArgs e) { isHovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { isHovered = false; isPressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { if (mevent.Button == MouseButtons.Left) { isPressed = true; Invalidate(); } base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { isPressed = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; if (!Enabled) { isHovered = false; isPressed = false; } Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            float dpi = TrayPalette.DpiScale(g);
            using (SolidBrush clear = new SolidBrush(TrayPalette.GetOpaqueParentColor(this)))
                g.FillRectangle(clear, ClientRectangle);

            float r = cornerRadius * dpi;
            RectangleF rect = new RectangleF(1f, 1f + (isPressed ? 0.5f * dpi : 0f), Width - 2.5f, Height - 2.5f);
            if (rect.Width <= 2f || rect.Height <= 2f) return;

            Color textColor = Color.White;
            Color borderColor = Color.Transparent;
            float borderWidth = 0f;

            using (GraphicsPath path = TrayPalette.CreateRoundedRect(rect, r))
            {
                if (!Enabled)
                {
                    using (SolidBrush b = new SolidBrush(TrayPalette.DisabledBg)) g.FillPath(b, path);
                    textColor = TrayPalette.DisabledInk;
                }
                else if (variant == TrayButtonVariant.NavTab)
                {
                    Color fill = isSelected ? TrayPalette.PrimaryLight : (isHovered ? TrayPalette.SurfaceHover : Color.Transparent);
                    if (fill != Color.Transparent)
                        using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, path);
                    borderColor = isSelected ? TrayPalette.BorderStrong : Color.Transparent;
                    borderWidth = isSelected ? 1.1f : 0f;
                    textColor = isSelected ? TrayPalette.Primary : (isHovered ? TrayPalette.InkPrimary : TrayPalette.InkSecondary);
                }
                else if (variant == TrayButtonVariant.Primary)
                {
                    if (isPressed) { using (SolidBrush b = new SolidBrush(TrayPalette.PrimaryPressed)) g.FillPath(b, path); }
                    else
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(rect,
                            isHovered ? TrayPalette.PrimaryHoverStart : TrayPalette.PrimaryGradientStart,
                            isHovered ? TrayPalette.PrimaryHoverEnd : TrayPalette.PrimaryGradientEnd, 90f))
                            g.FillPath(b, path);
                    }
                    textColor = Color.White;
                }
                else if (variant == TrayButtonVariant.Success)
                {
                    if (isPressed) { using (SolidBrush b = new SolidBrush(TrayPalette.SuccessPressed)) g.FillPath(b, path); }
                    else
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(rect,
                            isHovered ? TrayPalette.Success : TrayPalette.SuccessGradientStart,
                            isHovered ? TrayPalette.SuccessHover : TrayPalette.Success, 90f))
                            g.FillPath(b, path);
                    }
                    textColor = Color.White;
                }
                else if (variant == TrayButtonVariant.Danger)
                {
                    if (isPressed) { using (SolidBrush b = new SolidBrush(TrayPalette.DangerPressed)) g.FillPath(b, path); }
                    else
                    {
                        using (LinearGradientBrush b = new LinearGradientBrush(rect,
                            isHovered ? TrayPalette.Danger : TrayPalette.DangerGradientStart,
                            isHovered ? TrayPalette.DangerHover : TrayPalette.Danger, 90f))
                            g.FillPath(b, path);
                    }
                    textColor = Color.White;
                }
                else if (variant == TrayButtonVariant.GhostPill)
                {
                    Color c = isPressed ? Color.FromArgb(204, 226, 254) : (isHovered ? TrayPalette.PrimaryLightHover : TrayPalette.PrimaryLight);
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, path);
                    borderColor = isHovered ? TrayPalette.BorderStrong : Color.FromArgb(196, 220, 253);
                    borderWidth = 1.0f;
                    textColor = TrayPalette.Primary;
                }
                else
                {
                    Color c = isPressed ? TrayPalette.PrimaryLight : (isHovered ? TrayPalette.SurfaceHover : Color.White);
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, path);
                    borderColor = isHovered ? TrayPalette.Primary : TrayPalette.Border;
                    borderWidth = 1.1f;
                    textColor = isHovered ? TrayPalette.Primary : TrayPalette.InkPrimary;
                }

                if (borderWidth > 0f && borderColor != Color.Transparent)
                    using (Pen pen = new Pen(borderColor, borderWidth)) g.DrawPath(pen, path);
            }

            string label = Text ?? "";
            if (iconKind != TrayIconKind.None)
            {
                float iconSize = 13.5f * dpi;
                float gap = 5.5f * dpi;
                Size textSz = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                float totalW = iconSize + gap + textSz.Width;
                float startX = rect.X + Math.Max(4f, (rect.Width - totalW) / 2f);
                float iconY = rect.Y + (rect.Height - iconSize) / 2f;
                TrayPalette.DrawVectorIcon(g, iconKind, new RectangleF(startX, iconY, iconSize, iconSize), textColor);
                Rectangle textRect = new Rectangle((int)Math.Round(startX + iconSize + gap), (int)Math.Round(rect.Y),
                    Math.Max(10, (int)Math.Floor(rect.Right - (startX + iconSize + gap) - 3f)), (int)Math.Round(rect.Height));
                TextRenderer.DrawText(g, label, Font, textRect, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, label, Font, Rectangle.Round(rect), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    class TrayPillBadge : Control
    {
        Color fillColor = TrayPalette.PrimaryLight;
        Color borderColor = TrayPalette.BorderStrong;
        Color textColor = TrayPalette.Primary;
        TrayIconKind iconKind = TrayIconKind.None;

        public TrayPillBadge()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = TrayFonts.Badge;
            Height = 24;
            AutoSize = true;
        }

        public Color FillColor { get { return fillColor; } set { fillColor = value; Invalidate(); } }
        public Color BorderColor { get { return borderColor; } set { borderColor = value; Invalidate(); } }
        public Color TextColor { get { return textColor; } set { textColor = value; Invalidate(); } }
        public TrayIconKind IconKind { get { return iconKind; } set { iconKind = value; if (AutoSize) Size = GetPreferredSize(Size.Empty); Invalidate(); } }

        public void SetStyle(Color fill, Color border, Color ink, TrayIconKind icon, string text)
        {
            fillColor = fill;
            borderColor = border;
            textColor = ink;
            iconKind = icon;
            Text = text ?? "";
            if (AutoSize) Size = GetPreferredSize(Size.Empty);
            Invalidate();
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            float dpi = TrayPalette.ControlDpiScale(this);
            Font f = TrayFonts.Badge;
            if (Font != f) Font = f;
            Size sz = TextRenderer.MeasureText(Text ?? "", f, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int iconW = iconKind != TrayIconKind.None ? (int)Math.Ceiling(16f * dpi) : 0;
            return new Size(sz.Width + iconW + (int)Math.Ceiling(20f * dpi), Math.Max((int)Math.Ceiling(24f * dpi), sz.Height + (int)Math.Ceiling(8f * dpi)));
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

            float dpi = TrayPalette.DpiScale(g);
            Font f = TrayFonts.Badge;
            using (SolidBrush clear = new SolidBrush(TrayPalette.GetOpaqueParentColor(this)))
                g.FillRectangle(clear, ClientRectangle);

            RectangleF rect = new RectangleF(0.7f, 0.7f, Width - 1.6f, Height - 1.6f);
            if (rect.Width <= 2f || rect.Height <= 2f) return;

            using (GraphicsPath path = TrayPalette.CreateRoundedRect(rect, rect.Height / 2f))
            {
                using (SolidBrush b = new SolidBrush(fillColor)) g.FillPath(b, path);
                if (borderColor != Color.Transparent)
                    using (Pen pen = new Pen(borderColor, 1.0f)) g.DrawPath(pen, path);
            }

            string label = Text ?? "";
            if (iconKind != TrayIconKind.None)
            {
                float iconSize = 12.5f * dpi;
                float gap = 5f * dpi;
                Size tsz = TextRenderer.MeasureText(g, label, f, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                float totalW = iconSize + gap + tsz.Width;
                float sx = rect.X + Math.Max(4f, (rect.Width - totalW) / 2f);
                float iy = rect.Y + (rect.Height - iconSize) / 2f;
                TrayPalette.DrawVectorIcon(g, iconKind, new RectangleF(sx, iy, iconSize, iconSize), textColor);
                Rectangle tr = new Rectangle((int)Math.Round(sx + iconSize + gap), (int)Math.Round(rect.Y),
                    Math.Max(10, (int)Math.Ceiling(tsz.Width + 4f)), (int)Math.Round(rect.Height));
                TextRenderer.DrawText(g, label, f, tr, textColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            else
            {
                TextRenderer.DrawText(g, label, f, Rectangle.Round(rect), textColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    class TrayInputBox : TrayRoundedCard
    {
        readonly TextBox inner;
        Color readOnlyFillColor = Color.FromArgb(245, 248, 253);

        public TrayInputBox()
        {
            CornerRadius = 9f;
            DrawSoftShadow = false;
            BorderColor = TrayPalette.Border;
            BorderThickness = 1.1f;
            FillColor = Color.White;
            Padding = new Padding(10, 4, 10, 4);
            Height = 34;

            inner = new TextBox();
            inner.BorderStyle = BorderStyle.None;
            inner.BackColor = Color.White;
            inner.ForeColor = TrayPalette.InkPrimary;
            inner.Font = TrayFonts.Body;
            inner.Enter += delegate { RefreshBorder(); };
            inner.Leave += delegate { RefreshBorder(); };
            inner.ReadOnlyChanged += delegate { SyncSurface(); };
            inner.FontChanged += delegate { LayoutInner(); };
            Controls.Add(inner);
            Click += delegate { if (inner.Enabled) inner.Focus(); };
        }

        public TextBox InnerTextBox { get { return inner; } }
        public Color ReadOnlyFillColor { get { return readOnlyFillColor; } set { readOnlyFillColor = value; SyncSurface(); } }

        protected override void OnLayout(LayoutEventArgs levent) { base.OnLayout(levent); LayoutInner(); }
        protected override void OnResize(EventArgs eventargs) { base.OnResize(eventargs); LayoutInner(); }

        void LayoutInner()
        {
            if (inner == null || inner.IsDisposed) return;
            int padL = Math.Max(8, Padding.Left);
            int padR = Math.Max(8, Padding.Right);
            int availW = Math.Max(16, Width - padL - padR);
            if (inner.Multiline)
            {
                int padT = Math.Max(6, Padding.Top);
                int padB = Math.Max(6, Padding.Bottom);
                inner.Bounds = new Rectangle(padL, padT, availW, Math.Max(18, Height - padT - padB));
            }
            else
            {
                int tbH = inner.PreferredHeight;
                inner.Bounds = new Rectangle(padL, Math.Max(2, (Height - tbH) / 2), availW, tbH);
            }
        }

        void RefreshBorder()
        {
            if (inner.Focused && !inner.ReadOnly) { BorderColor = TrayPalette.Primary; BorderThickness = 1.6f; }
            else { BorderColor = TrayPalette.Border; BorderThickness = 1.1f; }
        }

        void SyncSurface()
        {
            Color bg = (!Enabled || inner.ReadOnly) ? readOnlyFillColor : Color.White;
            FillColor = bg;
            inner.BackColor = bg;
            inner.ForeColor = Enabled ? TrayPalette.InkPrimary : TrayPalette.InkMuted;
            RefreshBorder();
        }
    }
}
