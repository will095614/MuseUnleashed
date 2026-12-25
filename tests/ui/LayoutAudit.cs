// LayoutAudit.cs - Finds visible defects in a real window: text that is cut off, controls outside their
// parent, overlapping controls, English sentences in a Chinese window, and text-table keys shown as text.
// Used by test_ui_layout.py. Give a folder instead of "-" to also save a picture of every page.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using MuseUi;

static class LayoutAudit
{
    static readonly Regex EnglishSentence = new Regex(@"[A-Za-z']{2,}(?: [A-Za-z']{2,}){3,}");
    static readonly Regex RawKey = new Regex(@"^[A-Z][a-z]+[A-Za-z]*(?:Title|Body|Note|Caution|Badge)$|^[A-Z][A-Za-z]+_[A-Za-z_]+$");

    public static int Defects;
    // Texts that are English on purpose, such as an error message quoted for a bug report.
    public static string[] EnglishAllowed = new string[0];
    public static bool Chinese;

    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, int message, IntPtr which, IntPtr unused);
    const int WM_GETICON = 0x7F;

    static void Report(string page, Control c, string problem)
    {
        Defects++;
        Console.WriteLine("DEFECT " + page + ": " + c.GetType().Name + " \"" + OneLine(c.Text) + "\" " + problem);
    }

    public static Size ReadSize(string text)
    {
        string[] sides = text.Split('x');
        return new Size(int.Parse(sides[0]), int.Parse(sides[1]));
    }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    const uint OnlyTheSize = 0x0002 | 0x0004 | 0x0010; // Not the place, not the order, and without activating it.

    // Shows a window far away from the screen in the size it was designed for. Windows Forms never makes a window
    // larger than the real screen, so this asks Windows directly. The result is the same on every PC.
    public static void Open(Form form, int width, int height, Size screen)
    {
        Size wanted = new Size(Math.Min(UiScale.Px(width), screen.Width), Math.Min(UiScale.Px(height), screen.Height));
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-32000, -32000);
        form.ShowInTaskbar = false;
        form.Show();
        if (form.Size != wanted)
        {
            form.MinimumSize = Size.Empty;
            form.MaximumSize = wanted;
            SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, wanted.Width, wanted.Height, OnlyTheSize);
        }
        Application.DoEvents();
        if (form.Size != wanted) throw new InvalidOperationException("The window is " + form.Size + " and not " + wanted);
    }

    static string OneLine(string s) { return (s ?? "").Replace("\r", "").Replace("\n", " "); }

    // Lets the window draw itself (a crash while drawing must fail the test), then checks it.
    public static void Check(Form form, string page, string folder)
    {
        Application.DoEvents();
        Walk(form, page);
        IntPtr small = SendMessage(form.Handle, WM_GETICON, IntPtr.Zero, IntPtr.Zero), large = SendMessage(form.Handle, WM_GETICON, (IntPtr)1, IntPtr.Zero);
        if (small != UiLogo.TitleIcon.Handle) Report(page, form, "does not show the red mark in the title bar");
        if (large == IntPtr.Zero || large == small) Report(page, form, "lost the app icon that the taskbar shows");
        if (folder == "-") return;
        for (int i = 0; i < 3; i++) // Native controls draw a little later.
        {
            Thread.Sleep(8);
            Application.DoEvents();
        }
        WindowPicture.Save(form, Path.Combine(folder, page + ".png"));
    }

    static void Walk(Control parent, string page)
    {
        List<Control> shown = new List<Control>();
        foreach (Control c in parent.Controls) if (c.Visible) shown.Add(c);
        for (int i = 0; i < shown.Count; i++)
        {
            Control c = shown[i];
            CheckPlace(parent, c, page);
            CheckText(c, page);
            if (parent is UiContainer)
                for (int k = i + 1; k < shown.Count; k++)
                {
                    Rectangle both = Rectangle.Intersect(c.Bounds, shown[k].Bounds);
                    if (both.Width > 0 && both.Height > 0) Report(page, c, "overlaps " + shown[k].GetType().Name + " \"" + OneLine(shown[k].Text) + "\"");
                }
            Walk(c, page);
        }
    }

    static void CheckPlace(Control parent, Control c, string page)
    {
        if (parent is Form) return;
        Rectangle room = parent.ClientRectangle;
        bool outside = c.Left < room.Left || c.Right > room.Right;
        if (!(parent is UiScrollPage)) outside |= c.Top < room.Top || c.Bottom > room.Bottom;
        if (outside) Report(page, c, "does not fit in " + parent.GetType().Name + ": " + c.Bounds + " in " + room.Size);
    }

    static void CheckText(Control c, string page)
    {
        UiLabel label = c as UiLabel;
        if (label != null && label.Text.Length > 0)
        {
            if (label.MeasureHeight(label.Width) > label.Height) Report(page, c, "needs height " + label.MeasureHeight(label.Width) + ", has " + label.Height);
            if (label.MaxLines == 1 && label.NaturalWidth > label.Width + 1) Report(page, c, "is cut: needs " + label.NaturalWidth + ", has " + label.Width);
        }
        UiButton button = c as UiButton;
        if (button != null && button.Width < button.NaturalWidth) Report(page, c, "is cut: needs " + button.NaturalWidth + ", has " + button.Width);
        IUiMeasure any = c as IUiMeasure;
        if (any != null && label == null && !(c is UiTextArea) && any.MeasureHeight(c.Width) > c.Height + 1)
            Report(page, c, "needs height " + any.MeasureHeight(c.Width) + ", has " + c.Height);

        string text = c.Text ?? "";
        if (RawKey.IsMatch(text)) Report(page, c, "shows the name of a missing text");
        if (Chinese && !(c.Parent is UiQuote) && !(c is RichTextBox) && !(c is TextBox))
        {
            foreach (string allowed in EnglishAllowed) text = text.Replace(allowed, "");
            if (EnglishSentence.IsMatch(text)) Report(page, c, "is an English sentence in a Chinese window");
        }
    }
}

// Photographs a window the way Windows really draws it, with title bar and native controls.
static class WindowPicture
{
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Edges edges, int size);

    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }

    public static void Save(Form form, string path)
    {
        const int VisibleFrame = 9;
        Edges whole, seen;
        GetWindowRect(form.Handle, out whole);
        if (DwmGetWindowAttribute(form.Handle, VisibleFrame, out seen, 16) != 0) seen = whole;
        using (Bitmap all = new Bitmap(whole.Right - whole.Left, whole.Bottom - whole.Top, PixelFormat.Format32bppRgb))
        {
            using (Graphics g = Graphics.FromImage(all))
            {
                IntPtr dc = g.GetHdc();
                PrintWindow(form.Handle, dc, 2);
                g.ReleaseHdc(dc);
            }
            Rectangle keep = new Rectangle(seen.Left - whole.Left, seen.Top - whole.Top, seen.Right - seen.Left, seen.Bottom - seen.Top);
            using (Bitmap cut = all.Clone(keep, PixelFormat.Format24bppRgb)) cut.Save(path);
        }
    }
}
