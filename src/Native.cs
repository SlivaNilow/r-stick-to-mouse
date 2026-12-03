using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace RStickMouse
{
    // ---------------------------------------------------------------- XInput

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputGamepad
    {
        public ushort Buttons;
        public byte LeftTrigger;
        public byte RightTrigger;
        public short ThumbLX;
        public short ThumbLY;
        public short ThumbRX;
        public short ThumbRY;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XInputState
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
    }

    // XInputGetStateEx (ordinal 100) writes one extra DWORD after the gamepad.
    [StructLayout(LayoutKind.Sequential)]
    internal struct XInputStateEx
    {
        public uint PacketNumber;
        public XInputGamepad Gamepad;
        public uint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct XInputVibration
    {
        public ushort LeftMotorSpeed;
        public ushort RightMotorSpeed;
    }

    public static class Buttons
    {
        public const ushort DpadUp = 0x0001;
        public const ushort DpadDown = 0x0002;
        public const ushort DpadLeft = 0x0004;
        public const ushort DpadRight = 0x0008;
        public const ushort Start = 0x0010;
        public const ushort Back = 0x0020;
        public const ushort LeftThumb = 0x0040;
        public const ushort RightThumb = 0x0080;
        public const ushort LeftShoulder = 0x0100;
        public const ushort RightShoulder = 0x0200;
        public const ushort Guide = 0x0400;
        public const ushort A = 0x1000;
        public const ushort B = 0x2000;
        public const ushort X = 0x4000;
        public const ushort Y = 0x8000;
    }

    public static class XInput
    {
        public const int MaxSlots = 4;

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState(uint userIndex, out XInputState state);

        [DllImport("xinput1_4.dll", EntryPoint = "#100")]
        private static extern uint XInputGetStateEx(uint userIndex, out XInputStateEx state);

        [DllImport("xinput1_4.dll", EntryPoint = "XInputSetState")]
        private static extern uint XInputSetState(uint userIndex, ref XInputVibration vibration);

        private static volatile bool _exAvailable = true;

        /// <summary>Reads a slot. Uses the undocumented Ex variant so the Guide button is included.</summary>
        public static bool TryGetState(int slot, out XInputState state)
        {
            if (_exAvailable)
            {
                try
                {
                    XInputStateEx ex;
                    uint r = XInputGetStateEx((uint)slot, out ex);
                    state = new XInputState();
                    state.PacketNumber = ex.PacketNumber;
                    state.Gamepad = ex.Gamepad;
                    return r == 0;
                }
                catch (EntryPointNotFoundException)
                {
                    _exAvailable = false;
                }
            }
            return XInputGetState((uint)slot, out state) == 0;
        }

        public static bool IsConnected(int slot)
        {
            XInputState s;
            return TryGetState(slot, out s);
        }

        public static List<int> ConnectedSlots()
        {
            var list = new List<int>();
            for (int i = 0; i < MaxSlots; i++)
                if (IsConnected(i)) list.Add(i);
            return list;
        }

        public static void SetVibration(int slot, ushort left, ushort right)
        {
            if (slot < 0 || slot >= MaxSlots) return;
            var v = new XInputVibration();
            v.LeftMotorSpeed = left;
            v.RightMotorSpeed = right;
            try { XInputSetState((uint)slot, ref v); }
            catch { }
        }
    }

    // ---------------------------------------------------------------- Win32

    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi; // MOUSEINPUT is the largest union member, so the size matches the native INPUT
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SP_PROPCHANGE_PARAMS
    {
        public int cbSize;           // SP_CLASSINSTALL_HEADER.cbSize = 8
        public uint InstallFunction; // DIF_PROPERTYCHANGE
        public uint StateChange;     // DICS_PROPCHANGE
        public uint Scope;           // DICS_FLAG_GLOBAL
        public uint HwProfile;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct SP_DEVINSTALL_PARAMS_W
    {
        public int cbSize;
        public uint Flags;
        public uint FlagsEx;
        public IntPtr hwndParent;
        public IntPtr InstallMsgHandler;
        public IntPtr InstallMsgHandlerContext;
        public IntPtr FileQueue;
        public UIntPtr ClassInstallReserved;
        public uint Reserved;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DriverPath;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    internal static class Win32
    {
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 1;
        public const uint FILE_SHARE_WRITE = 2;
        public const uint OPEN_EXISTING = 3;
        public const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        public const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        public const uint FILE_FLAG_NO_BUFFERING = 0x20000000;
        public const uint FILE_FLAG_WRITE_THROUGH = 0x80000000;

        public const int ERROR_ACCESS_DENIED = 5;
        public const int ERROR_INVALID_PARAMETER = 87;
        public const int ERROR_OPERATION_ABORTED = 995;
        public const int ERROR_IO_PENDING = 997;

        public const uint DIGCF_PRESENT = 0x2;
        public const uint DIGCF_DEVICEINTERFACE = 0x10;

        public const uint CM_DRP_DEVICEDESC = 0x1;
        public const uint CM_DRP_FRIENDLYNAME = 0xD;

        public const uint INPUT_MOUSE = 0;
        public const uint MOUSEEVENTF_MOVE = 0x0001;

        public static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr inBuffer, int inSize,
            IntPtr outBuffer, int outSize, IntPtr bytesReturned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "DeviceIoControl")]
        public static extern bool DeviceIoControlSync(SafeFileHandle device, uint code, byte[] inBuffer, int inSize,
            byte[] outBuffer, int outSize, out int bytesReturned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetOverlappedResult(SafeFileHandle device, IntPtr overlapped, out int transferred, bool wait);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelIoEx(SafeFileHandle device, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateEventW(IntPtr security, bool manualReset, bool initialState, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ResetEvent(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern int QueryDosDeviceW(string deviceName, StringBuilder targetPath, int max);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool WriteFile(SafeFileHandle file, byte[] buffer, int length, out int written, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string name, uint flags, uint access);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion,
            IntPtr arg, bool resume);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CancelWaitableTimer(IntPtr timer);

        [DllImport("kernel32.dll")]
        public static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint period);

        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint period);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint count, INPUT[] inputs, int size);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr icon);

        // SetupAPI
        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwnd, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInfo(IntPtr set, uint index, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr devInfo, ref Guid interfaceGuid,
            uint index, ref SP_DEVICE_INTERFACE_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SP_DEVICE_INTERFACE_DATA data,
            IntPtr detail, int detailSize, out int requiredSize, IntPtr devInfo);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwnd);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiOpenDeviceInfoW(IntPtr set, string instanceId, IntPtr hwnd, uint flags, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiSetClassInstallParamsW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_PROPCHANGE_PARAMS p, int size);

        [DllImport("setupapi.dll", SetLastError = true)]
        public static extern bool SetupDiCallClassInstaller(uint function, IntPtr set, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool SetupDiGetDeviceInstallParamsW(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS_W p);

        public const uint DI_NEEDRESTART = 0x80;
        public const uint DI_NEEDREBOOT = 0x100;
        public const uint CM_DRP_ADDRESS = 0x1D;

        // CfgMgr32
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int length, int flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Parent(out uint parent, uint devInst, int flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Child(out uint child, uint devInst, int flags);

        [DllImport("cfgmgr32.dll")]
        public static extern int CM_Get_Sibling(out uint sibling, uint devInst, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, int flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        public static extern int CM_Get_DevNode_Registry_PropertyW(uint devInst, uint property, out uint regType,
            byte[] buffer, ref int length, int flags);

        // HID
        [DllImport("hid.dll")]
        public static extern void HidD_GetHidGuid(out Guid guid);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetAttributes(SafeFileHandle device, ref HIDD_ATTRIBUTES attributes);

        [DllImport("hid.dll", SetLastError = true)]
        public static extern bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsed);

        [DllImport("hid.dll")]
        public static extern bool HidD_FreePreparsedData(IntPtr preparsed);

        [DllImport("hid.dll")]
        public static extern int HidP_GetCaps(IntPtr preparsed, ref HIDP_CAPS caps);

        public static uint CtlCode(uint deviceType, uint function, uint method, uint access)
        {
            return (deviceType << 16) | (access << 14) | (function << 2) | method;
        }
    }

    /// <summary>One OVERLAPPED + event + unmanaged buffer, reused for a series of IOCTLs on an overlapped handle.</summary>
    internal sealed class OverlappedIo : IDisposable
    {
        public readonly IntPtr Buffer;
        public readonly int BufferSize;
        public readonly IntPtr Overlapped;
        private readonly IntPtr _event;
        private bool _disposed;

        public OverlappedIo(int bufferSize)
        {
            BufferSize = bufferSize;
            Buffer = Marshal.AllocHGlobal(bufferSize);
            Overlapped = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(NativeOverlapped)));
            _event = Win32.CreateEventW(IntPtr.Zero, true, false, null);
            Clear();
        }

        public void Clear()
        {
            for (int i = 0; i < BufferSize; i++) Marshal.WriteByte(Buffer, i, 0);
        }

        public bool Ioctl(SafeFileHandle device, uint code, int inLength, int outLength, out int transferred, out int error)
        {
            var ov = new NativeOverlapped();
            ov.EventHandle = _event;
            Marshal.StructureToPtr(ov, Overlapped, false);
            Win32.ResetEvent(_event);

            transferred = 0;
            error = 0;
            bool ok = Win32.DeviceIoControl(device, code,
                inLength > 0 ? Buffer : IntPtr.Zero, inLength,
                outLength > 0 ? Buffer : IntPtr.Zero, outLength,
                IntPtr.Zero, Overlapped);
            if (!ok)
            {
                error = Marshal.GetLastWin32Error();
                if (error != Win32.ERROR_IO_PENDING) return false;
            }
            if (!Win32.GetOverlappedResult(device, Overlapped, out transferred, true))
            {
                error = Marshal.GetLastWin32Error();
                return false;
            }
            error = 0;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Marshal.FreeHGlobal(Buffer);
            Marshal.FreeHGlobal(Overlapped);
            Win32.CloseHandle(_event);
        }
    }

    /// <summary>Periodic high-resolution waitable timer (falls back to a 1 ms system timer resolution).</summary>
    internal sealed class HighResTimer : IDisposable
    {
        private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2;
        private const uint TIMER_ALL_ACCESS = 0x1F0003;
        private IntPtr _handle;
        private readonly bool _usedTimePeriod;

        public HighResTimer(int periodMs)
        {
            if (periodMs < 1) periodMs = 1;
            _handle = Win32.CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
            if (_handle == IntPtr.Zero)
            {
                Win32.timeBeginPeriod(1);
                _usedTimePeriod = true;
                _handle = Win32.CreateWaitableTimerExW(IntPtr.Zero, null, 0, TIMER_ALL_ACCESS);
            }
            long due = -10000L * periodMs;
            Win32.SetWaitableTimer(_handle, ref due, periodMs, IntPtr.Zero, IntPtr.Zero, false);
        }

        public void Wait()
        {
            Win32.WaitForSingleObject(_handle, 100);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero)
            {
                Win32.CancelWaitableTimer(_handle);
                Win32.CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
            if (_usedTimePeriod) Win32.timeEndPeriod(1);
        }
    }

    internal static class DeviceInterfaces
    {
        /// <summary>Device paths of all present devices exposing the given interface class.</summary>
        public static List<string> GetPaths(Guid interfaceGuid)
        {
            var result = new List<string>();
            IntPtr set = Win32.SetupDiGetClassDevsW(ref interfaceGuid, IntPtr.Zero, IntPtr.Zero,
                Win32.DIGCF_PRESENT | Win32.DIGCF_DEVICEINTERFACE);
            if (set == Win32.INVALID_HANDLE_VALUE) return result;
            try
            {
                var data = new SP_DEVICE_INTERFACE_DATA();
                data.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                for (uint i = 0; Win32.SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref interfaceGuid, i, ref data); i++)
                {
                    int required;
                    Win32.SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out required, IntPtr.Zero);
                    if (required <= 0) continue;
                    IntPtr detail = Marshal.AllocHGlobal(required);
                    try
                    {
                        // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W: 8 on x64, 6 on x86
                        Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                        if (Win32.SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, required, out required, IntPtr.Zero))
                            result.Add(Marshal.PtrToStringUni(new IntPtr(detail.ToInt64() + 4)));
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(detail);
                    }
                }
            }
            finally
            {
                Win32.SetupDiDestroyDeviceInfoList(set);
            }
            return result;
        }
    }
}
