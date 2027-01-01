using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>
/// The top of the settings window: a keyboard with the keys of the shortcut in orange, and a box to try it in.
/// Keys go down as they are pressed, and when the window opens it shows by itself what the app is for.
/// </summary>
sealed class Board : Control
{
    /// A key, known by where it is, as Windows numbers that.
    record struct Key(int Code, float X, float Width, string Latin, string Hebrew = "");

    static readonly Key[][] Rows =
    [
        Row([(1, 1, "esc", ""), .. Many([0x3B, 0x3C, 0x3D, 0x3E, 0x3F, 0x40, 0x41, 0x42, 0x43, 0x44, 0x57, 0x58], "F1 F2 F3 F4 F5 F6 F7 F8 F9 F10 F11 F12"), (0x45, 1, "pause", ""), (0x153, 1, "del", "")]),
        Row([(0x29, 1, "`", ""), .. Many(From(2, 12), "1 2 3 4 5 6 7 8 9 0 - ="), (14, 2, "backspace", "")]),
        Row([(15, 1.5f, "tab", ""), .. Many(From(16, 12), "Q W E R T Y U I O P [ ]", "/ ' ק ר א ט ו ן ם פ"), (0x2B, 1.5f, "\\", "")]),
        Row([(0x3A, 1.75f, "caps", ""), .. Many(From(30, 11), "A S D F G H J K L ; '", "ש ד ג כ ע י ח ל ך ף ,"), (28, 2.25f, "enter", "")]),
        Row([(Shift, 2.25f, "shift", ""), .. Many(From(44, 10), "Z X C V B N M , . /", "ז ס ב ה נ מ צ ת ץ ."), (RightShift, 2.75f, "shift", "")]),
        Row([(Ctrl, 1.5f, "ctrl", ""), (Win, 1.25f, "win", ""), (Alt, 1.25f, "alt", ""), (57, 7, "", ""), (RightAlt, 1.25f, "alt gr", ""), (0x15D, 1.25f, "menu", ""), (RightCtrl, 1.5f, "ctrl", "")]),
    ];
    const int Shift = 42, RightShift = 54, Ctrl = 29, RightCtrl = 0x11D, Alt = 56, RightAlt = 0x138, Win = 0x15B;

    static IEnumerable<int> From(int first, int count) => Enumerable.Range(first, count);
    static IEnumerable<(int, float, string, string)> Many(IEnumerable<int> codes, string latin, string hebrew = "")
    {
        string[] l = latin.Split(' '), h = hebrew.Split(' ');
        return codes.Select((code, i) => (code, 1f, l[i], i < h.Length ? h[i] : ""));
    }
    static Key[] Row((int Code, float Width, string Latin, string Hebrew)[] keys)
    {
        float x = 0;
        return keys.Select(k => { var key = new Key(k.Code, x, k.Width, k.Latin, k.Hebrew); x += k.Width; return key; }).ToArray();
    }

    /// The top row is lower, as on a laptop. All in widths of one key.
    const float Units = 15, RowHeight = 0.88f, TopRow = 0.62f;

    public readonly TextBox Sample = new() { Name = "sample", BorderStyle = BorderStyle.None, AccessibleName = "Try it" };
    readonly HashSet<int> marked = [], down = [];
    Settings settings = new(null);
    Look look = new();
    float scale = 1;
    string hint = "";
    /// Which showing is under way. A later one, or the user typing, ends it.
    int showing;

    public Board()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        AccessibleRole = AccessibleRole.Grouping;
        Controls.Add(Sample);
        Sample.TextChanged += (_, _) => { if (Sample.TextLength > 0) { showing++; Prompt("Type here"); } Lean(Sample.Text); };
        Sample.KeyDown += (_, e) => { if (e.KeyCode == Keys.Back && e.Control && !e.Alt) { EraseWord(); e.SuppressKeyPress = true; } };
    }

    public string Hint { set { hint = value; AccessibleName = value; Invalidate(); } }

    const float Side = 20, Gap = 14, BoxHeight = 44;
    float Unit => (Width / scale - 2 * Side) / Units;
    float KeysHeight => Unit * ((Rows.Length - 1) * RowHeight + TopRow);
    RectangleF Box => new(Side * scale, (12 + KeysHeight + Gap) * scale, Width - 2 * Side * scale, BoxHeight * scale);

    /// Fits everything to the width, and to the shortcut in use.
    public void Arrange(Settings settings, Look look, float scale, int width)
    {
        (this.settings, this.look, this.scale) = (settings, look, scale);
        Width = width;
        Height = (int)((12 + KeysHeight + Gap + BoxHeight + 38) * scale);
        BackColor = look.Plain ? look.Back : Look.Coffee;
        Sample.Font = Look.Letters(18 * scale);
        Sample.BackColor = look.Plain ? look.Back : Look.Cream;
        Sample.ForeColor = look.Plain ? look.Text : Look.Coffee;
        var box = Box;
        Sample.SetBounds((int)(box.X + 14 * scale), (int)(box.Y + (box.Height - Sample.PreferredHeight) / 2), (int)(box.Width - 28 * scale), Sample.PreferredHeight);
        marked.Clear();
        marked.UnionWith(settings.Own?.Codes(Ctrl, Alt, Shift, Win) ?? settings.Trigger switch { Trigger.DoubleShift => [Shift, RightShift], Trigger.DoubleCtrl => [Ctrl, RightCtrl], _ => [RightCtrl] });
        Invalidate();
    }

    // ---- Keys going down

    /// As Windows reports a key to a window: with a bit for the right-hand ones, except for Shift.
    public void Press(int code, bool isDown) { if (isDown ? down.Add(code) : down.Remove(code)) Invalidate(); }
    public void LetGo() { down.Clear(); Invalidate(); }

    /// Shows the shortcut being pressed.
    public async void Tap() => await Tap(++showing);

    async Task<bool> Tap(int mine)
    {
        var keys = settings.Trigger == Trigger.Own ? marked.ToArray() : [marked.First()];
        for (int i = settings.Trigger is Trigger.DoubleShift or Trigger.DoubleCtrl ? 2 : 1; i > 0; i--)
        {
            down.UnionWith(keys); Invalidate();
            await Task.Delay(130);
            down.ExceptWith(keys); Invalidate();
            await Task.Delay(90);
            if (mine != showing || IsDisposed) return false;
        }
        return true;
    }

    /// Types a word on the wrong layout and fixes it. Only in the picture: nothing is typed anywhere.
    public async void Show(bool automatic)
    {
        int mine = ++showing;
        if (!Moves) { Prompt("Type here"); return; }
        Prompt("");
        await Task.Delay(500);
        string typed = "";
        foreach (char c in "akuo")
        {
            if (mine != showing || IsDisposed) return;
            int code = Rows.SelectMany(r => r).First(k => k.Latin == char.ToUpperInvariant(c).ToString()).Code;
            Press(code, true); Prompt(typed += c);
            await Task.Delay(120);
            Press(code, false);
            await Task.Delay(90);
        }
        await Task.Delay(400);
        if (mine != showing || IsDisposed || !automatic && !await Tap(mine)) return;
        Prompt("שלום");
        await Task.Delay(1800);
        if (mine == showing && !IsDisposed) Prompt("Type here");
    }

    /// On Ctrl+Backspace, for which a plain Windows box types a character that no font has.
    void EraseWord()
    {
        string text = Sample.Text;
        int end = Sample.SelectionStart, start = end;
        if (Sample.SelectionLength == 0)
        {
            while (start > 0 && char.IsWhiteSpace(text[start - 1])) start--;
            while (start > 0 && !char.IsWhiteSpace(text[start - 1])) start--;
            if (start == end) return;
            Sample.Select(start, end - start);
        }
        // In a way that can be undone.
        SendMessage(Sample.Handle, 0xC2, (IntPtr)1, "");
    }

    /// What the box says while it is empty.
    void Prompt(string text) { if (!Sample.IsHandleCreated) return; if (Sample.TextLength == 0) Lean(text); SendMessage(Sample.Handle, 0x1501, (IntPtr)1, text); }

    /// Hebrew goes from the right. Asking the box itself would make a new one, and lose what can be undone in the old.
    void Lean(string text)
    {
        const int style = -16, more = -20, right = 2, fromRight = 0x3000;
        bool isHebrew = text.FirstOrDefault(char.IsLetter) is >= 'א' and <= 'ת';
        int now = GetWindowLong(Sample.Handle, more), next = isHebrew ? now | fromRight : now & ~fromRight;
        if (now == next) return;
        int aligned = GetWindowLong(Sample.Handle, style);
        SetWindowLong(Sample.Handle, style, isHebrew ? aligned | right : aligned & ~right);
        SetWindowLong(Sample.Handle, more, next);
        Sample.Invalidate();
    }

    static bool Moves { get { bool on = true; SystemParametersInfo(0x1042, 0, ref on, 0); return on; } }

    // ---- Drawing

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var letters = Look.Letters(Unit * 0.34f * scale, strong: true);
        using var words = Look.Letters(Unit * 0.275f * scale);
        float y = 12 * scale, unit = Unit * scale;
        for (int i = 0; i < Rows.Length; i++)
        {
            float height = unit * (i == 0 ? TopRow : RowHeight);
            foreach (var key in Rows[i]) Draw(g, key, new RectangleF(Side * scale + key.X * unit, y, key.Width * unit, height), letters, words);
            y += height;
        }

        var box = Box;
        Look.Fill(g, box, 8 * scale, Sample.BackColor);
        if (look.Plain) Look.Draw(g, box, 8 * scale, look.Text, scale);
        using var small = Look.Letters(13 * scale);
        TextRenderer.DrawText(g, hint, small, Rectangle.Round(new RectangleF(box.X, box.Bottom, box.Width, 36 * scale)), look.Plain ? look.Text : Color.FromArgb(0xE6, 0xCF, 0xAE),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
    }

    void Draw(Graphics g, Key key, RectangleF place, Font letters, Font words)
    {
        bool isMarked = marked.Contains(key.Code), isDown = down.Contains(key.Code);
        float gap = 1.5f * scale, depth = 3 * scale, sunk = isDown ? 2 * scale : 0, round = 4.5f * scale;
        var all = RectangleF.Inflate(place, -gap, -gap);
        var face = new RectangleF(all.X, all.Y + sunk, all.Width, all.Height - depth);
        Color text;
        if (look.Plain)
        {
            text = isMarked ? look.OnAccent : look.Text;
            if (isMarked) Look.Fill(g, face, round, look.Accent);
            Look.Draw(g, face, round, look.Text, scale);
        }
        else
        {
            static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
            text = isMarked ? C(0x4A2E21) : Color.FromArgb(0xF6, 0xE7, 0xD0);
            var (top, bottom, side) = isMarked ? (C(0xFFC078), C(0xF5A04E), C(0xB0601C)) : isDown ? (C(0x8A6350), C(0x7D5745), C(0x24150E)) : (C(0x6B4838), C(0x5C3C2E), C(0x24150E));
            Look.Fill(g, new RectangleF(all.X, all.Y + sunk, all.Width, all.Height - sunk), round, side);
            using var path = Look.Round(face, round);
            using var brush = new LinearGradientBrush(RectangleF.Inflate(face, 1, 1), top, bottom, LinearGradientMode.Vertical);
            g.FillPath(brush, path);
        }
        var inside = Rectangle.Round(RectangleF.Inflate(face, -4 * scale, -2 * scale));
        const TextFormatFlags flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoClipping;
        bool isLetter = key.Hebrew.Length > 0;
        TextRenderer.DrawText(g, key.Latin, key.Latin.Length > 1 ? words : letters, inside, text, flat | (isLetter ? 0 : TextFormatFlags.VerticalCenter | (key.Width == 1 ? TextFormatFlags.HorizontalCenter : 0)));
        if (isLetter) TextRenderer.DrawText(g, key.Hebrew, letters, inside, text, flat | TextFormatFlags.Right | TextFormatFlags.Bottom);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, string l);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int what);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int what, int value);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int action, int size, ref bool value, int save);
}
