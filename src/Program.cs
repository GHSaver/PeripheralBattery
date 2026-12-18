using System;
using System.Threading;
using System.Windows.Forms;

namespace PeripheralBattery
{
    internal static class Program
    {
        private const string MutexName = "Local\\PeripheralBatteryMonitor_6F1C9A";
        private const string ShowEventName = "Local\\PeripheralBatteryShow_6F1C9A";

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // 已有实例在运行：通知它显示面板
                    try
                    {
                        using (EventWaitHandle existing = EventWaitHandle.OpenExisting(ShowEventName))
                            existing.Set();
                    }
                    catch { }
                    return;
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    AppLog.Write("UI exception: " + e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    AppLog.Write("Unhandled: " + e.ExceptionObject);
                };

                AppSettings settings = SettingsStore.Load();
                using (EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName))
                using (AppController controller = new AppController(settings, showEvent))
                {
                    Application.Run();
                }
            }
        }
    }
}
