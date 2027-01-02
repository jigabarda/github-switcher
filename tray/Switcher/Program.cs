using System;
using System.Threading;
using System.Windows;

namespace Switcher
{
    internal static class Program
    {
        private const string Id = @"Local\GitHubAccountSwitcher";

        [STAThread]
        private static void Main()
        {
            using var open = new EventWaitHandle(false, EventResetMode.AutoReset, Id + ".Open");
            using var single = new Mutex(true, Id, out var first);
            if (!first)
            {
                open.Set(); // Already running, so show its menu instead.
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            using var tray = new TrayApp();
            var wait = ThreadPool.RegisterWaitForSingleObject(open,
                (_, _) => app.Dispatcher.BeginInvoke(new Action(tray.Open)), null, Timeout.Infinite, executeOnlyOnce: false);
            app.Startup += (_, _) => tray.Start();
            app.Run();
            wait.Unregister(null);
        }
    }
}
