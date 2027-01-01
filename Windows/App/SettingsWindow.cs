using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Hafuch;

/// <summary>The settings window. Laid out in code, for the screen it is on, and again when it moves to one with another resolution.</summary>
sealed class SettingsWindow : Form
{
    readonly App app;
    readonly Settings settings;
    readonly TextBox sample = new() { Multiline = true, AcceptsReturn = true };
    float scale = 1;
    /// Waiting for the keys of a new shortcut.
    bool picking;

    public SettingsWindow(App app, Settings settings)
    {
        (this.app, this.settings) = (app, settings);
        Text = "Hafuch";
        Icon = new Icon(Program.Resource("hafuch.ico"), SystemInformation.IconSize);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = SystemColors.Window;
        ForeColor = SystemColors.WindowText;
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
        Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 3);
        settings.Changed += Rebuild;
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); sample.Focus(); }

    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); if (picking) Picked(null); }

    protected override void OnFormClosed(FormClosedEventArgs e) { app.Pick(null); settings.Changed -= Rebuild; base.OnFormClosed(e); }

    /// The choice that changed is still being dealt with by its own control, so not at once.
    void Rebuild() { if (IsHandleCreated) BeginInvoke(new Action(Build)); }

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
        string? focused = ActiveControl?.Name;
        SuspendLayout();
        Controls.Remove(sample);
        foreach (var old in Controls.Cast<Control>().ToList()) old.Dispose();
        var before = Font;
        Font = new Font("Segoe UI", S(14), GraphicsUnit.Pixel);
        if (before.Unit == GraphicsUnit.Pixel) before.Dispose();

        const int width = 440, edge = 24, inner = width - 2 * edge;
        float y = 22;
        T Place<T>(T control, float x, float top, float w, float h) where T : Control
        {
            // Labels keep a little room at their left that nothing else does.
            control.SetBounds(S(control is Label and not LinkLabel ? x - 3 : x), S(top), S(w), S(h));
            Controls.Add(control);
            return control;
        }
        Label Small(string text, float x, float top, float w)
        {
            var label = new Label { Text = text, ForeColor = SystemColors.GrayText, Font = new Font("Segoe UI", S(12), GraphicsUnit.Pixel), UseMnemonic = false };
            int height = TextRenderer.MeasureText(text, label.Font, new Size(S(w), 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            return Place(label, x, top, w, height / scale + 2);
        }

        Place(new Label { Text = "F&lip what I just typed", TextAlign = ContentAlignment.MiddleLeft }, edge, y, 180, 28);
        if (picking)
        {
            Place(new TextBox { Name = "shortcut", ReadOnly = true, Text = "Press the keys…", BackColor = SystemColors.Window }, edge + 190, y, inner - 190, 28);
            y += 34;
            y += Small("An F key, or a letter or digit with Ctrl, Alt or Win. Esc keeps the shortcut you have.", edge, y, inner).Height / scale + 12;
        }
        else
        {
            var shortcut = Place(new ComboBox { Name = "shortcut", DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.System }, edge + 190, y, inner - 190, 28);
            foreach (var tap in Triggers.Taps) shortcut.Items.Add(tap.Title());
            if (settings.Own is { } own) shortcut.Items.Add(own.ToString());
            shortcut.Items.Add("Other keys…");
            shortcut.SelectedIndex = settings.Own != null ? Triggers.Taps.Length : Array.IndexOf(Triggers.Taps, settings.Trigger);
            shortcut.SelectedIndexChanged += (_, _) =>
            {
                if (shortcut.SelectedIndex < Triggers.Taps.Length) settings.Trigger = Triggers.Taps[shortcut.SelectedIndex];
                else if (shortcut.SelectedIndex == shortcut.Items.Count - 1) Pick();
            };
            y += 34;
            if (settings.Own == null && StickyKeys.On)
                y += Small("Sticky Keys is on, so tapping Shift or Ctrl is for Windows. Choose “Other keys…” and press one, such as F8.", edge, y, inner).Height / scale;
            y += 10;
        }

        var automatic = Place(new CheckBox { Name = "automatic", Text = "&Fix as I type", Checked = settings.Automatic, FlatStyle = FlatStyle.System }, edge, y, inner, 24);
        automatic.CheckedChanged += (_, _) => settings.Automatic = automatic.Checked;
        y += 25;
        string gesture = settings.Gesture;
        y += Small($"Flips words by itself when it is sure. To take a fix back, {gesture} or {(settings.Own == null ? "press " : "")}Ctrl+Z.", edge + 18, y, inner - 18).Height / scale + 8;
        if (settings.Automatic) Exceptions(Place, Small, edge + 18, inner - 18, ref y);
        y += 10;

        Place(new Label { Text = "&Try it", TextAlign = ContentAlignment.MiddleLeft }, edge, y, 60, 22);
        y += Small("Type in the wrong language" + (settings.Automatic ? "." : $", then {gesture}."), edge + 62, y + 3, inner - 62).Height / scale + 8;
        sample.Name = "sample";
        sample.Font = new Font("Segoe UI", S(18), GraphicsUnit.Pixel);
        Place(sample, edge, y, inner, 82);
        y += 98;

        var login = Place(new CheckBox { Name = "login", Text = "&Start with Windows", Checked = Login.Enabled, FlatStyle = FlatStyle.System }, edge, y, inner, 24);
        login.CheckedChanged += (_, _) => Login.Enabled = login.Checked;
        y += 40;

        Small("Hafuch " + Application.ProductVersion, edge, y, 200);
        var link = Place(new LinkLabel { Name = "link", Text = "GitHub", TextAlign = ContentAlignment.TopRight, Font = new Font("Segoe UI", S(12), GraphicsUnit.Pixel), LinkColor = SystemColors.HotTrack }, width - edge - 80, y, 80, 20);
        link.LinkClicked += (_, _) => Process.Start("https://github.com/GiladKingsley/hafuch");
        y += 34;

        ClientSize = new Size(S(width), S(y));
        ResumeLayout();
        if (focused != null) Controls[focused]?.Focus();
    }

    void Exceptions(Func<Control, float, float, float, float, Control> place, Func<string, float, float, float, Label> small, float x, float width, ref float y)
    {
        y += small("Not in terminals, code editors and remote desktops" + (settings.QuietApps.Count > 0 ? ", or in:" : "."), x, y, width).Height / scale + 4;
        var apps = settings.QuietApps;
        if (apps.Count > 0)
        {
            var images = new ImageList { ImageSize = new Size(S(20), S(20)), ColorDepth = ColorDepth.Depth32Bit };
            var list = (ListView)place(new ListView
            {
                Name = "apps", View = View.Details, HeaderStyle = ColumnHeaderStyle.None, SmallImageList = images, MultiSelect = true, FullRowSelect = true, BorderStyle = BorderStyle.FixedSingle,
            }, x, y, width, Math.Min(apps.Count, 5) * 24 + 6);
            list.Columns.Add("", list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
            foreach (var app in apps)
            {
                bool found = app.Path != null && File.Exists(app.Path);
                if (found && System.Drawing.Icon.ExtractAssociatedIcon(app.Path) is { } image) images.Images.Add(app.Id, image);
                list.Items.Add(new ListViewItem(found ? Target.NameOf(app.Path!) : app.Id, app.Id) { Tag = app });
            }
            void Remove() { foreach (var app in list.SelectedItems.Cast<ListViewItem>().Select(i => (Target)i.Tag).ToList()) settings.SetQuiet(app, false); }
            list.KeyDown += (_, e) => { if (e.KeyCode == Keys.Delete) Remove(); };
            y += list.Height / scale + 6;
            var remove = place(new Button { Name = "remove", Text = "&Remove", FlatStyle = FlatStyle.System, Enabled = false }, x + 132, y, 90, 28);
            remove.Click += (_, _) => Remove();
            list.SelectedIndexChanged += (_, _) => remove.Enabled = list.SelectedItems.Count > 0;
        }
        var add = place(new Button { Name = "add", Text = "&Add a program…", FlatStyle = FlatStyle.System }, x, y, 126, 28);
        add.Click += (_, _) => OpenPrograms().Show(add, new Point(0, add.Height));
        y += 36;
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
}
