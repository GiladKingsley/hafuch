using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace Hafuch;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Opening it again is a way in when the icon is hidden away, so the one already running shows its settings.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Hafuch.Show");
        using var only = new Mutex(true, @"Local\Hafuch", out bool first);
        if (!first) { AllowSetForegroundWindow(-1); show.Set(); return; }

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
        Login.Refresh();
        // The first time, there should be something to see.
        if (settings.IsNew)
        {
            // Then tapping Shift is not for us.
            if (StickyKeys.On) settings.Own = Combination.Parse("F8"); else settings.Save();
            tray.ShowSettings();
        }
        Application.Run();
        shown.Unregister(null);
    }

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
