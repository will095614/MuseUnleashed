// UiControls.cs - Controls shared by MuseUnleashed-Setup.exe and MuseBridgeTray.exe.
// Buttons, choices, and check boxes derive from the standard Windows Forms classes, so keyboard use
// and screen readers keep working; only the drawing is ours. Pure .NET Framework 4.x (C# 5.0).
// Keep all comments and identifiers in English.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MuseUi
{
    static class UiNative
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, string lParam);
        [DllImport("user32.dll")]
        public static extern short GetKeyState(int key);

        public const int WM_NCHITTEST = 0x0084;
        public const int HTTRANSPARENT = -1;
        public const int EM_SETCUEBANNER = 0x1501;

        public static bool KeyDown(Keys key) { return GetKeyState((int)key) < 0; }
    }

    // Text that wraps, keeps even line spacing, and reports its own height.
    class UiLabel : Control, IUiMeasure, IUiNatural
    {
        UiFont role;
        Color ink;
        HorizontalAlignment align = HorizontalAlignment.Left;
        int maxLines;
        int fixedWidth;
        bool interactive;
        List<string> lines;
        int linesWidth = -1;
        Font linesFont;

        public UiLabel(string text, UiFont role, Color ink)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            this.role = role;
            this.ink = ink;
            Text = text ?? "";
        }

        public UiLabel(string text, UiFont role) : this(text, role, UiColors.Ink) { }

        public Color Ink { get { return ink; } set { if (ink != value) { ink = value; Invalidate(); } } }
        public HorizontalAlignment Align { get { return align; } set { align = value; Invalidate(); } }
        public int MaxLines { get { return maxLines; } set { maxLines = value; Changed(); } }
        public float FixedWidthDip { set { fixedWidth = UiScale.Px(value); Changed(); } }

        // Labels normally let clicks through to the card behind them. Turn this on to show a tooltip.
        public bool Interactive { get { return interactive; } set { interactive = value; } }

        Font TextFont { get { return UiFonts.Get(role); } }

        void Changed()
        {
            lines = null;
            Invalidate();
            UiLayout.Reflow(this);
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Changed();
        }

        List<string> LinesFor(int width)
        {
            Font f = TextFont;
            if (lines == null || linesWidth != width || linesFont != f)
            {
                lines = UiTextMetrics.Break(Text, f, width, maxLines);
                linesWidth = width;
                linesFont = f;
            }
            return lines;
        }

        public int NaturalWidth
        {
            get
            {
                if (fixedWidth > 0) return fixedWidth;
                int max = 0;
                foreach (string part in (Text ?? "").Split('\n'))
                    max = Math.Max(max, UiTextMetrics.WidthOf(part.TrimEnd('\r'), TextFont));
                return max + 1;
            }
        }

        public int MeasureHeight(int width)
        {
            if (string.IsNullOrEmpty(Text)) return 0;
            return LinesFor(width).Count * UiTextMetrics.LineHeight(TextFont);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (string.IsNullOrEmpty(Text)) return;
            UiDraw.Prepare(e.Graphics);
            Font f = TextFont;
            int lh = UiTextMetrics.LineHeight(f);
            int y = 0;
            foreach (string line in LinesFor(Width))
            {
                int x = 0;
                if (align != HorizontalAlignment.Left)
                {
                    int spare = Width - UiTextMetrics.WidthOf(line, f);
                    x = Math.Max(0, align == HorizontalAlignment.Center ? spare / 2 : spare);
                }
                UiTextMetrics.DrawLine(e.Graphics, line, f, x, y, lh, ink);
                y += lh;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == UiNative.WM_NCHITTEST && !interactive)
            {
                m.Result = (IntPtr)UiNative.HTTRANSPARENT;
                return;
            }
            base.WndProc(ref m);
        }
    }

    class UiHairline : Control, IUiMeasure
    {
        public UiHairline()
        {
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            BackColor = UiColors.Hairline;
        }

        public int MeasureHeight(int width) { return UiScale.Line; }
    }

    // One icon. Running icons turn slowly so people can see that work is still going on.
    class UiIconBox : Control, IUiMeasure, IUiNatural
    {
        UiIcon icon;
        Color tint;
        readonly float sizeDip;
        Color plate = Color.Empty;
        Timer spinTimer;
        float spin;

        public UiIconBox(UiIcon icon, float sizeDip, Color tint)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            this.icon = icon;
            this.sizeDip = sizeDip;
            this.tint = tint;
            Size = new Size(NaturalWidth, NaturalWidth);
        }

        public UiIcon Icon
        {
            get { return icon; }
            set { if (icon != value) { icon = value; SyncTimer(); Invalidate(); } }
        }
        // Optional soft rounded background behind the icon.
        public Color Plate { get { return plate; } set { plate = value; Invalidate(); } }

        public int NaturalWidth { get { return UiScale.Px(sizeDip); } }
        public int MeasureHeight(int width) { return UiScale.Px(sizeDip); }

        void SyncTimer()
        {
            bool run = icon == UiIcon.Running && Visible && IsHandleCreated;
            if (run && spinTimer == null)
            {
                spinTimer = new Timer();
                spinTimer.Interval = 60;
                spinTimer.Tick += delegate { spin = (spin + 16f) % 360f; Invalidate(); };
                spinTimer.Start();
            }
            else if (!run && spinTimer != null)
            {
                spinTimer.Dispose();
                spinTimer = null;
            }
        }

        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); SyncTimer(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); SyncTimer(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && spinTimer != null) { spinTimer.Dispose(); spinTimer = null; }
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            if (plate != Color.Empty)
            {
                UiDraw.Box(e.Graphics, r, 8f * UiScale.Factor, plate, Color.Transparent, 0f);
                r.Inflate(-Width * 0.24f, -Height * 0.24f);
            }
            UiIcons.Draw(e.Graphics, icon, r, tint, spin);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == UiNative.WM_NCHITTEST) { m.Result = (IntPtr)UiNative.HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
    }

    enum UiButtonKind { Primary, Secondary, Quiet, Danger, DangerOutline, Nav }

    class UiButton : Button, IUiMeasure, IUiNatural
    {
        UiButtonKind kind;
        UiIcon icon = UiIcon.None;
        bool iconRight;
        bool small;
        bool selected;
        bool hover;
        bool pressed;
        string fontLanguage;
        string flashText;
        Timer flashTimer;

        public UiButton(string text, UiButtonKind kind)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Margin = Padding.Empty;
            this.kind = kind;
            Text = text ?? "";
            Size = new Size(NaturalWidth, MeasureHeight(0));
        }

        public UiButton(string text, UiButtonKind kind, UiIcon icon) : this(text, kind) { Icon = icon; }

        public UiButtonKind Kind { get { return kind; } set { if (kind != value) { kind = value; Changed(); } } }
        public UiIcon Icon { get { return icon; } set { if (icon != value) { icon = value; Changed(); } } }
        public bool IconRight { get { return iconRight; } set { iconRight = value; Invalidate(); } }
        public bool Small { get { return small; } set { small = value; Changed(); } }
        public bool Selected { get { return selected; } set { if (selected != value) { selected = value; Changed(); } } }

        // Draws the label in the script of this language, for language pickers.
        public string FontLanguage { set { fontLanguage = value; Changed(); } }

        public string FlashedText { get { return flashText ?? ""; } }

        // Shows a short confirmation such as "Copied" in the button itself.
        public void Flash(string text)
        {
            flashText = text;
            if (flashTimer == null)
            {
                flashTimer = new Timer();
                flashTimer.Interval = 1800;
                flashTimer.Tick += delegate { flashTimer.Stop(); flashText = null; Changed(); };
            }
            flashTimer.Stop();
            flashTimer.Start();
            Changed();
        }

        internal static Action<string> CopyForTests = null; // Tests must not replace what the user of the PC has copied.

        // Puts text on the clipboard and says on the button whether that worked. Another program may be using it.
        public void Copy(string text, string done, string failed)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                if (CopyForTests != null) CopyForTests(text);
                else Clipboard.SetText(text);
                Flash(done);
            }
            catch (ExternalException) { Flash(failed); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && flashTimer != null) { flashTimer.Dispose(); flashTimer = null; }
            base.Dispose(disposing);
        }

        void Changed()
        {
            Invalidate();
            UiLayout.Reflow(this);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Changed(); }

        Font LabelFont
        {
            get
            {
                bool strong = kind == UiButtonKind.Primary || kind == UiButtonKind.Danger || selected;
                UiFont role = small ? (strong ? UiFont.SmallStrong : UiFont.Small) : (strong ? UiFont.BodyStrong : UiFont.Body);
                return UiFonts.GetFor(role, fontLanguage);
            }
        }

        int IconSize { get { return UiScale.Px(small ? 14 : 16); } }

        int LabelWidth(string s)
        {
            Font f = kind == UiButtonKind.Nav ? UiFonts.GetFor(UiFont.BodyStrong, fontLanguage) : LabelFont;
            return UiTextMetrics.WidthOf(s, f);
        }

        int ContentWidth
        {
            get
            {
                int w = LabelWidth(Text);
                if (!string.IsNullOrEmpty(flashText)) w = Math.Max(w, LabelWidth(flashText));
                bool mark = icon != UiIcon.None || !string.IsNullOrEmpty(flashText);
                if (mark) w += IconSize + (w > 0 ? UiScale.Px(7) : 0);
                return w;
            }
        }

        public int NaturalWidth
        {
            get
            {
                if (string.IsNullOrEmpty(Text)) return MeasureHeight(0);
                float side = kind == UiButtonKind.Nav ? 12f : (small ? 11f : 16f);
                if (kind == UiButtonKind.Quiet) side = small ? 8f : 11f;
                return Math.Max(MinimumSize.Width, ContentWidth + UiScale.Px(side) * 2);
            }
        }

        public int MeasureHeight(int width)
        {
            if (kind == UiButtonKind.Nav) return UiScale.Px(44);
            return UiScale.Px(small ? 28 : 36);
        }

        public override Size GetPreferredSize(Size proposed) { return new Size(NaturalWidth, MeasureHeight(0)); }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { pressed = true; Invalidate(); } base.OnKeyDown(e); }
        protected override void OnKeyUp(KeyEventArgs e) { if (e.KeyCode == Keys.Space) { pressed = false; Invalidate(); } base.OnKeyUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { pressed = false; Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            if (!Enabled) { hover = false; pressed = false; }
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color behind = UiDraw.BehindOf(this);
            using (SolidBrush b = new SolidBrush(behind)) g.FillRectangle(b, ClientRectangle);
            UiDraw.Prepare(g);

            Color fill = Color.Transparent, border = Color.Transparent, ink = UiColors.Ink;
            if (kind == UiButtonKind.Primary)
            {
                fill = pressed ? UiColors.PrimaryPressed : (hover ? UiColors.PrimaryHover : UiColors.Primary);
                ink = Color.White;
            }
            else if (kind == UiButtonKind.Danger)
            {
                fill = pressed ? UiColors.DangerPressed : (hover ? UiColors.DangerHover : UiColors.Danger);
                ink = Color.White;
            }
            else if (kind == UiButtonKind.Quiet)
            {
                fill = pressed ? UiColors.PrimaryTintHover : (hover || selected ? UiColors.PrimaryTint : Color.Transparent);
                ink = UiColors.Primary;
            }
            else if (kind == UiButtonKind.Nav)
            {
                ink = selected ? UiColors.Primary : (hover ? UiColors.Ink : UiColors.InkSoft);
            }
            else
            {
                fill = pressed ? UiColors.PrimaryTint : (hover ? UiColors.SurfaceHover : UiColors.Surface);
                border = hover ? UiColors.BorderHover : UiColors.Border;
                ink = kind == UiButtonKind.DangerOutline ? UiColors.Danger : UiColors.Ink;
            }
            if (!Enabled)
            {
                if (kind != UiButtonKind.Quiet && kind != UiButtonKind.Nav) fill = UiColors.DisabledFill;
                border = Color.Transparent;
                ink = UiColors.InkDisabled;
            }

            float radius = 8f * UiScale.Factor;
            RectangleF all = new RectangleF(0, 0, Width, Height);
            if (kind != UiButtonKind.Nav) UiDraw.Box(g, all, radius, fill, border, UiScale.Line);
            else if (selected)
            {
                float bar = UiScale.Px(3);
                RectangleF line = new RectangleF(UiScale.Px(8), Height - bar, Width - UiScale.Px(16), bar);
                UiDraw.Box(g, line, bar / 2f, UiColors.Primary, Color.Transparent, 0f);
            }

            if (Focused && ShowFocusCues && Enabled)
            {
                bool filled = kind == UiButtonKind.Primary || kind == UiButtonKind.Danger;
                RectangleF ring = all;
                if (filled) ring.Inflate(-UiScale.Px(3), -UiScale.Px(3));
                else if (kind == UiButtonKind.Nav) ring = new RectangleF(UiScale.Px(2), UiScale.Px(6), Width - UiScale.Px(4), Height - UiScale.Px(13));
                UiDraw.Box(g, ring, filled ? radius - UiScale.Px(3) : radius, Color.Transparent, filled ? Color.White : UiColors.Primary, UiScale.Px(2));
            }

            string label = string.IsNullOrEmpty(flashText) ? Text : flashText;
            UiIcon mark = string.IsNullOrEmpty(flashText) ? icon : UiIcon.Check;
            Font f = LabelFont;
            int textW = UiTextMetrics.WidthOf(label, f);
            int iconW = mark != UiIcon.None ? IconSize : 0;
            int gap = (iconW > 0 && textW > 0) ? UiScale.Px(7) : 0;
            int room = Width - UiScale.Px(8) - iconW - gap;
            if (textW > room) { label = UiTextMetrics.Ellipsize(label, f, room); textW = UiTextMetrics.WidthOf(label, f); }
            int x = (Width - iconW - gap - textW) / 2;
            int shift = kind == UiButtonKind.Nav ? -UiScale.Px(1) : 0;
            bool right = iconRight && string.IsNullOrEmpty(flashText);
            int textX = right ? x : x + iconW + gap;
            int iconX = right ? x + textW + gap : x;
            if (iconW > 0)
                UiIcons.Draw(g, mark, new RectangleF(iconX, (Height - iconW) / 2 + shift, iconW, iconW), ink);
            int lh = UiTextMetrics.GlyphHeight(f);
            UiTextMetrics.DrawLine(g, label, f, textX, (Height - lh) / 2 + shift, lh, ink);
        }
    }

    // One choice in a list: a whole card that behaves like a radio button.
    class UiOption : RadioButton, IUiMeasure
    {
        string description = "";
        string badge = "";
        string caution = "";
        bool hover;

        public UiOption(string title, string description)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Margin = Padding.Empty;
            Text = title;
            this.description = description ?? "";
            AccessibleDescription = this.description;
        }

        public string Description
        {
            get { return description; }
            set { description = value ?? ""; AccessibleDescription = description; Invalidate(); UiLayout.Reflow(this); }
        }
        public string Badge { get { return badge; } set { badge = value ?? ""; Invalidate(); UiLayout.Reflow(this); } }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); UiLayout.Reflow(this); }

        // A short warning under the description, shown with a warning mark.
        public string Caution { get { return caution; } set { caution = value ?? ""; Invalidate(); UiLayout.Reflow(this); } }

        static int PadX { get { return UiScale.Px(18); } }
        static int PadY { get { return UiScale.Px(13); } }
        static int TextLeft { get { return PadX + UiScale.Px(18) + UiScale.Px(12); } }

        int TextWidth(int width) { return Math.Max(UiScale.Px(60), width - TextLeft - PadX); }

        public int MeasureHeight(int width)
        {
            int tw = TextWidth(width);
            int h = PadY * 2 + UiTextMetrics.LineHeight(UiFonts.Get(UiFont.BodyStrong));
            Font small = UiFonts.Get(UiFont.Small);
            if (description.Length > 0) h += UiScale.Px(2) + UiTextMetrics.Break(description, small, tw, 0).Count * UiTextMetrics.LineHeight(small);
            if (caution.Length > 0) h += UiScale.Px(6) + UiTextMetrics.Break(caution, small, tw - UiScale.Px(22), 0).Count * UiTextMetrics.LineHeight(small);
            return h;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        // Windows Forms checks a radio button whenever focus lands on it. Access mode must be a
        // deliberate choice, so only the arrow keys may select by moving focus.
        protected override void OnEnter(EventArgs e)
        {
            bool arrow = UiNative.KeyDown(Keys.Up) || UiNative.KeyDown(Keys.Down) ||
                UiNative.KeyDown(Keys.Left) || UiNative.KeyDown(Keys.Right);
            if (arrow) base.OnEnter(e);
            else Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) g.FillRectangle(b, ClientRectangle);
            UiDraw.Prepare(g);
            Color fill = Checked ? UiColors.PrimaryTint : (hover ? UiColors.SurfaceHover : UiColors.Surface);
            Color border = Checked ? UiColors.Primary : (hover ? UiColors.BorderHover : UiColors.Border);
            float stroke = Checked ? UiScale.Px(2) : UiScale.Line;
            UiDraw.Box(g, new RectangleF(0, 0, Width, Height), 12f * UiScale.Factor, fill, border, stroke);
            if (Focused && ShowFocusCues)
            {
                RectangleF ring = new RectangleF(0, 0, Width, Height);
                ring.Inflate(-UiScale.Px(4), -UiScale.Px(4));
                UiDraw.Box(g, ring, 8f * UiScale.Factor, Color.Transparent, UiColors.Primary, UiScale.Line);
            }

            Font strong = UiFonts.Get(UiFont.BodyStrong);
            Font small = UiFonts.Get(UiFont.Small);
            int titleH = UiTextMetrics.LineHeight(strong);
            int y = PadY;
            float d = UiScale.Px(18);
            RectangleF dot = new RectangleF(PadX, y + (titleH - d) / 2f, d, d);
            float ringW = Checked ? UiScale.Px(5) : Math.Max(1.5f, 1.4f * UiScale.Factor);
            using (SolidBrush b = new SolidBrush(UiColors.Surface)) g.FillEllipse(b, dot);
            using (Pen p = new Pen(Checked ? UiColors.Primary : (hover ? UiColors.Primary : UiColors.InkDisabled), ringW))
                g.DrawEllipse(p, dot.X + ringW / 2f, dot.Y + ringW / 2f, d - ringW, d - ringW);

            int tw = TextWidth(Width);
            int badgeSpace = 0;
            if (badge.Length > 0)
            {
                Font bf = UiFonts.Get(UiFont.SmallStrong);
                int bw = UiTextMetrics.WidthOf(badge, bf) + UiScale.Px(18);
                int bh = UiScale.Px(22);
                RectangleF br = new RectangleF(Width - PadX - bw, y + (titleH - bh) / 2f, bw, bh);
                UiDraw.Box(g, br, bh / 2f, Checked ? UiColors.Surface : UiColors.PrimaryTint, Color.Transparent, 0f);
                UiTextMetrics.DrawLine(g, badge, bf, (int)br.X + UiScale.Px(9), (int)br.Y, bh, UiColors.PrimaryPressed);
                badgeSpace = bw + UiScale.Px(10);
            }
            UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(Text, strong, tw - badgeSpace), strong, TextLeft, y, titleH, UiColors.Ink);
            y += titleH + UiScale.Px(2);
            int lh = UiTextMetrics.LineHeight(small);
            if (description.Length > 0)
            {
                foreach (string line in UiTextMetrics.Break(description, small, tw, 0))
                {
                    UiTextMetrics.DrawLine(g, line, small, TextLeft, y, lh, UiColors.InkSoft);
                    y += lh;
                }
            }
            if (caution.Length > 0)
            {
                y += UiScale.Px(6);
                float s = UiScale.Px(15);
                UiIcons.Draw(g, UiIcon.WarnCircle, new RectangleF(TextLeft, y + (lh - s) / 2f, s, s), UiColors.WarnIcon);
                foreach (string line in UiTextMetrics.Break(caution, small, tw - UiScale.Px(22), 0))
                {
                    UiTextMetrics.DrawLine(g, line, small, TextLeft + UiScale.Px(22), y, lh, UiColors.Warn);
                    y += lh;
                }
            }
        }
    }

    class UiCheck : CheckBox, IUiMeasure, IUiNatural
    {
        string description;
        bool hover;

        public UiCheck(string title, string description)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            UseMnemonic = false;
            Cursor = Cursors.Hand;
            Margin = Padding.Empty;
            Text = title;
            this.description = description ?? "";
            AccessibleDescription = this.description;
        }

        public string Description
        {
            get { return description; }
            set { description = value ?? ""; AccessibleDescription = description; Invalidate(); UiLayout.Reflow(this); }
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); UiLayout.Reflow(this); }

        static int TextLeft { get { return UiScale.Px(18) + UiScale.Px(10); } }

        public int NaturalWidth { get { return TextLeft + UiTextMetrics.WidthOf(Text, UiFonts.Get(UiFont.Body)) + UiScale.Px(4); } }

        public int MeasureHeight(int width)
        {
            Font body = UiFonts.Get(UiFont.Body), small = UiFonts.Get(UiFont.Small);
            int tw = Math.Max(UiScale.Px(40), width - TextLeft);
            int h = UiTextMetrics.Break(Text, body, tw, 0).Count * UiTextMetrics.LineHeight(body) + UiScale.Px(6);
            if (description.Length > 0) h += UiTextMetrics.Break(description, small, tw, 0).Count * UiTextMetrics.LineHeight(small);
            return h;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) g.FillRectangle(b, ClientRectangle);
            UiDraw.Prepare(g);
            Font body = UiFonts.Get(UiFont.Body), small = UiFonts.Get(UiFont.Small);
            int lh = UiTextMetrics.LineHeight(body);
            int y = UiScale.Px(3);
            float d = UiScale.Px(18);
            RectangleF box = new RectangleF(0, y + (lh - d) / 2f, d, d);
            Color fill = Checked ? (hover ? UiColors.PrimaryHover : UiColors.Primary) : UiColors.Surface;
            Color border = Checked ? fill : (hover ? UiColors.Primary : UiColors.InkDisabled);
            if (!Enabled) { fill = Checked ? UiColors.InkDisabled : UiColors.DisabledFill; border = UiColors.Border; }
            UiDraw.Box(g, box, 4f * UiScale.Factor, fill, border, Math.Max(1.4f, 1.3f * UiScale.Factor));
            if (Checked)
            {
                using (Pen p = new Pen(Color.White, Math.Max(1.8f, 1.8f * UiScale.Factor)))
                {
                    p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(box.X + d * 0.25f, box.Y + d * 0.52f),
                        new PointF(box.X + d * 0.43f, box.Y + d * 0.69f),
                        new PointF(box.X + d * 0.75f, box.Y + d * 0.33f)
                    });
                }
            }
            if (Focused && ShowFocusCues)
                UiDraw.Box(g, new RectangleF(0, 0, Width, Height), 5f * UiScale.Factor, Color.Transparent, UiColors.Primary, UiScale.Line);

            int tw = Math.Max(UiScale.Px(40), Width - TextLeft);
            foreach (string line in UiTextMetrics.Break(Text, body, tw, 0))
            {
                UiTextMetrics.DrawLine(g, line, body, TextLeft, y, lh, Enabled ? UiColors.Ink : UiColors.InkDisabled);
                y += lh;
            }
            int sh = UiTextMetrics.LineHeight(small);
            if (description.Length > 0)
            {
                foreach (string line in UiTextMetrics.Break(description, small, tw, 0))
                {
                    UiTextMetrics.DrawLine(g, line, small, TextLeft, y, sh, Enabled ? UiColors.InkMuted : UiColors.InkDisabled);
                    y += sh;
                }
            }
        }
    }

    // Rounded frame around a standard single-line text box.
    class UiInput : Panel, IUiMeasure
    {
        public readonly TextBox Box = new TextBox();
        UiIcon leadIcon = UiIcon.None;
        string placeholder = "";
        bool hover;

        public UiInput()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Margin = Padding.Empty;
            TabStop = false;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = UiFonts.Get(UiFont.Body);
            Box.ForeColor = UiColors.Ink;
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Box.ReadOnlyChanged += delegate { SyncColors(); };
            Box.EnabledChanged += delegate { SyncColors(); };
            Box.HandleCreated += delegate { ApplyPlaceholder(); };
            Controls.Add(Box);
            Click += delegate { if (Box.Enabled) Box.Focus(); };
            MouseEnter += delegate { hover = true; Invalidate(); };
            MouseLeave += delegate { hover = false; Invalidate(); };
            SyncColors();
            Height = MeasureHeight(0);
        }

        public UiIcon LeadIcon { set { leadIcon = value; PlaceBox(); Invalidate(); } }

        public string Placeholder { set { placeholder = value ?? ""; ApplyPlaceholder(); } }

        void ApplyPlaceholder()
        {
            if (placeholder.Length > 0) Box.AccessibleName = placeholder;
            if (Box.IsHandleCreated) UiNative.SendMessage(Box.Handle, UiNative.EM_SETCUEBANNER, (IntPtr)1, placeholder);
        }

        // Looks like a field that shows a value rather than one to type in.
        bool Quiet { get { return !Box.Enabled || Box.ReadOnly; } }

        void SyncColors()
        {
            Color fill = Quiet ? UiColors.SurfaceMuted : UiColors.Surface;
            BackColor = fill;
            Box.BackColor = fill;
            Box.ForeColor = Box.Enabled ? UiColors.Ink : UiColors.InkDisabled;
            Invalidate();
        }

        public int MeasureHeight(int width) { return UiScale.Px(36); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); PlaceBox(); }

        public void RefreshFont()
        {
            if (Box.Font != UiFonts.Get(UiFont.Mono)) Box.Font = UiFonts.Get(UiFont.Body);
            PlaceBox();
        }

        void PlaceBox()
        {
            int left = UiScale.Px(12) + (leadIcon != UiIcon.None ? UiScale.Px(22) : 0);
            int h = Box.PreferredHeight;
            Box.SetBounds(left, (Height - h) / 2, Math.Max(10, Width - left - UiScale.Px(12)), h);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            bool focus = Box.Focused && !Quiet;
            Color border = focus ? UiColors.Primary : (hover && !Quiet ? UiColors.BorderHover : UiColors.Border);
            UiDraw.Box(e.Graphics, new RectangleF(0, 0, Width, Height), 8f * UiScale.Factor, BackColor, border, focus ? UiScale.Px(2) : UiScale.Line);
            if (leadIcon != UiIcon.None)
            {
                float s = UiScale.Px(14);
                UiIcons.Draw(e.Graphics, leadIcon, new RectangleF(UiScale.Px(12), (Height - s) / 2f, s, s), UiColors.InkMuted);
            }
        }
    }

    // Read-only text for logs and commands. A RichTextBox shows scroll bars only when they are needed and
    // lets the Chinese inside code use the same font as the rest of the window.
    class UiTextArea : Panel, IUiMeasure
    {
        public readonly RichTextBox Box = new RichTextBox();
        readonly float heightDip;
        string shown = "";

        public UiTextArea(bool wrap, float heightDip)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.heightDip = heightDip;
            Margin = Padding.Empty;
            TabStop = false;
            BackColor = UiColors.SurfaceMuted;
            Box.ReadOnly = true;
            Box.DetectUrls = false;
            Box.WordWrap = wrap;
            Box.ScrollBars = RichTextBoxScrollBars.Both;
            Box.LanguageOption = RichTextBoxLanguageOptions.UIFonts;
            Box.BorderStyle = BorderStyle.None;
            Box.BackColor = UiColors.SurfaceMuted;
            Box.ForeColor = UiColors.Ink;
            Box.Font = UiFonts.Get(UiFont.Mono);
            Box.GotFocus += delegate { Invalidate(); };
            Box.LostFocus += delegate { Invalidate(); };
            Controls.Add(Box);
        }

        public int MeasureHeight(int width) { return UiScale.Px(heightDip); }

        // The original text. Characters that would be invisible are shown as escapes in the box.
        public string Value
        {
            get { return shown; }
            set
            {
                string next = value ?? "";
                if (next == shown) return;
                shown = next;
                if (next.Length == 0) Box.Clear();
                else Box.Rtf = ToRtf(next);
            }
        }

        static string ToRtf(string text)
        {
            float dpi;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) dpi = g.DpiY;
            Font mono = UiFonts.Get(UiFont.Mono), wide = UiFonts.WideCompanion(mono);
            int halfPoints = (int)Math.Round(mono.Size * 144f / dpi);
            int lineTwips = (int)Math.Round(UiTextMetrics.GlyphHeight(mono) * 1.18f * 1440f / dpi);
            string s = UiTextMetrics.Visible(text).Replace("\r\n", "\n").Replace('\r', '\n');
            System.Text.StringBuilder sb = new System.Text.StringBuilder(s.Length * 2 + 200);
            sb.Append("{\\rtf1\\ansi\\uc1\\deff0{\\fonttbl{\\f0\\fmodern ").Append(mono.Name).Append(";}{\\f1\\fnil ").Append(wide.Name)
                .Append(";}}\\pard\\sl-").Append(lineTwips).Append("\\slmult0\\f0\\fs").Append(halfPoints).Append(' ');
            bool inWide = false;
            foreach (char c in s)
            {
                bool w = UiTextMetrics.IsWide(c);
                if (w != inWide) { sb.Append(w ? "\\f1 " : "\\f0 "); inWide = w; }
                if (c == '\n') sb.Append("\\line ");
                else if (c == '\t') sb.Append("\\tab ");
                else if (c == '\\' || c == '{' || c == '}') sb.Append('\\').Append(c);
                else if (c < ' ' || c > '~') sb.Append("\\u").Append((int)(short)c).Append('?');
                else sb.Append(c);
            }
            return sb.Append('}').ToString();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Box.SetBounds(UiScale.Px(12), UiScale.Px(10), Math.Max(10, Width - UiScale.Px(18)), Math.Max(10, Height - UiScale.Px(16)));
        }

        public void ScrollToEnd()
        {
            Box.Select(Box.TextLength, 0);
            Box.ScrollToCaret();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            UiDraw.Box(e.Graphics, new RectangleF(0, 0, Width, Height), 8f * UiScale.Factor, BackColor,
                Box.Focused ? UiColors.BorderHover : UiColors.Border, UiScale.Line);
        }
    }

    // Owner-drawn list with a hover state and no flicker.
    class UiList : ListBox
    {
        public delegate void ItemPainter(Graphics g, Rectangle bounds, object item, bool selected);

        readonly ItemPainter painter;
        int hoverIndex = -1;

        public UiList(float itemHeightDip, ItemPainter painter)
        {
            this.painter = painter;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            DrawMode = DrawMode.OwnerDrawFixed;
            BorderStyle = BorderStyle.None;
            IntegralHeight = false;
            BackColor = UiColors.Surface;
            Margin = Padding.Empty;
            ItemHeight = Math.Min(255, UiScale.Px(itemHeightDip));
        }

        void PaintItem(Graphics g, int index, Rectangle r)
        {
            bool sel = index == SelectedIndex;
            using (SolidBrush b = new SolidBrush(BackColor)) g.FillRectangle(b, r);
            UiDraw.Prepare(g);
            Rectangle inner = new Rectangle(r.X, r.Y, r.Width, r.Height - UiScale.Px(2));
            Color fill = sel ? UiColors.PrimaryTint : (index == hoverIndex ? UiColors.SurfaceHover : Color.Transparent);
            UiDraw.Box(g, inner, 8f * UiScale.Factor, fill, sel && Focused && ShowFocusCues ? UiColors.Primary : Color.Transparent, UiScale.Line);
            painter(g, inner, Items[index], sel);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= Items.Count || e.Bounds.Width <= 0 || e.Bounds.Height <= 0) return;
            using (BufferedGraphics buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds))
            {
                PaintItem(buffer.Graphics, e.Index, e.Bounds);
                buffer.Render(e.Graphics);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
            for (int i = Math.Max(0, TopIndex); i < Items.Count; i++)
            {
                Rectangle r = GetItemRectangle(i);
                if (r.Top >= ClientSize.Height) break;
                if (e.ClipRectangle.IntersectsWith(r)) PaintItem(e.Graphics, i, r);
            }
        }

        void SetHover(int index)
        {
            if (index == hoverIndex) return;
            int old = hoverIndex;
            hoverIndex = index;
            if (old >= 0 && old < Items.Count) Invalidate(GetItemRectangle(old));
            if (index >= 0 && index < Items.Count) Invalidate(GetItemRectangle(index));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexFromPoint(e.Location);
            SetHover(i >= 0 && i < Items.Count && GetItemRectangle(i).Contains(e.Location) ? i : -1);
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { SetHover(-1); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
    }

    enum UiProgressState { Running, Success, Error }

    class UiProgressBar : Control, IUiMeasure
    {
        int value;
        UiProgressState state = UiProgressState.Running;
        int finished, total = 1;
        double expectedSeconds;
        DateTime stepStarted;
        Timer timer;

        public UiProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.ProgressBar;
        }

        public int Value
        {
            get { return value; }
            set { this.value = Math.Max(0, Math.Min(100, value)); AccessibleDescription = this.value + "%"; Invalidate(); }
        }
        public UiProgressState State { get { return state; } set { state = value; Invalidate(); } }
        public int MeasureHeight(int width) { return UiScale.Px(8); }

        // For a check whose steps can be counted. Within a step the bar moves on ever more slowly and never
        // reaches the next step by itself, so a slow step does not look stuck.
        public void Track(int finishedSteps, int allSteps, double secondsPerStep)
        {
            finished = finishedSteps;
            total = Math.Max(1, allSteps);
            expectedSeconds = secondsPerStep;
            stepStarted = DateTime.UtcNow;
            if (timer == null)
            {
                timer = new Timer();
                timer.Interval = 200;
                timer.Tick += delegate { Advance(); };
                timer.Start();
            }
            Advance();
        }

        public void StopTracking()
        {
            if (timer != null) { timer.Dispose(); timer = null; }
        }

        // Set after Track when the same step is shown by a new bar, so it does not jump back.
        public DateTime StepStarted
        {
            get { return stepStarted; }
            set { stepStarted = value; Advance(); }
        }

        void Advance()
        {
            double waited = Math.Max(0, (DateTime.UtcNow - stepStarted).TotalSeconds);
            double part = finished >= total ? 0 : 0.9 * (1 - Math.Exp(-waited / expectedSeconds));
            int now = (int)(100 * (finished + part) / total);
            if (now != value) Value = now;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) StopTracking();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            float r = Height / 2f;
            UiDraw.Box(e.Graphics, new RectangleF(0, 0, Width, Height), r, Color.FromArgb(224, 233, 247), Color.Transparent, 0f);
            if (value <= 0) return;
            Color fill = state == UiProgressState.Success ? UiColors.Success : (state == UiProgressState.Error ? UiColors.Danger : UiColors.Primary);
            UiDraw.Box(e.Graphics, new RectangleF(0, 0, Math.Max(Height, Width * value / 100f), Height), r, fill, Color.Transparent, 0f);
        }
    }

    // Where the user is in the wizard.
    class UiStepper : Control, IUiMeasure
    {
        string[] steps = new string[0];
        int active;
        bool failed;

        public UiStepper()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        public void SetSteps(string[] labels, int activeIndex, bool activeFailed)
        {
            steps = labels ?? new string[0];
            active = Math.Max(0, Math.Min(steps.Length - 1, activeIndex));
            failed = activeFailed;
            if (steps.Length > 0) AccessibleName = (active + 1) + "/" + steps.Length + " " + steps[active];
            Invalidate();
        }

        public string[] Steps { get { return steps; } }
        public int ActiveIndex { get { return active; } }
        public int MeasureHeight(int width) { return UiScale.Px(26); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (steps.Length == 0) return;
            Graphics g = e.Graphics;
            UiDraw.Prepare(g);
            Font normal = UiFonts.Get(UiFont.Small), strong = UiFonts.Get(UiFont.SmallStrong);
            float d = UiScale.Px(22);
            int gap = UiScale.Px(8);
            int[] textW = new int[steps.Length];
            int used = 0;
            for (int i = 0; i < steps.Length; i++)
            {
                textW[i] = UiTextMetrics.WidthOf(steps[i], strong);
                used += (int)d + gap + textW[i];
            }
            int link = steps.Length > 1 ? Math.Max(UiScale.Px(12), Math.Min(UiScale.Px(120), (Width - used) / (steps.Length - 1))) : 0;
            int x = 0;
            float top = (Height - d) / 2f;
            for (int i = 0; i < steps.Length; i++)
            {
                RectangleF c = new RectangleF(x, top, d, d);
                bool done = i < active, now = i == active;
                Color fill = now ? (failed ? UiColors.Danger : UiColors.Primary) : (done ? UiColors.PrimaryTint : UiColors.Surface);
                Color border = now ? fill : (done ? UiColors.PrimaryBorder : UiColors.Border);
                UiDraw.Box(g, c, d / 2f, fill, border, Math.Max(1.2f, 1.2f * UiScale.Factor));
                if (done)
                {
                    float s = d * 0.56f;
                    UiIcons.Draw(g, UiIcon.Check, new RectangleF(c.X + (d - s) / 2f, c.Y + (d - s) / 2f, s, s), UiColors.Primary);
                }
                else
                {
                    string n = now && failed ? "!" : (i + 1).ToString();
                    int nw = UiTextMetrics.WidthOf(n, strong);
                    UiTextMetrics.DrawLine(g, n, strong, (int)Math.Round(c.X + (d - nw) / 2f), (int)Math.Round(top), (int)d, now ? Color.White : UiColors.InkMuted);
                }
                UiTextMetrics.DrawLine(g, steps[i], now ? strong : normal, x + (int)d + gap, (int)Math.Round(top), (int)d,
                    now ? UiColors.Ink : (done ? UiColors.InkSoft : UiColors.InkMuted));
                x += (int)d + gap + textW[i];
                if (i < steps.Length - 1)
                {
                    int pad = UiScale.Px(10);
                    if (link > pad * 2)
                        using (Pen p = new Pen(done ? UiColors.PrimaryBorder : UiColors.Border, UiScale.Px(2)))
                            g.DrawLine(p, x + pad, Height / 2f, x + link - pad, Height / 2f);
                    x += link;
                }
            }
        }
    }

    enum UiStepState { Pending, Running, Done, Failed, Skipped }

    class UiStepItem
    {
        public string Label = "";
        public string Detail = "";
        public UiStepState State = UiStepState.Pending;
    }

    // Checklist that shows every step from the start, so people see how much is left.
    class UiStepList : Control, IUiMeasure
    {
        public readonly List<UiStepItem> Items = new List<UiStepItem>();
        readonly Timer spinTimer = new Timer();
        float spin;

        public UiStepList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.List;
            spinTimer.Interval = 60;
            spinTimer.Tick += delegate { spin = (spin + 16f) % 360f; Invalidate(); };
        }

        static int RowHeight { get { return UiScale.Px(36); } }

        public int MeasureHeight(int width) { return Math.Max(1, Items.Count) * RowHeight; }

        public void ItemsChanged()
        {
            bool running = false;
            System.Text.StringBuilder spoken = new System.Text.StringBuilder();
            foreach (UiStepItem it in Items)
            {
                if (it.State == UiStepState.Running) running = true;
                spoken.Append(it.Label).Append(it.Detail.Length > 0 ? ": " + it.Detail : "").Append(". ");
            }
            AccessibleDescription = spoken.ToString();
            spinTimer.Enabled = running && Visible;
            Invalidate();
            UiLayout.Reflow(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) spinTimer.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            UiDraw.Prepare(g);
            Font body = UiFonts.Get(UiFont.Body), strong = UiFonts.Get(UiFont.BodyStrong), small = UiFonts.Get(UiFont.Small);
            int left = UiScale.Px(20) + UiScale.Px(14);
            int labelW = Math.Min(UiScale.Px(270), (int)(Width * 0.42f));
            for (int i = 0; i < Items.Count; i++)
            {
                UiStepItem it = Items[i];
                int y = i * RowHeight;
                if (i > 0)
                    using (SolidBrush b = new SolidBrush(UiColors.Hairline)) g.FillRectangle(b, left, y, Width - left, UiScale.Line);
                float s = UiScale.Px(18);
                RectangleF ir = new RectangleF(UiScale.Px(1), y + (RowHeight - s) / 2f, s, s);
                UiIcon icon = UiIcon.Pending;
                Color ink = UiColors.InkMuted, note = UiColors.InkMuted;
                Font f = body;
                if (it.State == UiStepState.Running) { icon = UiIcon.Running; ink = UiColors.Ink; note = UiColors.InkSoft; f = strong; }
                else if (it.State == UiStepState.Done) { icon = UiIcon.CheckCircle; ink = UiColors.Ink; }
                else if (it.State == UiStepState.Failed) { icon = UiIcon.ErrorCircle; ink = UiColors.Danger; note = UiColors.Danger; f = strong; }
                else if (it.State == UiStepState.Skipped) icon = UiIcon.Skipped;
                UiIcons.Draw(g, icon, ir, UiColors.Primary, spin);
                UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(it.Label, f, labelW - UiScale.Px(8)), f, left, y, RowHeight, ink);
                if (!string.IsNullOrEmpty(it.Detail))
                {
                    int noteX = left + labelW;
                    UiTextMetrics.DrawLine(g, UiTextMetrics.Ellipsize(it.Detail, small, Width - noteX), small, noteX, y, RowHeight, note);
                }
            }
        }
    }

    // A colored notice: icon, headline, explanation, and optionally buttons on the right.
    class UiBanner : UiCard
    {
        readonly UiIconBox mark;
        readonly UiLabel title;
        readonly UiLabel body;
        readonly UiStack texts = new UiStack(3f);
        readonly UiRow row = new UiRow(12f);

        public UiBanner() : this(false) { }

        // large is for the one status that sums up a page.
        public UiBanner(bool large) : base(0f)
        {
            mark = new UiIconBox(UiIcon.InfoCircle, large ? 32f : 20f, UiColors.Primary);
            title = new UiLabel("", large ? UiFont.Heading : UiFont.BodyStrong);
            body = new UiLabel("", large ? UiFont.Body : UiFont.Small, UiColors.InkSoft);
            Padding = large ? UiScale.Pad(20, 16, 20, 16) : UiScale.Pad(16, 12, 16, 12);
            if (large) row.Gap = UiScale.Px(16);
            texts.Add(title);
            texts.Add(body);
            row.Add(mark);
            row.Add(texts);
            row.Stretch = texts;
            Add(row);
        }

        public UiLabel BodyLabel { get { return body; } }
        public UiRow Row { get { return row; } }

        public void Set(UiTone tone, string titleText, string bodyText)
        {
            Set(tone, UiDraw.ToneIcon(tone), titleText, bodyText);
        }

        public void Set(UiTone tone, UiIcon icon, string titleText, string bodyText)
        {
            using (UiLayout.Batch())
            {
                Tone = tone;
                mark.Icon = icon;
                Color fill, border, ink;
                UiDraw.ToneColors(tone, out fill, out border, out ink);
                title.Ink = tone == UiTone.None ? UiColors.Ink : ink;
                title.Text = titleText ?? "";
                body.Text = bodyText ?? "";
                UiLayout.SetShown(title, !string.IsNullOrEmpty(titleText));
                UiLayout.SetShown(body, !string.IsNullOrEmpty(bodyText));
                AccessibleName = title.Text + " " + body.Text;
                UiLayout.Reflow(this);
            }
        }
    }

    enum UiMarkStyle
    {
        Solid,
        Outline,
        Painted   // Solid, painted from left to right again and again. Only for the window shown while Setup starts.
    }

    // The brush mark from the logo. It never stands for progress; that is what UiProgressBar is for.
    class UiMarkBox : Control, IUiMeasure, IUiNatural
    {
        readonly UiMarkStyle style;
        readonly Color color;
        readonly float widthDip;
        readonly Timer timer;
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

        public UiMarkBox(UiMarkStyle style, Color color, float widthDip)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            this.style = style;
            this.color = color;
            this.widthDip = widthDip;
            if (style != UiMarkStyle.Painted) return;
            timer = new Timer();
            timer.Interval = 20;
            timer.Tick += delegate { Invalidate(); };
            timer.Start();
            clock.Start();
        }

        public int NaturalWidth { get { return UiScale.Px(widthDip); } }
        public int MeasureHeight(int width) { return UiScale.Px(widthDip * UiMark.Aspect); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timer != null) timer.Dispose();
            base.Dispose(disposing);
        }

        // Paint in, stay, wipe out: the visible part of the width, from and to, at a moment of the cycle.
        internal static void PaintedPart(long milliseconds, out float from, out float to)
        {
            float t = milliseconds % 3200;
            to = Ease(t / 900f);
            from = Ease((t - 2500f) / 600f);
        }

        static float Ease(float x)
        {
            x = Math.Max(0f, Math.Min(1f, x));
            return x * x * (3f - 2f * x);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            UiDraw.Prepare(g);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            if (style == UiMarkStyle.Outline) { UiMark.Line(g, r, color); return; }
            if (style == UiMarkStyle.Painted)
            {
                float from, to;
                PaintedPart(clock.ElapsedMilliseconds, out from, out to);
                if (to <= from) return;
                g.SetClip(new RectangleF(Width * from, 0, Width * (to - from), Height));
            }
            UiMark.Fill(g, r, color);
            g.ResetClip();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == UiNative.WM_NCHITTEST) { m.Result = (IntPtr)UiNative.HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
    }

    // A small filled circle, optionally with a number in it.
    class UiDot : Control, IUiMeasure, IUiNatural
    {
        readonly float sizeDip;
        readonly Color fill;

        public UiDot(string text, float sizeDip, Color fill)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.Graphic;
            this.sizeDip = sizeDip;
            this.fill = fill;
            Text = text ?? "";
        }

        public int NaturalWidth { get { return UiScale.Px(sizeDip); } }
        public int MeasureHeight(int width) { return UiScale.Px(sizeDip); }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            using (SolidBrush b = new SolidBrush(fill)) e.Graphics.FillEllipse(b, 0, 0, Width, Height);
            if (Text.Length == 0) return;
            Font f = UiFonts.Get(UiFont.SmallStrong);
            UiTextMetrics.DrawLine(e.Graphics, Text, f, (Width - UiTextMetrics.WidthOf(Text, f)) / 2, 0, Height, UiColors.PrimaryPressed);
        }
    }

    // A colored dot with its meaning, for legends.
    class UiDotLabel : Control, IUiMeasure, IUiNatural
    {
        readonly Color dot;

        public UiDotLabel(Color dot)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
            this.dot = dot;
        }

        static int TextLeft { get { return UiScale.Px(10) + UiScale.Px(7); } }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); UiLayout.Reflow(this); }
        public int NaturalWidth { get { return TextLeft + UiTextMetrics.WidthOf(Text, UiFonts.Get(UiFont.Small)) + UiScale.Px(8); } }
        public int MeasureHeight(int width) { return UiTextMetrics.LineHeight(UiFonts.Get(UiFont.Small)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            UiDraw.Prepare(e.Graphics);
            float d = UiScale.Px(10);
            using (SolidBrush b = new SolidBrush(dot)) e.Graphics.FillEllipse(b, 0, (Height - d) / 2f, d, d);
            UiTextMetrics.DrawLine(e.Graphics, Text, UiFonts.Get(UiFont.Small), TextLeft, 0, Height, UiColors.InkSoft);
        }
    }

    // "1 Do this  2 Then this" as short numbered lines.
    class UiNumberedList : UiStack
    {
        public readonly List<UiLabel> Lines = new List<UiLabel>();

        public UiNumberedList(int count) : base(8f)
        {
            for (int i = 1; i <= count; i++)
            {
                UiRow row = new UiRow(12f);
                row.AlignTop = true;
                row.Add(new UiDot(i.ToString(), 22f, UiColors.PrimaryTint));
                UiLabel line = new UiLabel("", UiFont.Body);
                row.Add(line);
                row.Stretch = line;
                Lines.Add(line);
                Add(row);
            }
        }
    }

    // Text to copy elsewhere, always shown in full.
    class UiQuote : UiCard
    {
        public readonly UiLabel Label = new UiLabel("", UiFont.Small);

        public UiQuote() : base(0f)
        {
            BackColor = UiColors.SurfaceMuted;
            Radius = 8f;
            Padding = UiScale.Pad(14, 10, 14, 10);
            Add(Label);
        }
    }

    // The pairing card of both programs: one thing to do at a time. The owner supplies the texts.
    // idle | starting | waiting | incoming | approved | done | rejected | expired | error
    class UiPairing : UiCard
    {
        readonly UiIconBox mark = new UiIconBox(UiIcon.Link, 26f, UiColors.Primary);
        readonly UiCard codeCard = new UiCard(4f);
        public readonly UiLabel Title = new UiLabel("", UiFont.Heading);
        public readonly UiLabel Body = new UiLabel("", UiFont.Body, UiColors.InkSoft);
        public readonly UiNumberedList Steps = new UiNumberedList(3);
        public readonly UiQuote Message = new UiQuote();
        public readonly UiLabel Code = new UiLabel("", UiFont.PairCode, UiColors.PrimaryPressed);
        public readonly UiLabel Origin = new UiLabel("", UiFont.Small, UiColors.InkSoft);
        public readonly UiLabel Hint = new UiLabel("", UiFont.Small, UiColors.InkSoft);
        public readonly UiButton Approve = new UiButton("", UiButtonKind.Primary, UiIcon.Check);
        public readonly UiButton Reject = new UiButton("", UiButtonKind.Secondary);
        public readonly UiButton CopyMessage = new UiButton("", UiButtonKind.Primary, UiIcon.Copy);
        public readonly UiButton NewCode = new UiButton("", UiButtonKind.Secondary, UiIcon.Refresh);
        public readonly UiButton Start = new UiButton("", UiButtonKind.Primary);

        // Explains the steps next to the message, for people who pair for the first time.
        public bool StepsWhileWaiting { get; set; }

        public UiPairing() : base(14f)
        {
            Padding = UiScale.Pad(20, 18, 20, 18);
            UiRow head = Add(new UiRow(14f));
            head.AlignTop = true;
            head.Add(mark);
            UiStack texts = head.Add(new UiStack(3f));
            texts.Add(Title);
            texts.Add(Body);
            head.Stretch = texts;
            Add(Steps);
            Add(Message);
            codeCard.Tone = UiTone.Info;
            Code.Align = HorizontalAlignment.Center;
            Origin.Align = HorizontalAlignment.Center;
            codeCard.Add(Code);
            codeCard.Add(Origin);
            Add(codeCard);
            Add(Hint);
            UiRow buttons = Add(new UiRow());
            foreach (UiButton b in new UiButton[] { Approve, Reject, CopyMessage, NewCode, Start }) buttons.Add(b);
        }

        // True while a pairing connection is open or being opened.
        public static bool IsOpen(string state)
        {
            return state == "starting" || state == "waiting" || state == "incoming" || state == "approved";
        }

        public void SetState(string state)
        {
            UiIcon icon = UiIcon.Link;
            if (state == "starting" || state == "waiting" || state == "approved") icon = UiIcon.Running;
            else if (state == "incoming") icon = UiIcon.Shield;
            else if (state == "done") icon = UiIcon.CheckCircle;
            else if (state == "rejected") icon = UiIcon.Skipped;
            else if (state == "expired" || state == "error") icon = UiIcon.WarnCircle;
            mark.Icon = icon;
            bool waiting = state == "waiting";
            UiLayout.SetShown(Steps, state == "idle" || (waiting && StepsWhileWaiting));
            UiLayout.SetShown(Message, waiting);
            UiLayout.SetShown(codeCard, state == "incoming" || state == "approved");
            UiLayout.SetShown(Hint, waiting && Hint.Text.Length > 0);
            Offer(Approve, state == "incoming");
            Offer(Reject, state == "incoming");
            Offer(CopyMessage, waiting);
            Offer(NewCode, waiting || state == "approved");
        }

        public static void Offer(UiButton button, bool offered)
        {
            button.Enabled = offered;
            UiLayout.SetShown(button, offered);
        }
    }

    // Shown in place of a list that has nothing in it.
    class UiEmptyState : UiCard
    {
        public readonly UiLabel Title;
        public readonly UiLabel Body;

        public UiEmptyState() : base(6f)
        {
            CenterContent = true;
            UiRow top = new UiRow();
            top.CenterContent = true;
            top.Add(new UiMarkBox(UiMarkStyle.Outline, UiMark.Black, 96f));
            Add(top);
            Title = Add(new UiLabel("", UiFont.Heading), 18f);
            Body = Add(new UiLabel("", UiFont.Body, UiColors.InkSoft));
            Title.Align = HorizontalAlignment.Center;
            Body.Align = HorizontalAlignment.Center;
        }
    }

    // Icon, bold line, and explanation side by side.
    class UiFeature : UiRow
    {
        public readonly UiLabel Title;
        public readonly UiLabel Body;

        public UiFeature(UiIcon icon, string title, string body) : base(12f)
        {
            AlignTop = true;
            UiIconBox box = new UiIconBox(icon, 34f, UiColors.Primary);
            box.Plate = UiColors.PrimaryTint;
            Title = new UiLabel(title, UiFont.BodyStrong);
            Body = new UiLabel(body, UiFont.Small, UiColors.InkSoft);
            UiStack texts = new UiStack(1f);
            texts.Add(Title);
            texts.Add(Body);
            Add(box);
            Add(texts);
            Stretch = texts;
        }
    }

    // "Name   value   [button]" line for settings and status lists.
    class UiField : UiRow
    {
        public readonly UiLabel Label;
        public readonly UiLabel Value;

        public UiField(float nameWidthDip) : base(10f)
        {
            Label = new UiLabel("", UiFont.Small, UiColors.InkMuted);
            Label.FixedWidthDip = nameWidthDip;
            Value = new UiLabel("", UiFont.Body);
            Value.MaxLines = 1;
            Value.Interactive = true;
            Add(Label);
            Add(Value);
            Stretch = Value;
        }

        public override int MeasureHeight(int width) { return Math.Max(UiScale.Px(34), base.MeasureHeight(width)); }
    }
}
