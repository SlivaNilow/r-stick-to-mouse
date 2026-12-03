using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RStickMouse
{
    public sealed class DriverInfo
    {
        public string Name;
        public string Repo;              // owner/name on GitHub
        public string AssetPattern;      // regex for the installer file name in the latest release
        public string FallbackUrl;       // used if the GitHub API is unavailable
        public string UninstallNamePattern;
        public string ServiceName;

        public string ReleasesPage
        {
            get { return "https://github.com/" + Repo + "/releases/latest"; }
        }
    }

    public enum DriverState
    {
        NotInstalled,
        Installed,
        NeedsReboot,
    }

    public static class DriverSetup
    {
        public static readonly DriverInfo ViGEm = new DriverInfo
        {
            Name = "ViGEmBus",
            Repo = "nefarius/ViGEmBus",
            AssetPattern = @"^ViGEmBus_.*\.exe$",
            FallbackUrl = "https://github.com/nefarius/ViGEmBus/releases/download/v1.22.0/ViGEmBus_1.22.0_x64_x86_arm64.exe",
            UninstallNamePattern = @"^ViGEm Bus Driver",
            ServiceName = "ViGEmBus",
        };

        public static readonly DriverInfo HidHide = new DriverInfo
        {
            Name = "HidHide",
            Repo = "nefarius/HidHide",
            AssetPattern = @"^HidHide_.*_x64\.exe$",
            FallbackUrl = "https://github.com/nefarius/HidHide/releases/download/v1.5.230.0/HidHide_1.5.230_x64.exe",
            UninstallNamePattern = @"^HidHide",
            ServiceName = "HidHide",
        };

        public static readonly DriverInfo FakerInput = new DriverInfo
        {
            Name = "FakerInput",
            Repo = "Ryochan7/FakerInput",
            AssetPattern = @"^FakerInput.*x64\.msi$",
            FallbackUrl = "https://github.com/Ryochan7/FakerInput/releases/download/v0.1.1/FakerInput_Setup_0.1.1_x64.msi",
            UninstallNamePattern = @"^FakerInput",
            ServiceName = null,
        };

        public static string GetInstalledVersion(DriverInfo d)
        {
            foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (RegistryKey root = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            using (RegistryKey k = root.OpenSubKey(sub))
                            {
                                if (k == null) continue;
                                string name = k.GetValue("DisplayName") as string;
                                if (name == null || !Regex.IsMatch(name, d.UninstallNamePattern, RegexOptions.IgnoreCase)) continue;
                                string ver = k.GetValue("DisplayVersion") as string;
                                return string.IsNullOrEmpty(ver) ? "?" : ver;
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        private static bool ServiceExists(string name)
        {
            try
            {
                foreach (ServiceController sc in ServiceController.GetDevices())
                    if (string.Equals(sc.ServiceName, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch
            {
            }
            return false;
        }

        public static DriverState GetState(DriverInfo d, out string details)
        {
            string ver = GetInstalledVersion(d);
            bool working;
            if (d == ViGEm)
            {
                working = ViGEmClient.IsBusPresent();
            }
            else if (d == HidHide)
            {
                HidHideControl hh;
                string err;
                working = HidHideControl.TryOpen(out hh, out err);
                if (hh != null) hh.Dispose();
            }
            else
            {
                working = FakerInputMouse.IsPresent();
            }

            bool installed = ver != null || (d.ServiceName != null && ServiceExists(d.ServiceName));
            if (working)
            {
                details = "Установлен" + (ver != null ? " (v" + ver + ")" : "");
                return DriverState.Installed;
            }
            if (installed)
            {
                details = "Установлен" + (ver != null ? " (v" + ver + ")" : "") + ", но не отвечает — перезагрузи ПК";
                return DriverState.NeedsReboot;
            }
            details = "Не установлен";
            return DriverState.NotInstalled;
        }

        public static bool IsReady(DriverInfo d)
        {
            string unused;
            return GetState(d, out unused) == DriverState.Installed;
        }

        /// <summary>Finds the installer URL in the latest GitHub release (falls back to a known-good version).</summary>
        public static string ResolveDownloadUrl(DriverInfo d)
        {
            try
            {
                using (var wc = new WebClient())
                {
                    wc.Headers[HttpRequestHeader.UserAgent] = "RStickMouse";
                    wc.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
                    wc.Encoding = Encoding.UTF8;
                    string json = wc.DownloadString("https://api.github.com/repos/" + d.Repo + "/releases/latest");
                    foreach (Match m in Regex.Matches(json, "\"browser_download_url\"\\s*:\\s*\"([^\"]+)\""))
                    {
                        string url = m.Groups[1].Value;
                        string file = url.Substring(url.LastIndexOf('/') + 1);
                        if (Regex.IsMatch(file, d.AssetPattern, RegexOptions.IgnoreCase)) return url;
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("GitHub API for " + d.Repo + ": " + ex.Message);
            }
            return d.FallbackUrl;
        }

        public static string Download(string url, Action<int> progress)
        {
            if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Неожиданный адрес загрузки: " + url);
            string dir = Path.Combine(Path.GetTempPath(), "RStickMouse-setup");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, url.Substring(url.LastIndexOf('/') + 1));
            using (var wc = new WebClient())
            {
                wc.Headers[HttpRequestHeader.UserAgent] = "RStickMouse";
                if (progress != null) wc.DownloadProgressChanged += (s, e) => progress(e.ProgressPercentage);
                var done = new System.Threading.ManualResetEvent(false);
                Exception error = null;
                wc.DownloadFileCompleted += (s, e) =>
                {
                    error = e.Error;
                    done.Set();
                };
                wc.DownloadFileAsync(new Uri(url), file);
                done.WaitOne();
                if (error != null) throw error;
            }
            Log.Info("Downloaded " + url + " -> " + file);
            return file;
        }

        /// <summary>Runs the vendor installer and waits for it. Returns its exit code.</summary>
        public static int RunInstaller(string file)
        {
            ProcessStartInfo psi;
            if (file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
                psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), "/i \"" + file + "\"");
            else
                psi = new ProcessStartInfo(file);
            psi.UseShellExecute = true;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit();
                Log.Info("Installer " + Path.GetFileName(file) + " exited with " + p.ExitCode);
                return p.ExitCode;
            }
        }
    }

    /// <summary>Autostart through Task Scheduler: runs elevated at logon without a UAC prompt.</summary>
    public static class Autostart
    {
        private const string TaskName = "RStickMouse";

        public static bool IsEnabled()
        {
            int code;
            RunSchtasks("/Query /TN \"" + TaskName + "\"", out code);
            return code == 0;
        }

        public static void Set(bool enable)
        {
            int code;
            string output;
            if (!enable)
            {
                output = RunSchtasks("/Delete /TN \"" + TaskName + "\" /F", out code);
                if (code != 0 && IsEnabled()) throw new InvalidOperationException("Не удалось убрать автозапуск: " + output);
                return;
            }

            string user = WindowsIdentity.GetCurrent().Name;
            string exe = AppPaths.ExePath;
            string xml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <RegistrationInfo><Description>RStickMouse: right stick as mouse</Description></RegistrationInfo>\r\n" +
                "  <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>" + SecurityElement.Escape(user) + "</UserId><Delay>PT5S</Delay></LogonTrigger></Triggers>\r\n" +
                "  <Principals><Principal id=\"Author\"><UserId>" + SecurityElement.Escape(user) + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                "    <StartWhenAvailable>false</StartWhenAvailable>\r\n" +
                "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                "    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n" +
                "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Hidden>false</Hidden>\r\n" +
                "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>4</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\"><Exec><Command>\"" + SecurityElement.Escape(exe) + "\"</Command><Arguments>--autostart</Arguments>" +
                "<WorkingDirectory>" + SecurityElement.Escape(Path.GetDirectoryName(exe)) + "</WorkingDirectory></Exec></Actions>\r\n" +
                "</Task>\r\n";
            string tmp = Path.Combine(Path.GetTempPath(), "RStickMouse-task.xml");
            File.WriteAllText(tmp, xml, Encoding.Unicode);
            try
            {
                output = RunSchtasks("/Create /TN \"" + TaskName + "\" /XML \"" + tmp + "\" /F", out code);
                if (code != 0) throw new InvalidOperationException("Не удалось включить автозапуск: " + output);
                Log.Info("Autostart task created for " + exe);
            }
            finally
            {
                File.Delete(tmp);
            }
        }

        private static string RunSchtasks(string args, out int exitCode)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                exitCode = p.ExitCode;
                return output.Trim();
            }
        }
    }
}
