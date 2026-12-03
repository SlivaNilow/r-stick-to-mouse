using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("RStickMouse")]
[assembly: System.Reflection.AssemblyProduct("RStickMouse")]
[assembly: System.Reflection.AssemblyVersion("1.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.2.0")]

namespace RStickMouse
{
    public static class Program
    {
        private static TrayApp _app;

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288; // + TLS 1.3
            }
            catch (NotSupportedException)
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }

            var argv = new List<string>(args);

            if (argv.Contains("--diag"))
            {
                int i = argv.IndexOf("--diag");
                string file = i + 1 < argv.Count && !argv[i + 1].StartsWith("--")
                    ? argv[i + 1]
                    : Path.Combine(AppPaths.DataDir, "diag.txt");
                Diag.Run(file, argv.Contains("--test-vigem"));
                return 0;
            }

            if (argv.Contains("--selftest"))
            {
                int i = argv.IndexOf("--selftest");
                string file = i + 1 < argv.Count && !argv[i + 1].StartsWith("--")
                    ? argv[i + 1]
                    : Path.Combine(AppPaths.DataDir, "selftest.txt");
                int seconds = 8;
                int si = argv.IndexOf("--seconds");
                if (si >= 0 && si + 1 < argv.Count) int.TryParse(argv[si + 1], out seconds);
                Diag.SelfTest(file, Math.Max(1, Math.Min(120, seconds)));
                return 0;
            }

            if (!IsAdmin())
                return RelaunchElevated(args);

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            if (argv.Contains("--restore"))
            {
                string msg = HiddenState.RestoreFromFile() ?? "Nothing was hidden — games can already see the gamepad.";
                MessageBox.Show(msg, "RStickMouse", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            bool created;
            using (var mutex = new Mutex(true, @"Global\RStickMouse.SingleInstance", out created))
            {
                if (!created)
                {
                    if (!argv.Contains("--autostart"))
                        MessageBox.Show("RStickMouse is already running — see the tray icon (near the clock).", "RStickMouse",
                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 0;
                }

                Application.ThreadException += (s, e) => Fatal(e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Fatal(e.ExceptionObject as Exception);

                Log.Info("Start " + string.Join(" ", args));
                try
                {
                    Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.AboveNormal;
                }
                catch
                {
                }

                _app = new TrayApp(argv.Contains("--autostart"));
                Application.Run(_app);
                Log.Info("Exit");
            }
            return 0;
        }

        public static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        private static int RelaunchElevated(string[] args)
        {
            var psi = new ProcessStartInfo(AppPaths.ExePath, string.Join(" ", args.Select(a => "\"" + a.Replace("\"", "") + "\"")));
            psi.UseShellExecute = true;
            psi.Verb = "runas";
            try
            {
                Process.Start(psi);
                return 0;
            }
            catch (Win32Exception ex)
            {
                if (ex.NativeErrorCode != 1223) // 1223 = the user cancelled the UAC prompt
                    MessageBox.Show("Failed to start with admin rights: " + ex.Message, "RStickMouse");
                else
                    MessageBox.Show(
                        "RStickMouse needs admin rights to hide the gamepad via HidHide " +
                        "and so the mouse works in games running as administrator.",
                        "RStickMouse", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
        }

        private static void Fatal(Exception ex)
        {
            Log.Error("Unhandled: " + ex);
            if (_app != null) _app.EmergencyShutdown(); // un-hide the pad before dying
        }
    }
}
