using System;
using System.Threading;
using System.Windows;

namespace StickyTodo
{
    public class App : Application
    {
        private const string MutexName = "StickyTodo_SingleInstance_Mutex_v1";
        private const string ShowEventName = "StickyTodo_ShowWindow_Event_v1";

        [STAThread]
        public static void Main(string[] args)
        {
            bool createdNew;
            using (var mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (var existingEvent = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            existingEvent.Set();
                        }
                    }
                    catch
                    {
                        // Ignore if existing instance is currently exiting.
                    }
                    return;
                }

                using (var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                {
                    var app = new App
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown
                    };

                    var window = new MainWindow();
                    app.MainWindow = window;

                    var listenerThread = new Thread(() =>
                    {
                        while (!app.Dispatcher.HasShutdownStarted)
                        {
                            if (showEvent.WaitOne())
                            {
                                if (app.Dispatcher.HasShutdownStarted) break;
                                app.Dispatcher.BeginInvoke(new Action(() => window.ShowFromTray()));
                            }
                        }
                    })
                    {
                        IsBackground = true
                    };
                    listenerThread.Start();

                    app.SessionEnding += (s, e) => window.ExitApplication();
                    app.Exit += (s, e) =>
                    {
                        try { showEvent.Set(); } catch { }
                    };

                    bool startSilent = args != null && Array.Exists(args, a =>
                        string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));

                    if (!startSilent)
                    {
                        window.Show();
                    }

                    app.Run();
                }

                GC.KeepAlive(mutex);
            }
        }
    }
}
