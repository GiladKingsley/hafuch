using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Hafuch;

/// <summary>What the user has chosen, kept in a small text file. With no path, nothing is kept.</summary>
public sealed class Settings
{
    readonly string? path;
    Trigger trigger;
    volatile Combination? own;
    bool automatic;
    /// Programs switched on or off by hand; the rest follow `CodeApps`. With the path of each, when we know it.
    readonly SortedDictionary<string, (bool Quiet, string? Path)> choices = new(StringComparer.Ordinal);

    /// True until something has been saved.
    public readonly bool IsNew;
    public event Action? Changed;

    public Settings(string? path)
    {
        this.path = path;
        IsNew = path == null || !File.Exists(path);
        if (IsNew) return;
        foreach (string line in File.ReadAllLines(path!))
        {
            string[] parts = line.Split(['='], 2);
            if (parts.Length < 2) continue;
            if (parts[0] == "shortcut")
            {
                own = Combination.Parse(parts[1]);
                trigger = own != null ? Trigger.Own : Triggers.Taps.FirstOrDefault(t => t.ToString() == parts[1]);
            }
            else if (parts[0] == "fix-as-i-type") automatic = parts[1] == "yes";
            else if (parts[0] is "quiet" or "not-quiet" && parts[1].Split(['|'], 2) is var app) choices[app[0]] = (parts[0] == "quiet", app.Length > 1 ? app[1] : null);
        }
    }

    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hafuch", "settings.txt");

    public void Save()
    {
        Changed?.Invoke();
        if (path == null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllLines(path, new[] { "shortcut=" + (own?.ToString() ?? trigger.ToString()), "fix-as-i-type=" + (automatic ? "yes" : "no") }
                .Concat(choices.Select(c => (c.Value.Quiet ? "quiet=" : "not-quiet=") + c.Key + (c.Value.Path == null ? "" : "|" + c.Value.Path))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// One of the taps, or `Own` while there are keys in `Own`.
    public Trigger Trigger { get => trigger; set { if (trigger != value) { (trigger, own) = (value, null); Save(); } } }

    /// The keys the user picked, if they did. Also read on the listening thread.
    public Combination? Own { get => own; set { if (own != value) { (trigger, own) = (value == null ? default : Trigger.Own, value); Save(); } } }

    /// The shortcut, as it reads in the middle of a sentence.
    public string Gesture => own != null ? "press " + own : char.ToLowerInvariant(trigger.Title()[0]) + trigger.Title().Substring(1);

    /// Fix text without being asked.
    public bool Automatic { get => automatic; set { if (automatic != value) { automatic = value; Save(); } } }

    static readonly HashSet<string> Terminals =
        ["windowsterminal", "conhost", "cmd", "powershell", "pwsh", "mintty", "alacritty", "wezterm-gui", "kitty", "hyper", "tabby", "warp", "putty"];

    /// Where commands and code are written, which is where a guess is likeliest to be wrong and hardest to notice.
    /// Also windows onto other computers, which do their own typing, and search bars whose suggestions get in the way of backspaces.
    static readonly HashSet<string> CodeApps =
    [
        .. Terminals, "powershell_ise",
        "code", "code - insiders", "vscodium", "cursor", "windsurf", "antigravity", "zed", "devenv", "sublime_text", "notepad++", "vim", "gvim", "nvim-qt", "emacs", "runemacs",
        "idea64", "pycharm64", "webstorm64", "phpstorm64", "clion64", "goland64", "rider64", "rubymine64", "rustrover64", "datagrip64", "dataspell64", "studio64",
        "mstsc", "msrdc", "vmconnect", "vmware", "vmplayer", "vmware-view", "virtualboxvm", "teamviewer", "anydesk", "rustdesk", "parsecd",
        "searchhost", "powertoys.powerlauncher",
    ];

    /// What a terminal shows before the caret is mostly its own, like the prompt, and no backspace deletes it.
    public static bool IsTerminal(Target? app) => app != null && Terminals.Contains(app.Id);

    /// Whether to wait to be asked in this program.
    public bool IsQuiet(Target? app) => app != null && IsQuiet(app.Id);
    bool IsQuiet(string id) => choices.TryGetValue(id, out var choice) ? choice.Quiet : CodeApps.Contains(id);

    public void SetQuiet(Target app, bool quiet)
    {
        choices[app.Id] = (quiet, app.Path ?? (choices.TryGetValue(app.Id, out var before) ? before.Path : null));
        Save();
    }

    /// Those added by hand. The ones above are many, mostly not on this PC, and nobody needs to see them to know them.
    public IReadOnlyList<Target> QuietApps => choices.Where(c => c.Value.Quiet).Select(c => new Target(c.Key, c.Value.Path)).ToList();
}

/// <summary>Starting with Windows.</summary>
public static class Login
{
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run", Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", Name = "Hafuch";
    /// Opening Hafuch shows its window, which nobody wants each time the PC starts.
    public const string Quietly = "/quiet";
    static string Command => "\"" + System.Windows.Forms.Application.ExecutablePath + "\" " + Quietly;

    public static bool Enabled
    {
        get
        {
            using var run = Registry.CurrentUser.OpenSubKey(Run);
            if (run?.GetValue(Name) == null) return false;
            // Task Manager switches programs off here, and leaves the rest in place.
            using var approved = Registry.CurrentUser.OpenSubKey(Approved);
            return approved?.GetValue(Name) is not byte[] { Length: > 0 } state || state[0] % 2 == 0;
        }
        set
        {
            using var run = Registry.CurrentUser.CreateSubKey(Run);
            using var approved = Registry.CurrentUser.OpenSubKey(Approved, writable: true);
            approved?.DeleteValue(Name, throwOnMissingValue: false);
            if (value) run.SetValue(Name, Command); else run.DeleteValue(Name, throwOnMissingValue: false);
        }
    }

    /// The program may have been moved since.
    public static void Refresh()
    {
        using var run = Registry.CurrentUser.OpenSubKey(Run, writable: true);
        if (run?.GetValue(Name) is string command && command != Command) run.SetValue(Name, Command);
    }
}
