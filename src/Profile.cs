using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RStickMouse
{
    /// <summary>
    /// Turns the whole setup on and off: hides the physical pad in HidHide, plugs the virtual pad,
    /// runs the mapper and watches for the pad being re-plugged. All HidHide changes are journaled
    /// to <see cref="HiddenState"/> before they are made, so a crash can always be undone.
    /// </summary>
    public sealed class Profile
    {
        private readonly object _gate = new object();
        private Settings _settings;
        private ViGEmClient _vigem;
        private X360Target _target;
        private Mapper _mapper;
        private Thread _watcher;
        private volatile bool _watchRun;
        private HiddenState _state;       // non-null while we have touched HidHide
        private readonly ManualResetEvent _watchWake = new ManualResetEvent(false);

        public Profile(Settings settings)
        {
            _settings = settings;
        }

        public bool Enabled { get; private set; }

        public Mapper Mapper
        {
            get { return _mapper; }
        }

        /// <summary>Description of what is hidden, for the UI.</summary>
        public string HiddenSummary { get; private set; }

        public void UpdateSettings(Settings s)
        {
            Settings old = _settings;
            _settings = s;
            Mapper m = _mapper;
            if (m == null) return;
            m.Settings = s;
            if (old.MouseOutput != s.MouseOutput)
            {
                IMouseOutput previous = m.ReplaceMouse(MouseOutputs.Create(s.MouseOutput));
                Thread.Sleep(5); // let the mapper finish a Move() that may be using the old backend
                if (previous != null) previous.Dispose();
                Log.Info("Mouse output: " + m.Mouse.Name);
            }
        }

        public bool Enable(out string error)
        {
            lock (_gate)
            {
                error = null;
                if (Enabled) return true;
                Settings s = _settings;
                try
                {
                    Log.Info("Enabling profile");
                    _vigem = ViGEmClient.Open();
                    List<int> slotsBefore = XInput.ConnectedSlots();

                    List<PhysicalPad> pads = new List<PhysicalPad>();
                    if (s.HidePhysical)
                    {
                        pads = SelectPads(DeviceTree.FindPhysicalPads(), s);
                        foreach (PhysicalPad p in pads) Log.Info("Physical pad: " + p + " -> hide " + string.Join(", ", p.HideIds));
                        HidePads(pads);
                    }
                    else
                    {
                        HiddenSummary = "скрытие выключено в настройках";
                    }

                    _target = new X360Target(_vigem);
                    _target.Connect();
                    int virtualSlot = _target.DetectUserIndex(slotsBefore, 2000);
                    Log.Info("Virtual pad slot: " + virtualSlot + " (slots before: " + string.Join(",", slotsBefore) + ")");

                    IMouseOutput mouse = MouseOutputs.Create(s.MouseOutput);
                    Log.Info("Mouse output: " + mouse.Name);
                    _mapper = new Mapper(_target, mouse, s, slotsBefore, virtualSlot);
                    _mapper.Start();

                    // Games that already opened the pad keep their handle until the device restarts.
                    foreach (PhysicalPad p in pads) DeviceTree.Restart(p.TopId);

                    Enabled = true;
                    _watchRun = true;
                    _watchWake.Reset();
                    _watcher = new Thread(WatchLoop);
                    _watcher.IsBackground = true;
                    _watcher.Name = "Device watcher";
                    _watcher.Start();
                    Log.Info("Profile enabled");
                    return true;
                }
                catch (Exception ex)
                {
                    Log.Error("Enable failed: " + ex);
                    error = ex.Message;
                    Teardown(true);
                    return false;
                }
            }
        }

        public void Disable(bool restartDevices)
        {
            lock (_gate)
            {
                if (!Enabled && _vigem == null && _state == null) return;
                Log.Info("Disabling profile");
                Teardown(restartDevices);
                Log.Info("Profile disabled");
            }
        }

        private void Teardown(bool restartDevices)
        {
            Enabled = false;
            _watchRun = false;
            _watchWake.Set();
            if (_watcher != null && _watcher != Thread.CurrentThread) _watcher.Join(3000);
            _watcher = null;

            if (_mapper != null)
            {
                _mapper.Stop();
                IMouseOutput m = _mapper.ReplaceMouse(null);
                if (m != null) m.Dispose();
                _mapper = null;
            }
            if (_target != null)
            {
                try { _target.Dispose(); }
                catch (Exception ex) { Log.Error("Target dispose: " + ex.Message); }
                _target = null;
            }
            if (_vigem != null)
            {
                _vigem.Dispose();
                _vigem = null;
            }
            if (_state != null)
            {
                try
                {
                    _state.Undo(restartDevices);
                    HiddenState.Delete();
                }
                catch (Exception ex)
                {
                    // keep the journal file: next start or --restore will retry
                    Log.Error("HidHide undo failed: " + ex);
                }
                _state = null;
            }
            HiddenSummary = null;
        }

        /// <summary>Adds the pads' device ids to HidHide's block list (journaled first) and turns hiding on.</summary>
        private List<PhysicalPad> HidePads(List<PhysicalPad> pads)
        {
            var newlyHidden = new List<PhysicalPad>();
            using (HidHideControl hh = HidHideControl.Open())
            {
                if (_state == null)
                {
                    _state = new HiddenState();
                    _state.PrevActive = hh.Active;
                    hh.EnsureApplicationAllowed(AppPaths.ExePath);
                }

                List<string> blocked = hh.GetBlockedInstanceIds();
                var blockedSet = new HashSet<string>(blocked, StringComparer.OrdinalIgnoreCase);
                var toAdd = new List<string>();
                foreach (PhysicalPad p in pads)
                {
                    bool any = false;
                    foreach (string id in p.HideIds)
                    {
                        if (blockedSet.Contains(id)) continue; // already blocked (by us earlier or by the user's own config)
                        toAdd.Add(id);
                        blockedSet.Add(id);
                        any = true;
                    }
                    if (any) newlyHidden.Add(p);
                    if (!_state.RestartIds.Contains(p.TopId, StringComparer.OrdinalIgnoreCase)) _state.RestartIds.Add(p.TopId);
                }

                _state.HiddenIds.AddRange(toAdd);
                _state.Save(); // journal before touching the driver

                if (toAdd.Count > 0) hh.SetBlockedInstanceIds(blocked.Concat(toAdd));
                if (pads.Count > 0 && !hh.Active) hh.Active = true;
            }
            HiddenSummary = pads.Count == 0
                ? "геймпад не найден, жду подключения"
                : string.Join("; ", pads.Select(p => p.Description));
            return newlyHidden;
        }

        /// <summary>Only the pad chosen in settings (empty choice = all physical pads).</summary>
        private static List<PhysicalPad> SelectPads(List<PhysicalPad> pads, Settings s)
        {
            if (string.IsNullOrEmpty(s.PadId)) return pads;
            return pads.Where(p => string.Equals(p.TopId, s.PadId, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Hides pads that show up later (receiver re-plugged into another port, second pad...).</summary>
        private void WatchLoop()
        {
            while (_watchRun)
            {
                if (_watchWake.WaitOne(2000)) break;
                if (!_watchRun || !_settings.HidePhysical || _state == null) continue;
                try
                {
                    List<PhysicalPad> pads = SelectPads(DeviceTree.FindPhysicalPads(), _settings);
                    var known = new HashSet<string>(_state.HiddenIds, StringComparer.OrdinalIgnoreCase);
                    bool hasNew = pads.Any(p => p.HideIds.Any(id => !known.Contains(id)));
                    if (!hasNew)
                    {
                        if (pads.Count > 0) HiddenSummary = string.Join("; ", pads.Select(p => p.Description));
                        continue;
                    }
                    List<PhysicalPad> newly;
                    if (!Monitor.TryEnter(_gate, 0)) continue; // enable/disable in progress, retry next round
                    try
                    {
                        if (!_watchRun || _state == null) break;
                        newly = HidePads(pads);
                    }
                    finally
                    {
                        Monitor.Exit(_gate);
                    }
                    foreach (PhysicalPad p in newly)
                    {
                        Log.Info("Newly connected pad hidden: " + p);
                        DeviceTree.Restart(p.TopId);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("Watcher: " + ex.Message);
                }
            }
        }
    }
}
