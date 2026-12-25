// UiLayout.cs - Small layout engine shared by MuseUnleashed-Setup.exe and MuseBridgeTray.exe.
// Every container asks its children how tall they are for a given width, then places them, so pages
// line up the same way at any display scale and in any language without hand-tuned row heights.
// Pure .NET Framework 4.x (C# 5.0). Keep all comments and identifiers in English.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace MuseUi
{
    interface IUiMeasure
    {
        // Height in pixels this control needs when it is given this width in pixels.
        int MeasureHeight(int width);
    }

    interface IUiNatural
    {
        // Width in pixels this control wants when it does not have to stretch or wrap.
        int NaturalWidth { get; }
    }

    static class UiLayout
    {
        static int arranging;
        static int batch;
        static readonly HashSet<Control> dirty = new HashSet<Control>();

        internal static bool Busy { get { return arranging > 0 || batch > 0; } }

        public static int HeightOf(Control c, int width)
        {
            IUiMeasure m = c as IUiMeasure;
            return m != null ? m.MeasureHeight(Math.Max(1, width)) : c.Height;
        }

        public static int WidthOf(Control c)
        {
            IUiNatural n = c as IUiNatural;
            return n != null ? n.NaturalWidth : c.Width;
        }

        public static void Place(Control c, int x, int y, int width, int height)
        {
            c.SetBounds(x, y, Math.Max(0, width), Math.Max(0, height));
            UiContainer k = c as UiContainer;
            if (k != null) k.Arrange();
        }

        internal static void Run(UiContainer root)
        {
            if (Busy) return;
            arranging++;
            try { root.Arrange(); }
            finally { arranging--; }
            LayOutWaiting();
        }

        // Shows or hides a child and closes the gap it leaves. Use this instead of Visible, because
        // Visible also reads false while the whole page is hidden.
        public static void SetShown(Control c, bool shown)
        {
            UiContainer k = c.Parent as UiContainer;
            if (k != null && k.Shows(c) == shown && c.Visible == shown) return;
            if (k != null) k.MarkShown(c, shown);
            c.Visible = shown;
            Reflow(c.Parent);
        }

        // Call after changing text or anything else that can change a control's size.
        public static void Reflow(Control from)
        {
            Control top = null;
            for (Control c = from; c != null; c = c.Parent)
            {
                if (c is UiScrollPage) { top = c; break; }
                if (c is UiContainer) top = c;
                else if (top != null) break;
            }
            if (top == null || arranging > 0) return;
            if (batch > 0) { dirty.Add(top); return; }
            LayOut(top);
        }

        // For a page that gets another size while something else is being arranged. Its turn comes right after.
        internal static void Defer(Control top) { dirty.Add(top); }

        static void LayOutWaiting()
        {
            if (Busy || dirty.Count == 0) return;
            Control[] tops = new Control[dirty.Count];
            dirty.CopyTo(tops);
            dirty.Clear();
            foreach (Control t in tops) LayOut(t);
        }

        static void LayOut(Control top)
        {
            if (top.IsDisposed) return;
            UiContainer k = top as UiContainer;
            if (k != null) Run(k);
            else top.PerformLayout();
        }

        // Group many changes into one layout pass: using (UiLayout.Batch()) { ... }
        public static IDisposable Batch() { return new BatchScope(); }

        class BatchScope : IDisposable
        {
            bool open = true;
            public BatchScope() { batch++; }
            public void Dispose()
            {
                if (!open) return;
                open = false;
                batch--;
                LayOutWaiting();
            }
        }
    }

    abstract class UiContainer : Panel, IUiMeasure
    {
        readonly HashSet<Control> hidden = new HashSet<Control>();
        // Windows Forms reorders Controls behind our back when a hidden child gets its window handle,
        // so the order on screen is kept here.
        readonly List<Control> order = new List<Control>();

        protected UiContainer()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Margin = Padding.Empty;
            Padding = Padding.Empty;
        }

        public bool Shows(Control c) { return !hidden.Contains(c); }

        internal void MarkShown(Control c, bool shown)
        {
            if (shown) hidden.Remove(c);
            else hidden.Add(c);
        }

        protected List<Control> ShownChildren()
        {
            List<Control> list = new List<Control>(order.Count);
            foreach (Control c in order)
                if (Shows(c)) list.Add(c);
            return list;
        }

        public T Add<T>(T child) where T : Control
        {
            Controls.Add(child);
            return child;
        }

        public abstract int MeasureHeight(int width);
        public abstract void Arrange();

        protected override void OnLayout(LayoutEventArgs e)
        {
            // Sizes are decided from the top down, so a detached or half-built branch can wait.
            if (Parent != null && !UiLayout.Busy) UiLayout.Reflow(this);
        }

        protected override void OnControlAdded(ControlEventArgs e)
        {
            order.Add(e.Control);
            base.OnControlAdded(e);
        }

        protected override void OnControlRemoved(ControlEventArgs e)
        {
            order.Remove(e.Control);
            hidden.Remove(e.Control);
            base.OnControlRemoved(e);
        }

        // From top to bottom or left to right, including children that are not shown.
        public IList<Control> Ordered { get { return order.AsReadOnly(); } }
    }

    // Children from top to bottom, each as wide as the stack.
    class UiStack : UiContainer
    {
        readonly Dictionary<Control, int> gapsBefore = new Dictionary<Control, int>();

        public int Gap { get; set; }

        // Takes whatever height is left over, but never less than FillMinHeight.
        public Control Fill { get; set; }
        public int FillMinHeight { get; set; }
        // Centers everything vertically when there is room to spare. Not used together with Fill.
        public bool CenterContent { get; set; }

        public UiStack() { }
        public UiStack(float gapDip) { Gap = UiScale.Px(gapDip); }

        public T Add<T>(T child, float gapBeforeDip) where T : Control
        {
            gapsBefore[child] = UiScale.Px(gapBeforeDip);
            return Add(child);
        }

        int GapBefore(Control c, bool first)
        {
            if (first) return 0;
            int g;
            return gapsBefore.TryGetValue(c, out g) ? g : Gap;
        }

        int ChildHeight(Control c, int width)
        {
            return c == Fill ? FillMinHeight : UiLayout.HeightOf(c, width);
        }

        public override int MeasureHeight(int width)
        {
            int inner = width - Padding.Horizontal;
            int total = Padding.Vertical;
            bool first = true;
            foreach (Control c in ShownChildren())
            {
                total += GapBefore(c, first) + ChildHeight(c, inner);
                first = false;
            }
            return total;
        }

        public override void Arrange()
        {
            int inner = ClientSize.Width - Padding.Horizontal;
            if (inner <= 0) return;
            int spare = Math.Max(0, ClientSize.Height - MeasureHeight(ClientSize.Width));
            int y = Padding.Top + (CenterContent && Fill == null ? spare / 2 : 0);
            bool first = true;
            foreach (Control c in ShownChildren())
            {
                y += GapBefore(c, first);
                first = false;
                int h = ChildHeight(c, inner);
                if (c == Fill) h += spare;
                UiLayout.Place(c, Padding.Left, y, inner, h);
                y += h;
            }
        }
    }

    // Children from left to right. One child may stretch; the rest keep their natural width.
    class UiRow : UiContainer, IUiNatural
    {
        public int Gap { get; set; }
        public Control Stretch { get; set; }
        public bool AlignTop { get; set; }
        public bool CenterContent { get; set; }
        // Moves children that do not fit onto another line. Not used together with Stretch.
        public bool Wrap { get; set; }

        public UiRow() { Gap = UiScale.Px(8); }
        public UiRow(float gapDip) { Gap = UiScale.Px(gapDip); }

        public int NaturalWidth
        {
            get
            {
                int total = Padding.Horizontal;
                List<Control> kids = ShownChildren();
                foreach (Control c in kids) total += UiLayout.WidthOf(c);
                return total + Math.Max(0, kids.Count - 1) * Gap;
            }
        }

        class Line
        {
            public readonly List<Control> Items = new List<Control>();
            public readonly List<int> Widths = new List<int>();
            public int Width;
            public int Height;
        }

        List<Line> Lines(int inner)
        {
            List<Line> lines = new List<Line>();
            Line cur = new Line();
            lines.Add(cur);
            List<Control> kids = ShownChildren();
            int fixedWidth = 0;
            foreach (Control c in kids)
                if (c != Stretch) fixedWidth += UiLayout.WidthOf(c);
            int gaps = Math.Max(0, kids.Count - 1) * Gap;
            foreach (Control c in kids)
            {
                int w = c == Stretch ? Math.Max(UiScale.Px(24), inner - fixedWidth - gaps) : UiLayout.WidthOf(c);
                if (Wrap && cur.Items.Count > 0 && cur.Width + Gap + w > inner)
                {
                    cur = new Line();
                    lines.Add(cur);
                }
                if (Wrap) w = Math.Min(w, inner);
                cur.Width += (cur.Items.Count > 0 ? Gap : 0) + w;
                cur.Items.Add(c);
                cur.Widths.Add(w);
                cur.Height = Math.Max(cur.Height, UiLayout.HeightOf(c, w));
            }
            return lines;
        }

        public override int MeasureHeight(int width)
        {
            int total = Padding.Vertical;
            List<Line> lines = Lines(width - Padding.Horizontal);
            for (int i = 0; i < lines.Count; i++) total += lines[i].Height + (i > 0 ? Gap : 0);
            return total;
        }

        public override void Arrange()
        {
            int inner = ClientSize.Width - Padding.Horizontal;
            if (inner <= 0) return;
            List<Line> lines = Lines(inner);
            int y = Padding.Top;
            foreach (Line line in lines)
            {
                int rowHeight = lines.Count == 1 ? Math.Max(line.Height, ClientSize.Height - Padding.Vertical) : line.Height;
                int x = Padding.Left;
                if (CenterContent) x += Math.Max(0, (inner - line.Width) / 2);
                for (int i = 0; i < line.Items.Count; i++)
                {
                    Control c = line.Items[i];
                    int h = UiLayout.HeightOf(c, line.Widths[i]);
                    int top = AlignTop ? y : y + (rowHeight - h) / 2;
                    UiLayout.Place(c, x, top, line.Widths[i], h);
                    x += line.Widths[i] + Gap;
                }
                y += rowHeight + Gap;
            }
        }
    }

    // Children side by side in weighted columns.
    class UiColumns : UiContainer
    {
        public int Gap { get; set; }
        public float[] Weights { get; set; }
        // Stretches every column to the height of the tallest one.
        public bool EqualHeight { get; set; }

        public UiColumns(float gapDip, params float[] weights)
        {
            EqualHeight = true;
            Gap = UiScale.Px(gapDip);
            Weights = weights;
        }

        int[] ColumnWidths(int inner, int count)
        {
            int[] result = new int[count];
            float sum = 0f;
            for (int i = 0; i < count; i++) sum += Weight(i);
            int room = Math.Max(0, inner - Gap * Math.Max(0, count - 1));
            int used = 0;
            for (int i = 0; i < count; i++)
            {
                result[i] = i == count - 1 ? room - used : (int)Math.Round(room * Weight(i) / sum);
                used += result[i];
            }
            return result;
        }

        float Weight(int i) { return Weights != null && i < Weights.Length ? Weights[i] : 1f; }

        public override int MeasureHeight(int width)
        {
            List<Control> kids = ShownChildren();
            int[] widths = ColumnWidths(width - Padding.Horizontal, kids.Count);
            int max = 0;
            for (int i = 0; i < kids.Count; i++) max = Math.Max(max, UiLayout.HeightOf(kids[i], widths[i]));
            return max + Padding.Vertical;
        }

        public override void Arrange()
        {
            List<Control> kids = ShownChildren();
            if (kids.Count == 0 || ClientSize.Width <= Padding.Horizontal) return;
            int[] widths = ColumnWidths(ClientSize.Width - Padding.Horizontal, kids.Count);
            int full = ClientSize.Height - Padding.Vertical;
            int x = Padding.Left;
            for (int i = 0; i < kids.Count; i++)
            {
                int h = EqualHeight ? full : Math.Min(full, UiLayout.HeightOf(kids[i], widths[i]));
                UiLayout.Place(kids[i], x, Padding.Top, widths[i], h);
                x += widths[i] + Gap;
            }
        }
    }

    // A white rounded box. A tone turns it into a colored notice; plain cards stay neutral.
    class UiCard : UiStack
    {
        UiTone tone = UiTone.None;
        float radius = 12f;

        public UiCard() : this(12f) { }

        public UiCard(float gapDip) : base(gapDip)
        {
            Padding = UiScale.Pad(20, 16, 20, 16);
            BackColor = UiColors.Surface;
        }

        public UiTone Tone
        {
            get { return tone; }
            set
            {
                if (tone == value) return;
                tone = value;
                Color fill, border, ink;
                UiDraw.ToneColors(tone, out fill, out border, out ink);
                BackColor = fill;
                Invalidate(true);
            }
        }

        public float Radius { get { return radius; } set { radius = value; Invalidate(); } }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(UiDraw.BehindOf(this))) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill, border, ink;
            UiDraw.ToneColors(tone, out fill, out border, out ink);
            UiDraw.Prepare(e.Graphics);
            UiDraw.Box(e.Graphics, new RectangleF(0, 0, Width, Height), radius * UiScale.Factor, BackColor, border, UiScale.Line);
        }
    }

    // A page that scrolls only when its content really does not fit.
    class UiScrollPage : Panel
    {
        public readonly UiStack Body;
        bool laying;

        public UiScrollPage(float gapDip)
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            Margin = Padding.Empty;
            AutoScroll = true;
            BackColor = UiColors.Canvas;
            Body = new UiStack(gapDip);
            Controls.Add(Body);
        }

        public bool Scrolls { get; private set; }

        protected override void OnLayout(LayoutEventArgs e)
        {
            if (laying || Body == null) return;
            if (UiLayout.Busy) { UiLayout.Defer(this); return; }
            laying = true;
            try
            {
                int fullWidth = Width, fullHeight = Height;
                int w = fullWidth - Padding.Horizontal;
                if (w <= 0 || fullHeight <= 0) return;
                int h = Body.MeasureHeight(w);
                Scrolls = h + Padding.Vertical > fullHeight;
                if (Scrolls)
                {
                    w -= SystemInformation.VerticalScrollBarWidth;
                    h = Body.MeasureHeight(w);
                    AutoScrollMinSize = new Size(1, h + Padding.Vertical);
                }
                else
                {
                    AutoScrollMinSize = Size.Empty;
                    h = fullHeight - Padding.Vertical;
                }
                Body.SetBounds(Padding.Left + AutoScrollPosition.X, Padding.Top + AutoScrollPosition.Y, w, h);
                UiLayout.Run(Body);
                base.OnLayout(e);
            }
            finally { laying = false; }
        }

        // Keep the position when focus moves inside a page that already shows the focused control.
        protected override Point ScrollToControl(Control activeControl)
        {
            Rectangle r = RectangleToClient(activeControl.RectangleToScreen(activeControl.ClientRectangle));
            return ClientRectangle.Contains(r) ? AutoScrollPosition : base.ScrollToControl(activeControl);
        }
    }
}
