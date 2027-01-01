using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Hafuch;

/// <summary>The icon by the clock and its menu, and what has to keep going behind them.</summary>
sealed class Tray : IDisposable
{
    delegate void WindowEvent(IntPtr hook, uint kind, IntPtr window, int item, int child, uint thread, uint time);

    readonly App app;
    readonly Settings settings;
    readonly Listener listener;
    readonly SynchronizationContext own = SynchronizationContext.Current;
    readonly NotifyIcon icon = new() { Text = "Hafuch", Visible = false };
    readonly System.Windows.Forms.Timer hearing = new() { Interval = 5000, Enabled = true };
    // Kept here, as Windows calls it for as long as we listen.
    readonly WindowEvent onWindow;
    readonly IntPtr[] hooks;
    SettingsWindow? window;
    /// The program the user was in before they came to our icon.
    Target? front;

    public Tray(App app, Settings settings)
    {
        (this.app, this.settings, onWindow) = (app, settings, OnWindow);
        listener = new Listener(app.Hear, app.HearClick);
        hearing.Tick += (_, _) => listener.CheckHearing();
        const uint foreground = 3, focus = 0x8005;
        hooks = [SetWinEventHook(foreground, foreground, IntPtr.Zero, onWindow, 0, 0, 0), SetWinEventHook(focus, focus, IntPtr.Zero, onWindow, 0, 0, 0)];

        SystemEvents.UserPreferenceChanged += OnPreferences;
        settings.Changed += OfferStickyKeys;
        OfferStickyKeys();
        SetIcon();
        icon.ContextMenu = new ContextMenu();
        icon.ContextMenu.Popup += (_, _) => Fill(icon.ContextMenu);
        // Windows shows no menu that is empty when it is asked for.
        Fill(icon.ContextMenu);
        icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowSettings(); };
        icon.Visible = true;
    }

    void OfferStickyKeys() => StickyKeys.Offer(settings.Trigger != Trigger.DoubleShift);

    void OnWindow(IntPtr hook, uint kind, IntPtr target, int item, int child, uint thread, uint time)
    {
        if (kind != 3) { app.FocusChanged(); return; }
        app.Forget();
        if (Desktop.ClassOf(target) is "Shell_TrayWnd" or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" or "XamlExplorerHostIslandWindow") return;
        if (Desktop.TargetOf(target) is { Path: var path } other && path != Application.ExecutablePath) front = other;
    }

    void Fill(ContextMenu menu)
    {
        menu.MenuItems.Clear();
        menu.MenuItems.Add(new MenuItem("&Fix as I Type", (_, _) => settings.Automatic ^= true) { Checked = settings.Automatic });
        if (settings.Automatic && front is { } target)
        {
            string name = target.Path == null ? "the console" : Target.NameOf(target.Path);
            menu.MenuItems.Add(new MenuItem("&Except in " + name.Replace("&", "&&"), (_, _) => settings.SetQuiet(target, !settings.IsQuiet(target))) { Checked = settings.IsQuiet(target) });
        }
        menu.MenuItems.Add("-");
        menu.MenuItems.Add(new MenuItem("&Settings…", (_, _) => ShowSettings()) { DefaultItem = true });
        menu.MenuItems.Add(new MenuItem("&Quit Hafuch", (_, _) => Application.Exit()));
    }

    public void ShowSettingsFromAnywhere() => own.Post(_ => ShowSettings(), null);
    public void QuitFromAnywhere() => own.Post(_ => Application.Exit(), null);

    public void ShowSettings()
    {
        if (window == null)
        {
            window = new SettingsWindow(app, settings);
            window.FormClosed += (_, _) => window = null;
            window.Show();
        }
        if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
        window.Activate();
    }

    // ---- The icon

    /// Dark and light mode come as one of these, with no name of their own.
    void OnPreferences(object sender, UserPreferenceChangedEventArgs e) { if (e.Category == UserPreferenceCategory.General) own.Post(_ => SetIcon(), null); }

    void SetIcon()
    {
        using var theme = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = theme?.GetValue("SystemUsesLightTheme") is 1;
        using var file = Program.Resource(light ? "tray-for-light-taskbar.ico" : "tray-for-dark-taskbar.ico");
        var before = icon.Icon;
        icon.Icon = new Icon(file, SystemInformation.SmallIconSize);
        before?.Dispose();
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnPreferences;
        settings.Changed -= OfferStickyKeys;
        StickyKeys.Offer(true);
        foreach (var hook in hooks) UnhookWinEvent(hook);
        hearing.Dispose();
        listener.Dispose();
        // Otherwise the icon stays until the mouse passes over it.
        icon.Visible = false;
        icon.Dispose();
    }

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint from, uint to, IntPtr module, WindowEvent handler, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
}
