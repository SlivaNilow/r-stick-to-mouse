using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading;

namespace RStickMouse
{
    /// <summary>"RStickMouse.exe --diag [file] [--test-vigem]": writes a plain-text report, works without admin.</summary>
    public static class Diag
    {
        public static void Run(string outFile, bool testVigem)
        {
            var sb = new StringBuilder();
            Action<string> w = line => sb.AppendLine(line);
            w("RStickMouse diagnostics " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            w("OS: " + Environment.OSVersion + ", 64-bit process: " + Environment.Is64BitProcess);
            w("Admin: " + Program.IsAdmin());
            w("Exe: " + AppPaths.ExePath);
            w("");

            Section(w, "Drivers", () =>
            {
                foreach (DriverInfo d in new[] { DriverSetup.ViGEm, DriverSetup.HidHide, DriverSetup.FakerInput })
                {
                    string details;
                    DriverState st = DriverSetup.GetState(d, out details);
                    w("  " + d.Name + ": " + st + " — " + details);
                }
            });

            Section(w, "ViGEmBus", () =>
            {
                w("  bus interfaces: " + string.Join(" | ", DeviceInterfaces.GetPaths(ViGEmClient.BusInterface)));
                using (ViGEmClient c = ViGEmClient.Open()) w("  open + version check: OK");
            });

            Section(w, "HidHide", () =>
            {
                using (HidHideControl hh = HidHideControl.Open())
                {
                    w("  active: " + hh.Active + ", inverse app list: " + hh.InverseApplicationList);
                    w("  our device path: " + HidHideControl.ToDevicePath(AppPaths.ExePath));
                    foreach (string a in hh.GetApplicationDevicePaths()) w("  app: " + a);
                    foreach (string b in hh.GetBlockedInstanceIds()) w("  blocked: " + b);
                }
            });

            Section(w, "Physical pads", () =>
            {
                List<PhysicalPad> pads = DeviceTree.FindPhysicalPads();
                if (pads.Count == 0) w("  none found");
                foreach (PhysicalPad p in pads)
                {
                    w("  " + p.Description + "  top=" + p.TopId);
                    foreach (string id in p.HideIds) w("    hide: " + id);
                }
            });

            Section(w, "XInput slots", () => DumpSlots(w));

            Section(w, "Mouse output", () =>
            {
                w("  FakerInput device present: " + FakerInputMouse.IsPresent());
                using (var m = new SendInputMouse()) w("  SendInput zero move accepted: " + m.Move(0, 0));
            });

            if (testVigem)
            {
                Section(w, "ViGEm plug test", () =>
                {
                    List<int> before = XInput.ConnectedSlots();
                    using (ViGEmClient c = ViGEmClient.Open())
                    using (var t = new X360Target(c))
                    {
                        t.Connect();
                        w("  plugged, serial " + t.Serial);
                        int idx = t.DetectUserIndex(before, 3000);
                        w("  detected slot: " + idx + ", bus user index: " + t.GetUserIndex());
                        var g = new XInputGamepad();
                        g.Buttons = Buttons.A;
                        g.ThumbLX = 12345;
                        w("  submit: " + t.Submit(g));
                        Thread.Sleep(100);
                        if (idx >= 0)
                        {
                            XInputState st;
                            bool ok = XInput.TryGetState(idx, out st);
                            w("  read back slot " + idx + ": ok=" + ok + " buttons=0x" + st.Gamepad.Buttons.ToString("X4") + " LX=" + st.Gamepad.ThumbLX);
                        }
                        DumpSlots(w);
                    }
                    w("  unplugged");
                });
            }

            Section(w, "Settings", () =>
                w(File.Exists(AppPaths.SettingsFile)
                    ? "  " + File.ReadAllText(AppPaths.SettingsFile).Replace("\n", "\n  ")
                    : "  (defaults, settings.ini not saved yet)"));

            File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8);
        }

        /// <summary>"--selftest [file] [--seconds N]": enables the profile for N seconds, samples telemetry, disables it.</summary>
        public static void SelfTest(string outFile, int seconds)
        {
            var sb = new StringBuilder();
            Action<string> w = line =>
            {
                sb.AppendLine(DateTime.Now.ToString("HH:mm:ss.fff") + " " + line);
                File.WriteAllText(outFile, sb.ToString(), Encoding.UTF8);
            };
            var profile = new Profile(Settings.Load());
            try
            {
                string error;
                bool ok = profile.Enable(out error);
                w("enable: " + ok + (error != null ? " (" + error + ")" : ""));
                w("hidden: " + profile.HiddenSummary);
                w("state file exists: " + HiddenState.Exists);
                for (int i = 0; ok && i < seconds * 2; i++)
                {
                    Thread.Sleep(500);
                    Mapper m = profile.Mapper;
                    w("phys=" + m.PhysicalSlot + " virt=" + m.VirtualSlot + " connected=" + m.PadConnected +
                      " R=(" + m.RawRX + "," + m.RawRY + ") mouseMode=" + m.MouseMode + " out=" + m.Mouse.Name);
                }
            }
            catch (Exception ex)
            {
                w("ERROR: " + ex);
            }
            finally
            {
                profile.Disable(true);
                w("disabled; state file exists: " + HiddenState.Exists);
            }
        }

        private static void DumpSlots(Action<string> w)
        {
            for (int i = 0; i < XInput.MaxSlots; i++)
            {
                XInputState st;
                if (XInput.TryGetState(i, out st))
                    w("  slot " + i + ": connected, buttons=0x" + st.Gamepad.Buttons.ToString("X4") +
                      " L=(" + st.Gamepad.ThumbLX + "," + st.Gamepad.ThumbLY + ") R=(" + st.Gamepad.ThumbRX + "," + st.Gamepad.ThumbRY + ")" +
                      " LT=" + st.Gamepad.LeftTrigger + " RT=" + st.Gamepad.RightTrigger);
                else
                    w("  slot " + i + ": -");
            }
        }

        private static void Section(Action<string> w, string title, Action body)
        {
            w("[" + title + "]");
            try { body(); }
            catch (Exception ex) { w("  ERROR: " + ex.Message); }
            w("");
        }
    }
}
