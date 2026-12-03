using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RStickMouse
{
    /// <summary>
    /// Talks to the HidHide control device (\\.\HidHide). IOCTLs and data format follow
    /// nefarius/Nefarius.Drivers.HidHide (HidHideControlService.cs). Requires administrator rights.
    /// </summary>
    public sealed class HidHideControl : IDisposable
    {
        private const uint IoControlDeviceType = 32769;
        private const uint METHOD_BUFFERED = 0;
        private const uint FILE_READ_DATA = 1;

        private static readonly uint IoctlGetWhitelist = Code(2048);
        private static readonly uint IoctlSetWhitelist = Code(2049);
        private static readonly uint IoctlGetBlacklist = Code(2050);
        private static readonly uint IoctlSetBlacklist = Code(2051);
        private static readonly uint IoctlGetActive = Code(2052);
        private static readonly uint IoctlSetActive = Code(2053);
        private static readonly uint IoctlGetWlInverse = Code(2054);

        private static uint Code(uint fn)
        {
            return Win32.CtlCode(IoControlDeviceType, fn, METHOD_BUFFERED, FILE_READ_DATA);
        }

        private readonly SafeFileHandle _handle;

        private HidHideControl(SafeFileHandle handle)
        {
            _handle = handle;
        }

        /// <summary>Opens the control device; throws with a user-readable message on failure.</summary>
        public static HidHideControl Open()
        {
            SafeFileHandle h = Win32.CreateFileW(@"\\.\HidHide", Win32.GENERIC_READ | Win32.GENERIC_WRITE,
                Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING,
                Win32.FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
            if (h.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == Win32.ERROR_ACCESS_DENIED)
                    throw new InvalidOperationException("HidHide: нет доступа (нужны права администратора, либо HidHide настраивается в другой программе).");
                throw new InvalidOperationException("HidHide не найден или не запущен (код " + err + "). Установи его в окне «Установка драйверов»; после установки может понадобиться перезагрузка.");
            }
            return new HidHideControl(h);
        }

        public static bool TryOpen(out HidHideControl control, out string error)
        {
            try
            {
                control = Open();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                control = null;
                error = ex.Message;
                return false;
            }
        }

        public bool Active
        {
            get { return GetByte(IoctlGetActive) != 0; }
            set
            {
                int ret;
                var buf = new byte[] { value ? (byte)1 : (byte)0 };
                if (!Win32.DeviceIoControlSync(_handle, IoctlSetActive, buf, 1, null, 0, out ret, IntPtr.Zero))
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "HidHide: не удалось переключить скрытие");
            }
        }

        /// <summary>When true, the application list is a block list instead of an allow list.</summary>
        public bool InverseApplicationList
        {
            get { return GetByte(IoctlGetWlInverse) != 0; }
        }

        public List<string> GetBlockedInstanceIds()
        {
            return GetList(IoctlGetBlacklist);
        }

        public void SetBlockedInstanceIds(IEnumerable<string> ids)
        {
            SetList(IoctlSetBlacklist, ids);
        }

        /// <summary>Raw application list, in NT device path form (\Device\HarddiskVolumeN\...).</summary>
        public List<string> GetApplicationDevicePaths()
        {
            return GetList(IoctlGetWhitelist);
        }

        public void SetApplicationDevicePaths(IEnumerable<string> paths)
        {
            SetList(IoctlSetWhitelist, paths);
        }

        /// <summary>Makes sure the given exe can still see hidden devices. Returns true if the list was changed.</summary>
        public bool EnsureApplicationAllowed(string exePath)
        {
            if (InverseApplicationList)
            {
                Log.Info("HidHide: application list is in inverse (block) mode, not adding ourselves");
                return false;
            }
            string devicePath = ToDevicePath(exePath);
            List<string> list = GetApplicationDevicePaths();
            if (list.Any(p => string.Equals(p, devicePath, StringComparison.OrdinalIgnoreCase))) return false;
            list.Add(devicePath);
            SetApplicationDevicePaths(list);
            Log.Info("HidHide: allowed application " + devicePath);
            return true;
        }

        /// <summary>D:\dir\app.exe -> \Device\HarddiskVolume5\dir\app.exe</summary>
        public static string ToDevicePath(string path)
        {
            string full = Path.GetFullPath(path);
            if (full.Length < 3 || full[1] != ':')
                throw new InvalidOperationException("Программа должна запускаться с локального диска с буквой (сейчас: " + full + ").");
            var sb = new StringBuilder(1024);
            if (Win32.QueryDosDeviceW(full.Substring(0, 2), sb, sb.Capacity) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "QueryDosDevice " + full.Substring(0, 2));
            return sb.ToString() + full.Substring(2);
        }

        private byte GetByte(uint code)
        {
            var buf = new byte[1];
            int ret;
            if (!Win32.DeviceIoControlSync(_handle, code, null, 0, buf, 1, out ret, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HidHide: запрос не выполнен");
            return buf[0];
        }

        private List<string> GetList(uint code)
        {
            int required;
            if (!Win32.DeviceIoControlSync(_handle, code, null, 0, null, 0, out required, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HidHide: не удалось прочитать список");
            if (required <= 0) return new List<string>();
            var buf = new byte[required];
            if (!Win32.DeviceIoControlSync(_handle, code, null, 0, buf, buf.Length, out required, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HidHide: не удалось прочитать список");
            string all = Encoding.Unicode.GetString(buf, 0, Math.Min(required, buf.Length)).TrimEnd('\0');
            if (all.Trim().Length == 0) return new List<string>();
            return all.Split('\0').Where(x => x.Trim().Length > 0).ToList();
        }

        private void SetList(uint code, IEnumerable<string> items)
        {
            var sb = new StringBuilder();
            foreach (string item in items.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                sb.Append(item);
                sb.Append('\0');
            }
            sb.Append('\0');
            byte[] buf = Encoding.Unicode.GetBytes(sb.ToString());
            int ret;
            if (!Win32.DeviceIoControlSync(_handle, code, buf, buf.Length, null, 0, out ret, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "HidHide: не удалось записать список");
        }

        public void Dispose()
        {
            _handle.Dispose();
        }
    }

    /// <summary>
    /// What this app changed in HidHide, persisted on disk *before* the change is made.
    /// If the app is killed while the gamepad is hidden, this file lets the next start
    /// (or "RStickMouse.exe --restore") undo exactly our changes and nothing else.
    /// </summary>
    public sealed class HiddenState
    {
        public bool PrevActive;
        public readonly List<string> HiddenIds = new List<string>();
        public readonly List<string> RestartIds = new List<string>();

        public static bool Exists
        {
            get { return File.Exists(AppPaths.HiddenStateFile); }
        }

        public void Save()
        {
            var sb = new StringBuilder();
            sb.AppendLine("prevActive=" + (PrevActive ? "1" : "0"));
            foreach (string id in HiddenIds) sb.AppendLine("hide=" + id);
            foreach (string id in RestartIds) sb.AppendLine("restart=" + id);
            string tmp = AppPaths.HiddenStateFile + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), Encoding.UTF8);
            if (File.Exists(AppPaths.HiddenStateFile)) File.Delete(AppPaths.HiddenStateFile);
            File.Move(tmp, AppPaths.HiddenStateFile);
        }

        public static HiddenState Load()
        {
            var s = new HiddenState();
            foreach (string line in File.ReadAllLines(AppPaths.HiddenStateFile, Encoding.UTF8))
            {
                if (line.StartsWith("prevActive=")) s.PrevActive = line.EndsWith("1");
                else if (line.StartsWith("hide=")) s.HiddenIds.Add(line.Substring(5).Trim());
                else if (line.StartsWith("restart=")) s.RestartIds.Add(line.Substring(8).Trim());
            }
            return s;
        }

        public static void Delete()
        {
            try { File.Delete(AppPaths.HiddenStateFile); }
            catch (Exception ex) { Log.Error("Cannot delete hidden state: " + ex.Message); }
        }

        /// <summary>Undo our HidHide changes: remove our ids, restore the previous on/off state, restart the pads.</summary>
        public void Undo(bool restartDevices)
        {
            using (HidHideControl hh = HidHideControl.Open())
            {
                List<string> blocked = hh.GetBlockedInstanceIds();
                var ours = new HashSet<string>(HiddenIds, StringComparer.OrdinalIgnoreCase);
                List<string> remaining = blocked.Where(id => !ours.Contains(id)).ToList();
                if (remaining.Count != blocked.Count) hh.SetBlockedInstanceIds(remaining);
                if (hh.Active != PrevActive) hh.Active = PrevActive;
                Log.Info("HidHide: removed " + (blocked.Count - remaining.Count) + " id(s), active=" + PrevActive);
            }
            if (restartDevices)
                foreach (string id in RestartIds) DeviceTree.Restart(id);
        }

        /// <summary>Recovery after a crash / forced kill. Returns a message for the user, or null if there was nothing to do.</summary>
        public static string RestoreFromFile()
        {
            if (!Exists) return null;
            try
            {
                HiddenState s = Load();
                s.Undo(true);
                Delete();
                Log.Info("Recovered gamepad visibility from hidden-state file");
                return "Доступ играм к настоящему геймпаду восстановлен.";
            }
            catch (Exception ex)
            {
                Log.Error("Restore failed: " + ex);
                return "Не удалось восстановить геймпад: " + ex.Message;
            }
        }
    }
}
