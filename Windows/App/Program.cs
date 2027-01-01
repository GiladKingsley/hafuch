using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Hafuch;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using EventWaitHandle show = new(false, EventResetMode.AutoReset, @"Local\Hafuch.Show"), leave = new(false, EventResetMode.AutoReset, @"Local\Hafuch.Leave");
        using var only = new Mutex(false, @"Local\Hafuch");
        using var here = new EventWaitHandle(false, EventResetMode.ManualReset, @"Local\Hafuch." + Application.ExecutablePath.ToUpperInvariant().GetHashCode(), out bool isOnlyHere);
        if (!Take(only, 0))
        {
            // Opening it again is a way in when the icon is hidden away, so the one already running shows its settings.
            // But if that one is another file, this is likely a newer version, and takes its place.
            if (isOnlyHere) leave.Set();
            if (!isOnlyHere || !Take(only, 3000)) { AllowSetForegroundWindow(-1); show.Set(); return; }
        }

        Look.AllowDarkMenus();
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        var (english, hebrew) = (Installed.All(Lang.En), Installed.All(Lang.He));
        if (english.Count == 0 || hebrew.Count == 0)
        {
            MessageBox.Show("Add both in Settings › Time & language › Language & region, then open Hafuch again.", "Hafuch needs an English and a Hebrew keyboard",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var settings = new Settings(Settings.DefaultPath);
        using var app = new App(english[0], hebrew[0], LoadModel(), settings, new Desktop());
        // Whatever it was, a window about it in the middle of someone's typing would be worse. Start afresh.
        Application.ThreadException += (_, _) => app.Forget();
        using var tray = new Tray(app, settings);
        var shown = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => tray.ShowSettingsFromAnywhere(), null, -1, executeOnlyOnce: false);
        var left = ThreadPool.RegisterWaitForSingleObject(leave, (_, _) => tray.QuitFromAnywhere(), null, -1, executeOnlyOnce: true);
        Login.Refresh();
        // With Sticky Keys, tapping Shift is not for us.
        if (settings.IsNew) { if (StickyKeys.On) settings.Own = Combination.Parse("F8"); else settings.Save(); }
        if (!args.Contains(Login.Quietly)) tray.ShowSettings();
        Application.Run();
        shown.Unregister(null);
        left.Unregister(null);
    }

    /// Whoever had it may have ended without giving it back.
    static bool Take(Mutex only, int within) { try { return only.WaitOne(within); } catch (AbandonedMutexException) { return true; } }

    static Model LoadModel()
    {
        using var file = Resource("model.bin");
        var data = new MemoryStream();
        file.CopyTo(data);
        return new Model(data.ToArray());
    }

    public static Stream Resource(string name) => typeof(Program).Assembly.GetManifestResourceStream(name)!;

    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);
}
