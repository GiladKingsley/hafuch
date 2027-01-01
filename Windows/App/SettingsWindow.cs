using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Hafuch;

/// <summary>The settings window. Laid out in code, for the screen it is on, and again when that or anything in it changes.</summary>
sealed class SettingsWindow : Form
{
    readonly App app;
    readonly Settings settings;
    readonly Board board = new();
    Look look = new();
    float scale = 1;
    /// Waiting for the keys of a new shortcut.
    bool picking;
    /// The user has seen it work here.
    bool worked;

    public SettingsWindow(App app, Settings settings)
    {
        (this.app, this.settings) = (app, settings);
        Text = "Hafuch";
        Icon = new Icon(Program.Resource("hafuch.ico"), SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape || e.Control && e.KeyCode == Keys.W) Close(); };
        // Near the middle of the screen the user is on.
        Location = System.Windows.Forms.Screen.FromPoint(Cursor.Position).WorkingArea.Location;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        scale = GetDpiForWindow(Handle) / 96f;
        Build();
        var area = System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea;
        Location = new Point(area.Left + (area.Width - Width) / 2, Math.Max(area.Top, area.Top + (area.Height - Height) / 3));
        settings.Changed += Rebuild;
        app.Fixed += OnFixed;
        SystemEvents.UserPreferenceChanged += OnPreferences;
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); board.Sample.Focus(); board.Show(settings.Automatic); }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); board.LetGo(); if (picking) Picked(null); }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        app.Pick(null);
        settings.Changed -= Rebuild;
        app.Fixed -= OnFixed;
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        base.OnFormClosed(e);
    }

    /// Light, dark and the user's own colors.
    void OnPreferences(object sender, UserPreferenceChangedEventArgs e) { if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color) Rebuild(); }

    /// The choice that changed is still being dealt with by its own control, so not at once.
    void Rebuild() { if (IsHandleCreated) BeginInvoke(new Action(Build)); }

    void OnFixed(bool asked)
    {
        if (ActiveForm != this || !board.Sample.Focused) return;
        // The last of the user's own keys reaches no window, this one included.
        if (asked && settings.Own != null) board.Tap();
        worked = true;
        SayHint();
    }

    void SayHint() => board.Hint = picking ? "An F key, or Ctrl, Alt or Win with a letter or digit. Esc cancels."
        : worked ? "That's it. It works the same in your other programs."
        : settings.Automatic ? "Type a few words in the wrong language" : $"Type in the wrong language, then {settings.Gesture}";

    /// The keys in the picture follow the real ones.
    protected override bool ProcessKeyPreview(ref Message m)
    {
        const int down = 0x100, up = 0x101, altDown = 0x104, altUp = 0x105;
        if (m.Msg is down or up or altDown or altUp && (int)((long)m.LParam >> 16) is var where) board.Press(where & 0x1FF, m.Msg is down or altDown);
        return base.ProcessKeyPreview(ref m);
    }

    void Pick() { picking = true; app.Pick(Picked); Rebuild(); }

    void Picked(Combination? keys)
    {
        app.Pick(null);
        picking = false;
        if (keys != null) settings.Own = keys;
        Rebuild();
    }

    int S(float size) => (int)Math.Round(size * scale);

    void Build()
    {
        if (IsDisposed) return;
        const int width = 480, edge = 24, inner = width - 2 * edge;
        string? focused = ActiveControl?.Name;
        SendMessage(Handle, 0xB, IntPtr.Zero, IntPtr.Zero);
        SuspendLayout();
        look = new Look();
        look.Dress(this);
        (BackColor, ForeColor) = (look.Back, look.Text);
        foreach (var old in Controls.Cast<Control>().Where(c => c != board).ToList()) old.Dispose();
        Font = Look.Letters(14 * scale);
        if (!Controls.Contains(board)) Controls.Add(board);
        board.Location = Point.Empty;
        board.Arrange(settings, look, scale, S(width));
        SayHint();

        float y = board.Height / scale + 18;
        T Place<T>(T control, float x, float w, float h) where T : Control
        {
            control.SetBounds(S(x), S(y), S(w), S(h));
            Controls.Add(control);
            return control;
        }
        void Small(string text, float w)
        {
            text = text.Replace("e-t", "e\u2011t");  // Keeps “double-tap” on one line.
            var label = new Label { Text = text, ForeColor = look.Quiet, Font = Look.Letters(12.5f * scale), UseMnemonic = false, Padding = Padding.Empty };
            // Labels keep a little room at their left that nothing else does.
            Place(label, edge - 3, w, TextRenderer.MeasureText(text, label.Font, new Size(S(w), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height / scale + 2);
            y += label.Height / scale;
        }
        void Line() { y += 12; Place(new Panel { BackColor = look.Line }, edge, inner, 1).Height = Math.Max(1, S(1)); y += 11; }
        void Row(string name, string text, bool on, Action<bool> set)
        {
            var row = Place(new Switch(look, scale) { Name = name, Text = text, Checked = on }, edge, inner, 28);
            row.CheckedChanged += (_, _) => set(row.Checked);
            y += 28;
        }

        // ---- The shortcut
        string now = picking ? "Press the keys…" : settings.Own?.ToString() ?? settings.Trigger.Title();
        var choice = new Pill(look, scale, Pill.Mark.Opens) { Name = "shortcut", Text = now, AccessibleName = "Flipping shortcut: " + now, UseMnemonic = false };
        float wide = Math.Max(160, choice.Wanted / scale + 2);
        Place(new Label { Text = "F&lipping shortcut", TextAlign = ContentAlignment.MiddleLeft }, edge - 3, inner - wide, 32);
        Place(choice, width - edge - wide, wide, 32);
        choice.Click += (_, _) => { if (picking) Picked(null); else Shortcuts().Show(choice, new Point(0, choice.Height)); };
        y += 32;
        if (settings.Own == null && StickyKeys.On && !picking) { y += 4; Small("Sticky Keys is on, so tapping Shift or Ctrl is for Windows. Choose “Other keys…” and press one, such as F8.", inner); }
        Line();

        // ---- Fixing as the user types
        Row("automatic", "&Fix as I type", settings.Automatic, on => settings.Automatic = on);
        Small($"Flips words by itself when it is sure. To take a fix back, {settings.Gesture} or {(settings.Own == null ? "press " : "")}Ctrl+Z.", inner - 60);
        if (settings.Automatic)
        {
            y += 10;
            Small("It leaves terminals, code editors and remote desktops alone" + (settings.QuietApps.Count > 0 ? ", and:" : "."), inner);
            y += 6;
            Exceptions(Place, edge, inner, ref y);
        }
        Line();

        // ---- The PC
        Row("login", "&Start with Windows", Login.Enabled, on => Login.Enabled = on);
        Line();

        // ---- The rest
        y -= 2;
        Small("Hafuch keeps running by the clock when you close this window.", inner);
        y += 6;
        float x = edge;
        void Link(string name, string text, Action go)
        {
            var link = new LinkLabel { Name = name, Text = text, Font = Look.Letters(12.5f * scale), LinkColor = look.Accent, ActiveLinkColor = look.Text, LinkBehavior = LinkBehavior.HoverUnderline, AutoSize = true, Location = new Point(S(x) - S(3), S(y)) };
            link.LinkClicked += (_, _) => go();
            Controls.Add(link);
            x += link.Width / scale + 14;
        }
        Link("quit", "Quit Hafuch", Application.Exit);
        Link("link", "GitHub", () => Process.Start("https://github.com/GiladKingsley/hafuch"));
        var version = new Label { Text = "Version " + Application.ProductVersion, ForeColor = look.Quiet, Font = Look.Letters(12.5f * scale), TextAlign = ContentAlignment.TopRight };
        Place(version, width - edge - 150, 150 + 3, 20);
        y += 34;

        // On a low screen the rest is a scroll away.
        int most = System.Windows.Forms.Screen.FromHandle(Handle).WorkingArea.Height - (Height - ClientSize.Height);
        AutoScroll = S(y) > most;
        ClientSize = new Size(S(width) + (AutoScroll ? SystemInformation.VerticalScrollBarWidth : 0), Math.Min(S(y), most));
        ResumeLayout();
        SendMessage(Handle, 0xB, (IntPtr)1, IntPtr.Zero);
        Refresh();
        if (focused != null) Controls[focused]?.Focus();
    }

    ContextMenu Shortcuts()
    {
        var menu = new ContextMenu();
        foreach (var tap in Triggers.Taps) menu.MenuItems.Add(new MenuItem(tap.Title(), (_, _) => settings.Trigger = tap) { RadioCheck = true, Checked = settings.Trigger == tap });
        if (settings.Own is { } own) menu.MenuItems.Add(new MenuItem(own.ToString()) { RadioCheck = true, Checked = true });
        menu.MenuItems.Add("-");
        menu.MenuItems.Add("&Other keys…", (_, _) => Pick());
        return menu;
    }

    void Exceptions(Func<Control, float, float, float, Control> place, float left, float width, ref float y)
    {
        float x = left;
        foreach (var app in settings.QuietApps.Select(a => (Target?)a).Append(null))
        {
            bool found = app?.Path != null && File.Exists(app.Path);
            var pill = new Pill(look, scale, app == null ? Pill.Mark.None : Pill.Mark.Removes)
            {
                Name = app?.Id ?? "add", Text = app == null ? "&Add a program…" : found ? Target.NameOf(app.Path!) : app.Id, UseMnemonic = app == null, Font = Look.Letters(13 * scale),
            };
            if (found && System.Drawing.Icon.ExtractAssociatedIcon(app!.Path) is { } image) pill.Image = image.ToBitmap();
            if (app != null) { pill.AccessibleName = "Remove " + pill.Text; pill.Click += (_, _) => settings.SetQuiet(app, false); }
            else pill.Click += (_, _) => OpenPrograms().Show(pill, new Point(0, pill.Height));
            float wanted = Math.Min(pill.Wanted / scale + 2, width);
            if (x > left && x + wanted > left + width) { x = left; y += 36; }
            place(pill, x, wanted, 30);
            x += wanted + 6;
        }
        y += 32;
    }

    /// The programs with a window open now, as the one the user has in mind is likely among them.
    ContextMenu OpenPrograms()
    {
        var menu = new ContextMenu();
        var open = new SortedDictionary<string, Target>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var process in Process.GetProcesses())
            using (process)
                if (process.MainWindowHandle is var window && window != IntPtr.Zero && Desktop.TargetOf(window) is { Path: { } path } app && !settings.IsQuiet(app) && path != Application.ExecutablePath)
                    open[Target.NameOf(path)] = app;
        foreach (var app in open) menu.MenuItems.Add(app.Key.Replace("&", "&&"), (_, _) => settings.SetQuiet(app.Value, true));
        if (open.Count > 0) menu.MenuItems.Add("-");
        menu.MenuItems.Add("Another…", (_, _) =>
        {
            using var dialog = new OpenFileDialog { Filter = "Programs|*.exe", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) };
            if (dialog.ShowDialog(this) == DialogResult.OK) settings.SetQuiet(Target.At(dialog.FileName), true);
        });
        return menu;
    }

    protected override void WndProc(ref Message m)
    {
        const int resolutionChanged = 0x2E0;
        base.WndProc(ref m);
        if (m.Msg != resolutionChanged) return;
        scale = ((int)(long)m.WParam & 0xFFFF) / 96f;
        Build();
    }

    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr w, IntPtr l);
}
