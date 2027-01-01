using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Hafuch;

/// <summary>The colors and letters of the settings window: those of the icon, light or dark like the rest of Windows.</summary>
sealed class Look
{
    public readonly Color Back, Text, Quiet, Line, Field, Edge, Accent, OnAccent;
    /// The user has chosen their own colors, and needs them.
    public readonly bool Plain = SystemInformation.HighContrast;
    public readonly bool Dark;

    public static readonly Color Coffee = Color.FromArgb(0x3A, 0x24, 0x1A), Cream = Color.FromArgb(0xFD, 0xF3, 0xE3);

    public Look()
    {
        using var theme = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        Dark = theme?.GetValue("AppsUseLightTheme") is 0;
        static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
        (Back, Text, Quiet, Line, Field, Edge, Accent, OnAccent) =
            Plain ? (SystemColors.Window, SystemColors.WindowText, SystemColors.WindowText, SystemColors.WindowText, SystemColors.Window, SystemColors.WindowText, SystemColors.Highlight, SystemColors.HighlightText)
            : Dark ? (C(0x211814), C(0xF6EDE3), C(0xB9A798), C(0x3A2C25), C(0x30231D), C(0x5A463B), C(0xF0A052), C(0x2B1A12))
            : (C(0xFCFAF8), C(0x241A15), C(0x75675E), C(0xE9E2DC), C(0xFFFFFF), C(0xCFC3BA), C(0xB8621B), C(0xFFFFFF));
    }

    /// The letters Windows 11 uses, or else those of Windows 10.
    static readonly string Regular = Installed("Segoe UI Variable Text", "Segoe UI"), Strong = Installed("Segoe UI Variable Text Semibold", "Segoe UI Semibold");
    static string Installed(string wanted, string otherwise) { using var font = new Font(wanted, 10); return font.Name == wanted ? wanted : otherwise; }
    public static Font Letters(float size, bool strong = false) => new(strong ? Strong : Regular, size, GraphicsUnit.Pixel);

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color color) { using var path = Round(r, radius); using var brush = new SolidBrush(color); g.FillPath(brush, path); }
    public static void Draw(Graphics g, RectangleF r, float radius, Color color, float width) { using var path = Round(r, radius); using var pen = new Pen(color, width); g.DrawPath(pen, path); }

    /// Makes the title bar one with what is below it, where Windows lets us.
    public void Dress(Form window)
    {
        void Set(int what, int value) => DwmSetWindowAttribute(window.Handle, what, ref value, 4);
        Set(20, Plain ? 0 : 1);
        Set(35, Plain ? -1 : ColorTranslator.ToWin32(Coffee));
        Set(36, Plain ? -1 : ColorTranslator.ToWin32(Cream));
    }

    /// Menus as dark as the rest. Windows has this only for itself, without a name, but leaves it where others can find it.
    public static void AllowDarkMenus()
    {
        if (Environment.OSVersion.Version.Build < 18362) return;
        try { SetPreferredAppMode(1); } catch (EntryPointNotFoundException) { }
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] static extern int SetPreferredAppMode(int mode);
}

/// <summary>A row of the window with a switch at its end. To everyone but the eye it is a check box.</summary>
sealed class Switch(Look look, float scale) : CheckBox
{
    bool over;
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(look.Back);
        TextRenderer.DrawText(g, Text, Font, ClientRectangle, look.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float w = 40 * scale, h = 20 * scale, line = Math.Max(1, scale);
        var track = new RectangleF(Width - w - 3 * scale, (Height - h) / 2, w, h);
        Look.Fill(g, track, h, Checked ? look.Accent : look.Field);
        if (!Checked) Look.Draw(g, track, h, over ? look.Text : look.Quiet, line);
        float knob = (over ? 14 : 12) * scale, inset = (h - knob) / 2;
        using var brush = new SolidBrush(Checked ? look.OnAccent : over ? look.Text : look.Quiet);
        g.FillEllipse(brush, Checked ? track.Right - inset - knob : track.X + inset, track.Y + inset, knob, knob);
        if (Focused && ShowFocusCues) Look.Draw(g, RectangleF.Inflate(track, 2.5f * scale, 2.5f * scale), h, look.Text, 1.5f * scale);
    }
}

/// <summary>A button with round ends, and what pressing it does drawn at its end.</summary>
sealed class Pill(Look look, float scale, Pill.Mark mark) : Button
{
    public enum Mark { None, Opens, Removes }
    bool over;
    protected override void OnMouseEnter(EventArgs e) { over = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { over = false; Invalidate(); base.OnMouseLeave(e); }

    const TextFormatFlags Flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis;
    public int Wanted => TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, 99), TextFormatFlags.NoPadding).Width + (int)((24 + (Image != null ? 24 : 0) + (mark != Mark.None ? 18 : 0)) * scale);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(look.Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float line = Math.Max(1, scale), x = 12 * scale, end = Width - 12 * scale, middle = Height / 2f;
        var body = new RectangleF(line, line, Width - 2 * line - 1, Height - 2 * line - 1);
        Look.Fill(g, body, 8 * scale, look.Field);
        Look.Draw(g, body, 8 * scale, over ? look.Quiet : look.Edge, line);
        if (Focused && ShowFocusCues) Look.Draw(g, body, 8 * scale, look.Accent, 2 * scale);
        if (Image != null) { g.DrawImage(Image, x - 2 * scale, middle - 8 * scale, 16 * scale, 16 * scale); x += 20 * scale; }
        using var pen = new Pen(look.Quiet, 1.5f * scale) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        if (mark == Mark.Opens) { g.DrawLines(pen, new PointF[] { new(end - 9 * scale, middle - 2 * scale), new(end - 5 * scale, middle + 2 * scale), new(end - scale, middle - 2 * scale) }); end -= 16 * scale; }
        if (mark == Mark.Removes)
        {
            float r = 3.5f * scale, c = end - r;
            g.DrawLine(pen, c - r, middle - r, c + r, middle + r);
            g.DrawLine(pen, c - r, middle + r, c + r, middle - r);
            end -= 14 * scale;
        }
        TextRenderer.DrawText(g, Text, Font, Rectangle.FromLTRB((int)x, 0, (int)end, Height - 1), look.Text, Flags | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
    }
}
