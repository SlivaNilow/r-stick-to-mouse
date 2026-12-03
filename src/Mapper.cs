using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace RStickMouse
{
    /// <summary>
    /// The real-time loop: physical pad (XInput) -> virtual X360 pad with the right stick zeroed,
    /// right stick -> relative mouse movement. Also forwards rumble back to the physical pad.
    /// </summary>
    public sealed class Mapper
    {
        private const double OuterDeadzone = 0.97;

        private readonly X360Target _target;
        private readonly List<int> _preferredSlots;
        private volatile IMouseOutput _mouse;
        private volatile Settings _settings;
        private volatile bool _mouseMode;
        private volatile bool _run;
        private Thread _thread;

        // telemetry for the UI
        public volatile int PhysicalSlot = -1;
        public volatile int VirtualSlot = -1;
        public volatile bool PadConnected;
        public volatile int RawRX;
        public volatile int RawRY;

        // rumble
        private readonly object _rumbleLock = new object();
        private byte _gameLarge, _gameSmall;
        private long[] _pulse;          // [on1, off1, on2, off2...] in stopwatch ticks
        private bool _pulseOn;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public Mapper(X360Target target, IMouseOutput mouse, Settings settings, IEnumerable<int> slotsBeforeVirtual, int virtualSlot)
        {
            _target = target;
            _mouse = mouse;
            _settings = settings;
            _mouseMode = settings.StartInMouseMode;
            _preferredSlots = new List<int>(slotsBeforeVirtual);
            VirtualSlot = virtualSlot;
            _target.Rumble += OnGameRumble;
        }

        public Settings Settings
        {
            get { return _settings; }
            set { _settings = value; }
        }

        public IMouseOutput Mouse
        {
            get { return _mouse; }
        }

        /// <summary>Swaps the mouse backend; returns the old one for disposal.</summary>
        public IMouseOutput ReplaceMouse(IMouseOutput mouse)
        {
            IMouseOutput old = _mouse;
            _mouse = mouse;
            return old;
        }

        public bool MouseMode
        {
            get { return _mouseMode; }
            set
            {
                if (_mouseMode == value) return;
                _mouseMode = value;
                Log.Info("Right stick mode: " + (value ? "mouse" : "stick"));
                StartPulse(value ? 1 : 2);
            }
        }

        public void Start()
        {
            _run = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "Mapper";
            _thread.Priority = ThreadPriority.Highest;
            _thread.Start();
        }

        public void Stop()
        {
            _run = false;
            if (_thread != null && !_thread.Join(2000)) Log.Error("Mapper thread did not stop in time");
            _thread = null;
            _target.Rumble -= OnGameRumble;
            XInput.SetVibration(PhysicalSlot, 0, 0);
        }

        private void Loop()
        {
            double freq = Stopwatch.Frequency;
            HighResTimer timer = null;
            int timerHz = 0;
            long lastTicks = _clock.ElapsedTicks;
            long startTicks = lastTicks;
            long nextSlotScan = 0, nextVirtualQuery = 0;
            double accX = 0, accY = 0;
            var lastSent = new XInputGamepad();
            bool haveSent = false;
            bool comboHeld = false;
            ushort suppress = 0;

            try
            {
                while (_run)
                {
                    Settings s = _settings;
                    int hz = Math.Max(125, Math.Min(1000, s.PollHz));
                    if (hz != timerHz)
                    {
                        if (timer != null) timer.Dispose();
                        timer = new HighResTimer(Math.Max(1, 1000 / hz));
                        timerHz = hz;
                    }
                    timer.Wait();

                    long now = _clock.ElapsedTicks;
                    double dt = (now - lastTicks) / freq;
                    lastTicks = now;
                    if (dt > 0.05) dt = 0.05;

                    if (VirtualSlot < 0 && now >= nextVirtualQuery)
                    {
                        VirtualSlot = _target.GetUserIndex();
                        nextVirtualQuery = now + (long)(0.2 * freq);
                        if (VirtualSlot >= 0) Log.Info("Virtual pad is XInput slot " + VirtualSlot);
                    }

                    UpdatePulse(now);

                    // ---- read the physical pad
                    XInputState st = new XInputState();
                    int slot = PhysicalSlot;
                    bool ok = slot >= 0 && slot != VirtualSlot && XInput.TryGetState(slot, out st);
                    if (!ok)
                    {
                        if (slot >= 0)
                        {
                            Log.Info("Physical pad lost on slot " + slot);
                            PhysicalSlot = -1;
                        }
                        if (now >= nextSlotScan)
                        {
                            nextSlotScan = now + (long)(0.5 * freq);
                            bool trustPreferred = (now - startTicks) / freq > 3.0;
                            slot = FindPhysicalSlot(trustPreferred);
                            if (slot >= 0)
                            {
                                PhysicalSlot = slot;
                                Log.Info("Physical pad found on XInput slot " + slot);
                                ok = XInput.TryGetState(slot, out st);
                                ApplyVibration();
                            }
                        }
                    }
                    PadConnected = ok;

                    if (!ok)
                    {
                        accX = accY = 0;
                        if (!haveSent || !IsNeutral(lastSent))
                        {
                            var neutral = new XInputGamepad();
                            if (_target.Submit(neutral))
                            {
                                lastSent = neutral;
                                haveSent = true;
                            }
                        }
                        continue;
                    }

                    XInputGamepad g = st.Gamepad;
                    RawRX = g.ThumbRX;
                    RawRY = g.ThumbRY;

                    // ---- toggle combo: switch the right stick between mouse and normal stick
                    ushort combo = s.ComboMask;
                    if (combo != 0)
                    {
                        bool all = (g.Buttons & combo) == combo;
                        if (all && !comboHeld)
                        {
                            comboHeld = true;
                            suppress = combo; // hide the combo from the game until the buttons are released
                            MouseMode = !_mouseMode;
                        }
                        else if (!all)
                        {
                            comboHeld = false;
                        }
                    }
                    if (suppress != 0)
                    {
                        suppress = (ushort)(suppress & g.Buttons);
                        g.Buttons = (ushort)(g.Buttons & ~suppress);
                    }

                    // ---- right stick -> mouse / blocked. _mouseMode is the quick toggle (combo, tray):
                    // when it is off the right stick goes to the game untouched.
                    if (_mouseMode && s.MouseEmulation)
                    {
                        int dx, dy;
                        ComputeMouse(g.ThumbRX, g.ThumbRY, s, dt, ref accX, ref accY, out dx, out dy);
                        if (dx != 0 || dy != 0)
                        {
                            IMouseOutput m = _mouse;
                            if (m != null) m.Move(dx, dy);
                        }
                    }
                    else
                    {
                        accX = accY = 0;
                    }
                    if (_mouseMode && s.BlockRightStick)
                    {
                        g.ThumbRX = 0;
                        g.ThumbRY = 0;
                    }

                    if (!haveSent || !SameReport(g, lastSent))
                    {
                        if (_target.Submit(g))
                        {
                            lastSent = g;
                            haveSent = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("Mapper loop crashed: " + ex);
            }
            finally
            {
                if (timer != null) timer.Dispose();
                try { _target.Submit(new XInputGamepad()); }
                catch { }
                PadConnected = false;
            }
        }

        private int FindPhysicalSlot(bool trustPreferredWithoutVirtual)
        {
            int v = VirtualSlot;
            if (v < 0)
            {
                // We don't know yet which slot is our own virtual pad. Reading the wrong one would
                // feed our output back into itself, so only guess after a grace period.
                if (!trustPreferredWithoutVirtual) return -1;
                foreach (int p in _preferredSlots)
                    if (XInput.IsConnected(p)) return p;
                return -1;
            }
            foreach (int p in _preferredSlots)
                if (p != v && XInput.IsConnected(p)) return p;
            for (int i = 0; i < XInput.MaxSlots; i++)
                if (i != v && XInput.IsConnected(i)) return i;
            return -1;
        }

        /// <summary>Stick position -> mouse counts for this tick, with radial deadzone, curve and sub-pixel accumulation.</summary>
        public static void ComputeMouse(short rx, short ry, Settings s, double dt,
            ref double accX, ref double accY, out int dx, out int dy)
        {
            dx = 0;
            dy = 0;
            double x = Math.Max(-1.0, rx / 32767.0);
            double y = Math.Max(-1.0, ry / 32767.0);
            double mag = Math.Sqrt(x * x + y * y);
            double dz = s.Deadzone;
            if (mag <= dz || mag < 1e-6)
            {
                accX = 0;
                accY = 0;
                return;
            }
            double t = (mag - dz) / Math.Max(1e-6, OuterDeadzone - dz);
            if (t > 1) t = 1;
            double speed = Math.Pow(t, s.Curve);
            double vx = x / mag * speed * s.SpeedX;
            double vy = -y / mag * speed * s.SpeedY; // stick up (+Y) moves the mouse up (screen -Y)
            if (s.InvertY) vy = -vy;

            accX += vx * dt;
            accY += vy * dt;
            dx = (int)accX; // truncate toward zero, keep the fraction for the next tick
            dy = (int)accY;
            accX -= dx;
            accY -= dy;
        }

        private static bool SameReport(XInputGamepad a, XInputGamepad b)
        {
            return a.Buttons == b.Buttons && a.LeftTrigger == b.LeftTrigger && a.RightTrigger == b.RightTrigger &&
                   a.ThumbLX == b.ThumbLX && a.ThumbLY == b.ThumbLY && a.ThumbRX == b.ThumbRX && a.ThumbRY == b.ThumbRY;
        }

        private static bool IsNeutral(XInputGamepad g)
        {
            return SameReport(g, new XInputGamepad());
        }

        // ---------------------------------------------------------------- rumble

        private void OnGameRumble(byte large, byte small)
        {
            lock (_rumbleLock)
            {
                _gameLarge = large;
                _gameSmall = small;
                if (!_pulseOn) ApplyVibration();
            }
        }

        private void ApplyVibration()
        {
            lock (_rumbleLock)
            {
                XInput.SetVibration(PhysicalSlot, (ushort)(_gameLarge * 257), (ushort)(_gameSmall * 257));
            }
        }

        /// <summary>Short buzz on the physical pad as feedback for the mode toggle: 1 = mouse, 2 = stick.</summary>
        private void StartPulse(int count)
        {
            long f = Stopwatch.Frequency;
            long now = _clock.ElapsedTicks;
            var p = new List<long>();
            for (int i = 0; i < count; i++)
            {
                long on = now + i * (f * 200 / 1000);
                p.Add(on);
                p.Add(on + f * 90 / 1000);
            }
            lock (_rumbleLock) _pulse = p.ToArray();
        }

        private void UpdatePulse(long now)
        {
            lock (_rumbleLock)
            {
                if (_pulse == null) return;
                bool on = false;
                for (int i = 0; i + 1 < _pulse.Length; i += 2)
                    if (now >= _pulse[i] && now < _pulse[i + 1]) on = true;
                bool finished = now >= _pulse[_pulse.Length - 1];
                if (on != _pulseOn)
                {
                    _pulseOn = on;
                    if (on) XInput.SetVibration(PhysicalSlot, 30000, 30000);
                    else ApplyVibration();
                }
                if (finished)
                {
                    _pulse = null;
                    if (_pulseOn)
                    {
                        _pulseOn = false;
                        ApplyVibration();
                    }
                }
            }
        }
    }
}
