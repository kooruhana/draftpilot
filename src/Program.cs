using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyTitle("DraftPilot")]
[assembly: System.Reflection.AssemblyProduct("DraftPilot")]
[assembly: System.Reflection.AssemblyVersion("0.5.0.0")]

namespace DraftPilot
{
    internal static class Program
    {
        private const string ShowEventName = @"Local\PickDesk.ShowWindow.62e5ed38";
        private const string InstanceName = @"Local\PickDesk.Instance.62e5ed38";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [STAThread]
        private static void Main()
        {
            bool first;
            using (var instance = new Mutex(true, InstanceName, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
            {
                if (!first)
                {
                    show.Set();
                    return;
                }

                SetProcessDpiAwarenessContext(new IntPtr(-4));
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                // Existing installations keep their pool and cache in the original directory.
                var legacy = Path.Combine(localAppData, "PickDesk");
                var storage = new LocalData(Directory.Exists(legacy) ? legacy : Path.Combine(localAppData, "DraftPilot"));
                using (var window = new PickWindow(storage))
                {
                    var handle = window.Handle;
                    var registration = ThreadPool.RegisterWaitForSingleObject(show, (state, timedOut) =>
                    {
                        try { window.BeginInvoke((Action)window.ShowForSearch); }
                        catch (InvalidOperationException) { }
                    }, null, Timeout.Infinite, false);
                    try { Application.Run(window); }
                    finally { registration.Unregister(null); }
                }
            }
        }
    }
}
