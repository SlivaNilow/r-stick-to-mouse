using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace RStickMouse
{
    /// <summary>A real (non-virtual) XInput controller and the device nodes that must be hidden for it.</summary>
    public sealed class PhysicalPad
    {
        public string TopId;
        public string Description;
        public List<string> HideIds = new List<string>();

        public override string ToString()
        {
            return Description + " [" + TopId + "]";
        }
    }

    public static class DeviceTree
    {
        // Device setup classes that carry XInput controllers
        private static readonly Guid XnaComposite = new Guid("d61ca365-5af4-4486-998b-9db4734c6ca3");   // Xbox 360 protocol (xusb22)
        private static readonly Guid XboxComposite = new Guid("05f5cfe2-4733-4950-a6bb-07aad01a3a84");  // Xbox One protocol (GIP)
        private static readonly Guid HidClass = new Guid("745a17a0-74d3-11d0-b6fe-00a0c90f57da");

        private const int CR_SUCCESS = 0;

        /// <summary>
        /// Finds physical XInput controllers. Virtual pads (ViGEm and similar buses are root-enumerated)
        /// are skipped. For each pad the node itself and all its descendants (e.g. the "HID-compliant
        /// game controller" IG_ child that DirectInput / SDL games read) are returned for hiding.
        /// Sibling interfaces of a composite device (8BitDo keyboard/mouse/config collections) are left alone.
        /// </summary>
        public static List<PhysicalPad> FindPhysicalPads()
        {
            var tops = new List<uint>();
            tops.AddRange(EnumClass(XnaComposite));
            tops.AddRange(EnumClass(XboxComposite));

            // XInput-compatible HID devices (e.g. Xbox pads over Bluetooth) carry "&IG_" in their id.
            var topSet = new HashSet<uint>(tops);
            foreach (uint dev in EnumClass(HidClass))
            {
                string id = GetId(dev);
                if (id == null || id.IndexOf("&IG_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (AncestorIn(dev, topSet)) continue;
                tops.Add(dev);
                topSet.Add(dev);
            }

            var pads = new List<PhysicalPad>();
            foreach (uint dev in tops)
            {
                if (IsVirtual(dev)) continue;
                // an IG_ HID node below another IG_ node: only keep the highest one
                if (AncestorIn(dev, new HashSet<uint>(tops.Where(t => t != dev)))) continue;
                var pad = new PhysicalPad();
                pad.TopId = GetId(dev);
                pad.Description = GetDescription(dev) ?? pad.TopId;
                CollectSubtree(dev, pad.HideIds);
                pads.Add(pad);
            }
            return pads;
        }

        /// <summary>Restarts a device so applications holding it open lose their handle and re-enumerate.</summary>
        public static bool Restart(string instanceId)
        {
            uint dev;
            if (Win32.CM_Locate_DevNodeW(out dev, instanceId, 0) != CR_SUCCESS)
            {
                Log.Info("Restart skipped, device not present: " + instanceId);
                return false;
            }
            // Same as Device Manager "disable/enable": DIF_PROPERTYCHANGE with DICS_PROPCHANGE (needs admin).
            IntPtr set = Win32.SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == Win32.INVALID_HANDLE_VALUE) return false;
            try
            {
                var data = new SP_DEVINFO_DATA();
                data.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                if (!Win32.SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref data))
                {
                    Log.Error("Restart: cannot open " + instanceId + ", code " + Marshal.GetLastWin32Error());
                    return false;
                }
                var p = new SP_PROPCHANGE_PARAMS();
                p.cbSize = 8;
                p.InstallFunction = 0x12; // DIF_PROPERTYCHANGE
                p.StateChange = 3;        // DICS_PROPCHANGE
                p.Scope = 1;              // DICS_FLAG_GLOBAL
                if (!Win32.SetupDiSetClassInstallParamsW(set, ref data, ref p, Marshal.SizeOf(typeof(SP_PROPCHANGE_PARAMS))) ||
                    !Win32.SetupDiCallClassInstaller(0x12, set, ref data))
                {
                    Log.Error("Restart failed for " + instanceId + ", code " + Marshal.GetLastWin32Error());
                    return false;
                }
                // If an app (e.g. a running game) holds the device open, Windows vetoes the stop, reports
                // success anyway and just flags "restart needed". Then the app keeps reading the real pad.
                var ip = new SP_DEVINSTALL_PARAMS_W();
                ip.cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS_W));
                if (!Win32.SetupDiGetDeviceInstallParamsW(set, ref data, ref ip))
                    Log.Error("Restart: cannot read install params (size " + ip.cbSize + "), code " + Marshal.GetLastWin32Error());
                else if ((ip.Flags & (Win32.DI_NEEDRESTART | Win32.DI_NEEDREBOOT)) != 0)
                {
                    Log.Info("Restart deferred by Windows (device in use, flags 0x" + ip.Flags.ToString("X") + "): " + instanceId);
                    return CyclePort(dev);
                }
                Log.Info("Restarted device " + instanceId);
                return true;
            }
            finally
            {
                Win32.SetupDiDestroyDeviceInfoList(set);
            }
        }

        private static readonly Guid UsbHubInterface = new Guid("f18a0e88-c30c-11d0-8815-00a0c906bed8");
        private const uint IOCTL_USB_HUB_CYCLE_PORT = 0x220444;

        /// <summary>
        /// Power-cycles the USB port the device hangs off, like unplugging and replugging it.
        /// Unlike a restart this is a surprise removal, so no app can veto it and every open handle dies.
        /// </summary>
        public static bool CyclePort(uint dev)
        {
            List<string> hubs = DeviceInterfaces.GetPaths(UsbHubInterface);
            uint cur = dev;
            for (int depth = 0; depth < 8; depth++)
            {
                uint parent;
                if (Win32.CM_Get_Parent(out parent, cur, 0) != CR_SUCCESS) break;
                string parentId = GetId(parent);
                if (parentId == null) break;
                string key = parentId.Replace('\\', '#');
                string hub = hubs.FirstOrDefault(h => h.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0);
                if (hub != null)
                {
                    var buf = new byte[4];
                    int len = buf.Length;
                    uint type;
                    if (Win32.CM_Get_DevNode_Registry_PropertyW(cur, Win32.CM_DRP_ADDRESS, out type, buf, ref len, 0) != CR_SUCCESS)
                    {
                        Log.Error("Cycle port: no port number for " + GetId(cur));
                        return false;
                    }
                    uint port = BitConverter.ToUInt32(buf, 0);
                    using (var h = Win32.CreateFileW(hub, 0x40000000 /* GENERIC_WRITE */, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                    {
                        if (h.IsInvalid)
                        {
                            Log.Error("Cycle port: cannot open hub " + parentId + ", code " + Marshal.GetLastWin32Error());
                            return false;
                        }
                        var p = new byte[8]; // USB_CYCLE_PORT_PARAMS { ULONG ConnectionIndex; ULONG StatusReturned; }
                        BitConverter.GetBytes(port).CopyTo(p, 0);
                        int got;
                        if (!Win32.DeviceIoControlSync(h, IOCTL_USB_HUB_CYCLE_PORT, p, p.Length, p, p.Length, out got, IntPtr.Zero))
                        {
                            Log.Error("Cycle port failed: hub " + parentId + " port " + port + ", code " + Marshal.GetLastWin32Error());
                            return false;
                        }
                    }
                    Log.Info("Cycled USB port " + port + " of " + parentId + " (" + GetId(cur) + ")");
                    return true;
                }
                cur = parent;
            }
            Log.Error("Cycle port: no USB hub above " + GetId(dev));
            return false;
        }

        private static IEnumerable<uint> EnumClass(Guid classGuid)
        {
            var result = new List<uint>();
            IntPtr set = Win32.SetupDiGetClassDevsW(ref classGuid, IntPtr.Zero, IntPtr.Zero, Win32.DIGCF_PRESENT);
            if (set == Win32.INVALID_HANDLE_VALUE) return result;
            try
            {
                var data = new SP_DEVINFO_DATA();
                data.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
                for (uint i = 0; Win32.SetupDiEnumDeviceInfo(set, i, ref data); i++)
                    result.Add(data.DevInst);
            }
            finally
            {
                Win32.SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }

        public static string GetId(uint dev)
        {
            var sb = new StringBuilder(256);
            return Win32.CM_Get_Device_IDW(dev, sb, sb.Capacity, 0) == CR_SUCCESS ? sb.ToString() : null;
        }

        private static string GetDescription(uint dev)
        {
            return GetStringProperty(dev, Win32.CM_DRP_FRIENDLYNAME) ?? GetStringProperty(dev, Win32.CM_DRP_DEVICEDESC);
        }

        private static string GetStringProperty(uint dev, uint property)
        {
            var buf = new byte[1024];
            int len = buf.Length;
            uint type;
            if (Win32.CM_Get_DevNode_Registry_PropertyW(dev, property, out type, buf, ref len, 0) != CR_SUCCESS) return null;
            string s = Encoding.Unicode.GetString(buf, 0, Math.Min(len, buf.Length)).TrimEnd('\0');
            return s.Length > 0 ? s : null;
        }

        /// <summary>
        /// Walks up the device tree. Real hardware reaches a PCI/ACPI node (USB host controller, BT radio)
        /// first; virtual pads hang off a root-enumerated or software bus (ViGEm bus is ROOT\SYSTEM\nnnn).
        /// Note every device eventually has ROOT\ACPI_HAL above it, so the order of the checks matters.
        /// </summary>
        private static bool IsVirtual(uint dev)
        {
            uint cur = dev;
            for (int depth = 0; depth < 32; depth++)
            {
                uint parent;
                if (Win32.CM_Get_Parent(out parent, cur, 0) != CR_SUCCESS) return false;
                cur = parent;
                string id = GetId(cur);
                if (id == null) continue;
                if (id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith(@"ACPI\", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (id.StartsWith(@"ROOT\", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith(@"SWD\", StringComparison.OrdinalIgnoreCase) ||
                    id.StartsWith(@"HTREE\", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool AncestorIn(uint dev, HashSet<uint> set)
        {
            uint cur = dev;
            for (int depth = 0; depth < 32; depth++)
            {
                uint parent;
                if (Win32.CM_Get_Parent(out parent, cur, 0) != CR_SUCCESS) return false;
                if (set.Contains(parent)) return true;
                cur = parent;
            }
            return false;
        }

        private static void CollectSubtree(uint dev, List<string> ids)
        {
            string id = GetId(dev);
            if (id != null) ids.Add(id);
            uint child;
            if (Win32.CM_Get_Child(out child, dev, 0) != CR_SUCCESS) return;
            while (true)
            {
                CollectSubtree(child, ids);
                uint next;
                if (Win32.CM_Get_Sibling(out next, child, 0) != CR_SUCCESS) break;
                child = next;
            }
        }
    }
}
