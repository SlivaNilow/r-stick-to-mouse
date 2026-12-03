using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RStickMouse
{
    public interface IMouseOutput : IDisposable
    {
        string Name { get; }
        bool Move(int dx, int dy);
    }

    public static class MouseOutputs
    {
        public static IMouseOutput Create(string mode)
        {
            if (mode == MouseOutputMode.FakerInput || mode == MouseOutputMode.Auto)
            {
                FakerInputMouse f = FakerInputMouse.TryOpen();
                if (f != null) return f;
                if (mode == MouseOutputMode.FakerInput)
                    Log.Error("FakerInput selected but its device was not found, falling back to SendInput");
            }
            return new SendInputMouse();
        }
    }

    /// <summary>Standard Windows input injection. Works for regular and (since the app runs elevated) admin windows.</summary>
    public sealed class SendInputMouse : IMouseOutput
    {
        private readonly INPUT[] _input = new INPUT[1];
        private readonly int _size = Marshal.SizeOf(typeof(INPUT));

        public string Name { get { return "SendInput"; } }

        public bool Move(int dx, int dy)
        {
            _input[0].type = Win32.INPUT_MOUSE;
            _input[0].mi.dx = dx;
            _input[0].mi.dy = dy;
            _input[0].mi.mouseData = 0;
            _input[0].mi.dwFlags = Win32.MOUSEEVENTF_MOVE;
            _input[0].mi.time = 0;
            _input[0].mi.dwExtraInfo = IntPtr.Zero;
            return Win32.SendInput(1, _input, _size) == 1;
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Virtual HID mouse from the FakerInput driver (Ryochan7/FakerInput). Looks like real hardware to games,
    /// so it also works where synthetic SendInput events are ignored (some anti-cheats).
    /// Protocol: write a vendor "control" output report (id 0x40) wrapping a relative-mouse report (id 0x03).
    /// </summary>
    public sealed class FakerInputMouse : IMouseOutput
    {
        private const ushort Vid = 0xFE0F;
        private const ushort Pid = 0x00FF;
        private const byte ReportIdControl = 0x40;
        private const byte ReportIdRelativeMouse = 0x03;
        private const int RelativeMouseReportSize = 8;

        private readonly SafeFileHandle _handle;
        private readonly byte[] _buffer;

        private FakerInputMouse(SafeFileHandle handle, int reportLength)
        {
            _handle = handle;
            // HID writes must be exactly OutputReportByteLength (report id + 64 bytes for FakerInput)
            _buffer = new byte[reportLength > 0 ? reportLength : 65];
        }

        public string Name { get { return "FakerInput"; } }

        public static bool IsPresent()
        {
            string path = FindControlCollection();
            return path != null;
        }

        public static FakerInputMouse TryOpen()
        {
            int reportLength;
            string path = FindControlCollection(out reportLength);
            if (path == null) return null;
            SafeFileHandle h = Win32.CreateFileW(path, Win32.GENERIC_READ | Win32.GENERIC_WRITE,
                Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING, 0, IntPtr.Zero);
            if (h.IsInvalid)
            {
                Log.Error("FakerInput: cannot open control collection, code " + Marshal.GetLastWin32Error());
                return null;
            }
            Log.Info("FakerInput: using virtual mouse");
            return new FakerInputMouse(h, reportLength);
        }

        private static string FindControlCollection()
        {
            int unused;
            return FindControlCollection(out unused);
        }

        private static string FindControlCollection(out int outputReportLength)
        {
            outputReportLength = 0;
            Guid hidGuid;
            Win32.HidD_GetHidGuid(out hidGuid);
            foreach (string path in DeviceInterfaces.GetPaths(hidGuid))
            {
                using (SafeFileHandle h = Win32.CreateFileW(path, 0, Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE,
                           IntPtr.Zero, Win32.OPEN_EXISTING, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) continue;
                    var attr = new HIDD_ATTRIBUTES();
                    attr.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                    if (!Win32.HidD_GetAttributes(h, ref attr) || attr.VendorID != Vid || attr.ProductID != Pid) continue;
                    IntPtr preparsed;
                    if (!Win32.HidD_GetPreparsedData(h, out preparsed)) continue;
                    try
                    {
                        var caps = new HIDP_CAPS();
                        caps.Reserved = new ushort[17];
                        Win32.HidP_GetCaps(preparsed, ref caps);
                        if (caps.UsagePage == 0xFF00 && caps.Usage == 0x01)
                        {
                            outputReportLength = caps.OutputReportByteLength;
                            return path;
                        }
                    }
                    finally
                    {
                        Win32.HidD_FreePreparsedData(preparsed);
                    }
                }
            }
            return null;
        }

        public bool Move(int dx, int dy)
        {
            if (dx > 32767) dx = 32767;
            if (dx < -32767) dx = -32767;
            if (dy > 32767) dy = 32767;
            if (dy < -32767) dy = -32767;
            Array.Clear(_buffer, 0, _buffer.Length);
            _buffer[0] = ReportIdControl;
            _buffer[1] = RelativeMouseReportSize;
            _buffer[2] = ReportIdRelativeMouse;
            _buffer[3] = 0; // buttons
            _buffer[4] = (byte)(dx & 0xFF);
            _buffer[5] = (byte)((dx >> 8) & 0xFF);
            _buffer[6] = (byte)(dy & 0xFF);
            _buffer[7] = (byte)((dy >> 8) & 0xFF);
            int written;
            return Win32.WriteFile(_handle, _buffer, _buffer.Length, out written, IntPtr.Zero);
        }

        public void Dispose()
        {
            _handle.Dispose();
        }
    }
}
