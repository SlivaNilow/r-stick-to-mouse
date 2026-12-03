using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace RStickMouse
{
    /// <summary>
    /// Minimal ViGEmBus client (Xbox 360 target only), talking to the bus driver directly.
    /// Protocol follows nefarius/ViGEmClient: include/ViGEm/km/BusShared.h and src/ViGEmClient.cpp.
    /// </summary>
    public sealed class ViGEmClient : IDisposable
    {
        public static readonly Guid BusInterface = new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");

        private const uint FILE_DEVICE_BUS_EXTENDER = 0x2A;
        private const uint METHOD_BUFFERED = 0;
        private const uint FILE_READ_DATA = 1;
        private const uint FILE_WRITE_DATA = 2;
        private const uint IOCTL_VIGEM_BASE = 0x801;
        private const int VIGEM_COMMON_VERSION = 0x0001;

        internal static readonly uint IOCTL_PLUGIN_TARGET = W(IOCTL_VIGEM_BASE + 0x000);
        internal static readonly uint IOCTL_UNPLUG_TARGET = W(IOCTL_VIGEM_BASE + 0x001);
        internal static readonly uint IOCTL_CHECK_VERSION = W(IOCTL_VIGEM_BASE + 0x002);
        internal static readonly uint IOCTL_WAIT_DEVICE_READY = W(IOCTL_VIGEM_BASE + 0x003);
        internal static readonly uint IOCTL_XUSB_REQUEST_NOTIFICATION = RW(IOCTL_VIGEM_BASE + 0x200);
        internal static readonly uint IOCTL_XUSB_SUBMIT_REPORT = W(IOCTL_VIGEM_BASE + 0x201);
        internal static readonly uint IOCTL_XUSB_GET_USER_INDEX = RW(IOCTL_VIGEM_BASE + 0x206);

        private static uint W(uint fn)
        {
            return Win32.CtlCode(FILE_DEVICE_BUS_EXTENDER, fn, METHOD_BUFFERED, FILE_WRITE_DATA);
        }

        private static uint RW(uint fn)
        {
            return Win32.CtlCode(FILE_DEVICE_BUS_EXTENDER, fn, METHOD_BUFFERED, FILE_WRITE_DATA | FILE_READ_DATA);
        }

        internal SafeFileHandle Handle { get; private set; }

        private ViGEmClient(SafeFileHandle handle)
        {
            Handle = handle;
        }

        public static bool IsBusPresent()
        {
            return DeviceInterfaces.GetPaths(BusInterface).Count > 0;
        }

        public static ViGEmClient Open()
        {
            List<string> paths = DeviceInterfaces.GetPaths(BusInterface);
            if (paths.Count == 0)
                throw new InvalidOperationException("Драйвер ViGEmBus не найден. Установи его в окне «Установка драйверов».");

            int lastError = 0;
            foreach (string path in paths)
            {
                SafeFileHandle h = Win32.CreateFileW(path, Win32.GENERIC_READ | Win32.GENERIC_WRITE,
                    Win32.FILE_SHARE_READ | Win32.FILE_SHARE_WRITE, IntPtr.Zero, Win32.OPEN_EXISTING,
                    Win32.FILE_ATTRIBUTE_NORMAL | Win32.FILE_FLAG_NO_BUFFERING | Win32.FILE_FLAG_WRITE_THROUGH | Win32.FILE_FLAG_OVERLAPPED,
                    IntPtr.Zero);
                if (h.IsInvalid)
                {
                    lastError = Marshal.GetLastWin32Error();
                    continue;
                }

                using (var io = new OverlappedIo(8))
                {
                    Marshal.WriteInt32(io.Buffer, 0, 8);
                    Marshal.WriteInt32(io.Buffer, 4, VIGEM_COMMON_VERSION);
                    int transferred, err;
                    if (io.Ioctl(h, IOCTL_CHECK_VERSION, 8, 0, out transferred, out err))
                        return new ViGEmClient(h);
                    lastError = err;
                }
                h.Dispose();
            }
            throw new InvalidOperationException("Не удалось подключиться к ViGEmBus (код " + lastError + "). Переустанови драйвер.");
        }

        public void Dispose()
        {
            if (Handle != null && !Handle.IsInvalid) Handle.Dispose();
        }
    }

    /// <summary>A virtual Xbox 360 controller plugged into ViGEmBus.</summary>
    public sealed class X360Target : IDisposable
    {
        private const int MaxSerial = 16;
        private readonly ViGEmClient _client;
        private readonly OverlappedIo _submitIo = new OverlappedIo(20);
        private readonly object _submitLock = new object();
        private OverlappedIo _notifyIo;
        private Thread _notifyThread;
        private volatile bool _stopping;
        private int _serial;

        /// <summary>Raised from a background thread when the game changes rumble: (large motor, small motor), 0..255.</summary>
        public event Action<byte, byte> Rumble;

        public X360Target(ViGEmClient client)
        {
            _client = client;
        }

        public int Serial { get { return _serial; } }

        public void Connect()
        {
            int lastError = 0;
            using (var plug = new OverlappedIo(16))
            using (var wait = new OverlappedIo(8))
            {
                for (int serial = 1; serial <= MaxSerial; serial++)
                {
                    plug.Clear();
                    Marshal.WriteInt32(plug.Buffer, 0, 16);      // Size
                    Marshal.WriteInt32(plug.Buffer, 4, serial);  // SerialNo
                    Marshal.WriteInt32(plug.Buffer, 8, 0);       // TargetType = Xbox360Wired
                    Marshal.WriteInt16(plug.Buffer, 12, unchecked((short)0x045E)); // VendorId
                    Marshal.WriteInt16(plug.Buffer, 14, unchecked((short)0x028E)); // ProductId
                    int transferred, err;
                    if (!plug.Ioctl(_client.Handle, ViGEmClient.IOCTL_PLUGIN_TARGET, 16, 0, out transferred, out err))
                    {
                        lastError = err; // serial taken (e.g. by another ViGEm app) - try the next one
                        continue;
                    }

                    Marshal.WriteInt32(wait.Buffer, 0, 8);
                    Marshal.WriteInt32(wait.Buffer, 4, serial);
                    if (wait.Ioctl(_client.Handle, ViGEmClient.IOCTL_WAIT_DEVICE_READY, 8, 0, out transferred, out err)
                        || err == Win32.ERROR_INVALID_PARAMETER) // pre-1.17 bus: IOCTL not supported, device is fine
                    {
                        _serial = serial;
                        StartNotifications();
                        Log.Info("ViGEm: virtual X360 plugged in, serial " + serial);
                        return;
                    }

                    Unplug(serial);
                    throw new InvalidOperationException("ViGEmBus: виртуальный геймпад не перешёл в рабочее состояние (код " + err + ").");
                }
            }
            throw new InvalidOperationException("ViGEmBus: не удалось создать виртуальный геймпад (код " + lastError + ").");
        }

        public bool Submit(XInputGamepad g)
        {
            if (_serial == 0) return false;
            lock (_submitLock)
            {
                IntPtr b = _submitIo.Buffer;
                Marshal.WriteInt32(b, 0, 20);
                Marshal.WriteInt32(b, 4, _serial);
                Marshal.WriteInt16(b, 8, unchecked((short)g.Buttons));
                Marshal.WriteByte(b, 10, g.LeftTrigger);
                Marshal.WriteByte(b, 11, g.RightTrigger);
                Marshal.WriteInt16(b, 12, g.ThumbLX);
                Marshal.WriteInt16(b, 14, g.ThumbLY);
                Marshal.WriteInt16(b, 16, g.ThumbRX);
                Marshal.WriteInt16(b, 18, g.ThumbRY);
                int transferred, err;
                return _submitIo.Ioctl(_client.Handle, ViGEmClient.IOCTL_XUSB_SUBMIT_REPORT, 20, 0, out transferred, out err);
            }
        }

        /// <summary>XInput slot (0..3) the virtual pad got, or -1 if not assigned yet.</summary>
        public int GetUserIndex()
        {
            if (_serial == 0) return -1;
            using (var io = new OverlappedIo(12))
            {
                Marshal.WriteInt32(io.Buffer, 0, 12);
                Marshal.WriteInt32(io.Buffer, 4, _serial);
                Marshal.WriteInt32(io.Buffer, 8, -1);
                int transferred, err;
                if (!io.Ioctl(_client.Handle, ViGEmClient.IOCTL_XUSB_GET_USER_INDEX, 12, 12, out transferred, out err))
                    return -1;
                int idx = Marshal.ReadInt32(io.Buffer, 8);
                return idx >= 0 && idx < XInput.MaxSlots ? idx : -1;
            }
        }

        /// <summary>
        /// Finds which XInput slot is ours. The bus only knows the index once XInput has talked to the
        /// new device, so poll XInput and also accept "the one slot that was not there before plugging".
        /// </summary>
        public int DetectUserIndex(ICollection<int> slotsBeforePlug, int timeoutMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                List<int> now = XInput.ConnectedSlots(); // also makes XInput open the new device
                int idx = GetUserIndex();
                if (idx >= 0) return idx;
                var added = new List<int>();
                foreach (int s in now)
                    if (!slotsBeforePlug.Contains(s)) added.Add(s);
                if (added.Count == 1 && sw.ElapsedMilliseconds > 300) return added[0];
                Thread.Sleep(50);
            }
            return -1;
        }

        private void StartNotifications()
        {
            _notifyIo = new OverlappedIo(12);
            _notifyThread = new Thread(NotificationLoop);
            _notifyThread.IsBackground = true;
            _notifyThread.Name = "ViGEm rumble";
            _notifyThread.Start();
        }

        private void NotificationLoop()
        {
            int serial = _serial;
            while (!_stopping)
            {
                _notifyIo.Clear();
                Marshal.WriteInt32(_notifyIo.Buffer, 0, 12);
                Marshal.WriteInt32(_notifyIo.Buffer, 4, serial);
                int transferred, err;
                if (_notifyIo.Ioctl(_client.Handle, ViGEmClient.IOCTL_XUSB_REQUEST_NOTIFICATION, 12, 12, out transferred, out err))
                {
                    byte large = Marshal.ReadByte(_notifyIo.Buffer, 8);
                    byte small = Marshal.ReadByte(_notifyIo.Buffer, 9);
                    var handler = Rumble;
                    if (handler != null && !_stopping)
                    {
                        try { handler(large, small); }
                        catch (Exception ex) { Log.Error("Rumble handler: " + ex.Message); }
                    }
                    continue;
                }
                if (_stopping || err == Win32.ERROR_OPERATION_ABORTED || err == Win32.ERROR_ACCESS_DENIED) break;
                Thread.Sleep(100);
            }
        }

        private void Unplug(int serial)
        {
            using (var io = new OverlappedIo(8))
            {
                Marshal.WriteInt32(io.Buffer, 0, 8);
                Marshal.WriteInt32(io.Buffer, 4, serial);
                int transferred, err;
                if (!io.Ioctl(_client.Handle, ViGEmClient.IOCTL_UNPLUG_TARGET, 8, 0, out transferred, out err))
                    Log.Error("ViGEm: unplug failed, code " + err);
            }
        }

        public void Dispose()
        {
            _stopping = true;
            if (_notifyThread != null)
            {
                Win32.CancelIoEx(_client.Handle, _notifyIo.Overlapped);
                if (_notifyThread.Join(2000))
                    _notifyIo.Dispose(); // only free the buffer once the pending IOCTL is surely finished
                _notifyThread = null;
            }
            if (_serial != 0)
            {
                Unplug(_serial);
                Log.Info("ViGEm: virtual X360 unplugged, serial " + _serial);
                _serial = 0;
            }
            lock (_submitLock) _submitIo.Dispose();
        }
    }
}
