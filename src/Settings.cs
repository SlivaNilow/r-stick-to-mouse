using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace RStickMouse
{
    public static class AppPaths
    {
        public static string DataDir
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RStickMouse");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        public static string SettingsFile { get { return Path.Combine(DataDir, "settings.ini"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "log.txt"); } }
        public static string HiddenStateFile { get { return Path.Combine(DataDir, "hidden-state.txt"); } }

        public static string ExePath
        {
            get { return System.Reflection.Assembly.GetEntryAssembly().Location; }
        }
    }

    public static class Log
    {
        private static readonly object Gate = new object();

        public static void Info(string message)
        {
            Write("INFO ", message);
        }

        public static void Error(string message)
        {
            Write("ERROR", message);
        }

        private static void Write(string level, string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = AppPaths.LogFile;
                    var fi = new FileInfo(path);
                    if (fi.Exists && fi.Length > 1024 * 1024)
                    {
                        string old = path + ".old";
                        if (File.Exists(old)) File.Delete(old);
                        File.Move(path, old);
                    }
                    File.AppendAllText(path,
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level + " " + message + Environment.NewLine,
                        Encoding.UTF8);
                }
            }
            catch
            {
                // logging must never break the app
            }
        }
    }

    public sealed class ComboOption
    {
        public readonly string Key;
        public readonly string Title;
        public readonly ushort Mask;

        public ComboOption(string key, string title, ushort mask)
        {
            Key = key;
            Title = title;
            Mask = mask;
        }

        public override string ToString()
        {
            return Title;
        }

        public static readonly ComboOption[] All =
        {
            new ComboOption("Back+RightThumb", "View + R3", (ushort)(Buttons.Back | Buttons.RightThumb)),
            new ComboOption("LeftThumb+RightThumb", "L3 + R3", (ushort)(Buttons.LeftThumb | Buttons.RightThumb)),
            new ComboOption("Back+Start", "View + Menu", (ushort)(Buttons.Back | Buttons.Start)),
            new ComboOption("Off", "Выключено", 0),
        };

        public static ComboOption Find(string key)
        {
            foreach (var o in All)
                if (string.Equals(o.Key, key, StringComparison.OrdinalIgnoreCase)) return o;
            return All[0];
        }
    }

    public static class MouseOutputMode
    {
        public const string Auto = "Auto";
        public const string SendInput = "SendInput";
        public const string FakerInput = "FakerInput";
    }

    /// <summary>User settings. Instances are treated as immutable snapshots: change a Clone() and swap it in.</summary>
    public sealed class Settings
    {
        /// <summary>Mouse speed at full stick deflection, counts per second.</summary>
        public double SpeedX = 3800;
        public double SpeedY = 1200;
        /// <summary>Radial deadzone, 0..0.5 of full deflection.</summary>
        public double Deadzone = 0.10;
        /// <summary>Response curve exponent, 1 = linear, larger = finer control near the center.</summary>
        public double Curve = 1.6;
        public bool InvertY = false;
        /// <summary>Right stick moves the mouse.</summary>
        public bool MouseEmulation = true;
        /// <summary>The game gets the right stick held at zero (no double input).</summary>
        public bool BlockRightStick = true;
        /// <summary>Instance id of the pad to take over; empty = every physical pad found.</summary>
        public string PadId = "";
        public int PollHz = 1000;
        public string ToggleCombo = "Back+RightThumb";
        public string MouseOutput = MouseOutputMode.Auto;
        public bool HidePhysical = true;
        public bool EnableOnStart = true;
        public bool StartInMouseMode = true;

        public ushort ComboMask
        {
            get { return ComboOption.Find(ToggleCombo).Mask; }
        }

        public Settings Clone()
        {
            return (Settings)MemberwiseClone();
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(AppPaths.SettingsFile)) return s;
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string raw in File.ReadAllLines(AppPaths.SettingsFile, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("#") || line.StartsWith("[")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
                s.SpeedX = GetDouble(map, "SpeedX", s.SpeedX, 50, 20000);
                s.SpeedY = GetDouble(map, "SpeedY", s.SpeedY, 50, 20000);
                s.Deadzone = GetDouble(map, "Deadzone", s.Deadzone, 0, 0.5);
                s.Curve = GetDouble(map, "Curve", s.Curve, 1, 4);
                s.InvertY = GetBool(map, "InvertY", s.InvertY);
                s.MouseEmulation = GetBool(map, "MouseEmulation", s.MouseEmulation);
                s.BlockRightStick = GetBool(map, "BlockRightStick", s.BlockRightStick);
                string pad;
                s.PadId = map.TryGetValue("PadId", out pad) ? pad : "";
                s.PollHz = (int)GetDouble(map, "PollHz", s.PollHz, 125, 1000);
                s.ToggleCombo = ComboOption.Find(GetString(map, "ToggleCombo", s.ToggleCombo)).Key;
                s.MouseOutput = GetString(map, "MouseOutput", s.MouseOutput);
                if (s.MouseOutput != MouseOutputMode.SendInput && s.MouseOutput != MouseOutputMode.FakerInput)
                    s.MouseOutput = MouseOutputMode.Auto;
                s.HidePhysical = GetBool(map, "HidePhysical", s.HidePhysical);
                s.EnableOnStart = GetBool(map, "EnableOnStart", s.EnableOnStart);
                s.StartInMouseMode = GetBool(map, "StartInMouseMode", s.StartInMouseMode);
            }
            catch (Exception ex)
            {
                Log.Error("Settings load failed: " + ex.Message);
            }
            return s;
        }

        public void Save()
        {
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("; RStickMouse settings");
            sb.AppendLine("SpeedX=" + SpeedX.ToString(c));
            sb.AppendLine("SpeedY=" + SpeedY.ToString(c));
            sb.AppendLine("Deadzone=" + Deadzone.ToString(c));
            sb.AppendLine("Curve=" + Curve.ToString(c));
            sb.AppendLine("InvertY=" + (InvertY ? "1" : "0"));
            sb.AppendLine("MouseEmulation=" + (MouseEmulation ? "1" : "0"));
            sb.AppendLine("BlockRightStick=" + (BlockRightStick ? "1" : "0"));
            sb.AppendLine("PadId=" + PadId);
            sb.AppendLine("PollHz=" + PollHz.ToString(c));
            sb.AppendLine("ToggleCombo=" + ToggleCombo);
            sb.AppendLine("MouseOutput=" + MouseOutput);
            sb.AppendLine("HidePhysical=" + (HidePhysical ? "1" : "0"));
            sb.AppendLine("EnableOnStart=" + (EnableOnStart ? "1" : "0"));
            sb.AppendLine("StartInMouseMode=" + (StartInMouseMode ? "1" : "0"));
            File.WriteAllText(AppPaths.SettingsFile, sb.ToString(), Encoding.UTF8);
        }

        private static string GetString(Dictionary<string, string> map, string key, string def)
        {
            string v;
            return map.TryGetValue(key, out v) && v.Length > 0 ? v : def;
        }

        private static bool GetBool(Dictionary<string, string> map, string key, bool def)
        {
            string v;
            if (!map.TryGetValue(key, out v)) return def;
            v = v.ToLowerInvariant();
            if (v == "1" || v == "true" || v == "yes") return true;
            if (v == "0" || v == "false" || v == "no") return false;
            return def;
        }

        private static double GetDouble(Dictionary<string, string> map, string key, double def, double min, double max)
        {
            string v;
            double d;
            if (!map.TryGetValue(key, out v)) return def;
            if (!double.TryParse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return def;
            if (d < min) d = min;
            if (d > max) d = max;
            return d;
        }
    }
}
