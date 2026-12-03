using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RStickMouse
{
    public sealed class TrayApp : ApplicationContext
    {
        private readonly NotifyIcon _icon;
        private readonly ToolStripMenuItem _miEnable, _miMouseMode;
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly SynchronizationContext _ui;
        private readonly Profile _profile;
        private Settings _settings;
        private SettingsForm _settingsForm;
        private SetupForm _setupForm;
        private volatile bool _busy;
        private string _lastError;
        private TrayState _shownState = (TrayState)(-1);

        public TrayApp(bool autostart)
        {
            _ui = new WindowsFormsSynchronizationContext();
            _settings = Settings.Load();
            _profile = new Profile(_settings);

            var menu = new ContextMenuStrip();
            _miEnable = new ToolStripMenuItem("Включить профиль", null, (s, e) => SetEnabled(!_profile.Enabled));
            _miEnable.Font = new System.Drawing.Font(_miEnable.Font, System.Drawing.FontStyle.Bold);
            _miMouseMode = new ToolStripMenuItem("Правый стик = мышь", null, (s, e) => ToggleMouseMode());
            menu.Items.Add(_miEnable);
            menu.Items.Add(_miMouseMode);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Настройки…", null, (s, e) => ShowSettings());
            menu.Items.Add("Установка драйверов…", null, (s, e) => ShowSetup());
            menu.Items.Add("Открыть журнал", null, (s, e) => OpenLog());
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Вернуть геймпад играм (аварийно)", null, (s, e) => EmergencyRestore());
            menu.Items.Add("Выход", null, (s, e) => ExitApp());
            menu.Opening += (s, e) => UpdateUi();

            _icon = new NotifyIcon();
            _icon.ContextMenuStrip = menu;
            _icon.Icon = TrayIcons.Get(TrayState.Off);
            _icon.Text = "RStickMouse";
            _icon.Visible = true;
            _icon.MouseDoubleClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) SetEnabled(!_profile.Enabled);
            };

            _uiTimer = new System.Windows.Forms.Timer();
            _uiTimer.Interval = 300;
            _uiTimer.Tick += (s, e) => UpdateUi();
            _uiTimer.Start();

            SystemEvents.SessionEnding += OnSessionEnding;

            // Startup: undo leftovers of a crash, check drivers, optionally enable.
            string restored = HiddenState.RestoreFromFile();
            if (restored != null) Balloon("Восстановление после сбоя", restored, ToolTipIcon.Warning);

            bool missing = !DriverSetup.IsReady(DriverSetup.ViGEm) ||
                           (_settings.HidePhysical && !DriverSetup.IsReady(DriverSetup.HidHide));
            if (missing)
            {
                _ui.Post(_ => ShowSetup(), null);
            }
            else if (_settings.EnableOnStart)
            {
                SetEnabled(true);
            }
            else if (!autostart)
            {
                Balloon("RStickMouse запущен", "Двойной клик по значку — включить профиль. Правый клик — меню.", ToolTipIcon.Info);
            }
            UpdateUi();
        }

        private void SetEnabled(bool on)
        {
            if (_busy) return;
            _busy = true;
            UpdateUi();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string error = null;
                bool ok = true;
                try
                {
                    if (on) ok = _profile.Enable(out error);
                    else _profile.Disable(true);
                }
                catch (Exception ex)
                {
                    ok = false;
                    error = ex.Message;
                    Log.Error("SetEnabled: " + ex);
                }
                _ui.Post(__ =>
                {
                    _busy = false;
                    _lastError = ok ? null : error;
                    if (!ok) Balloon("Не удалось включить", error, ToolTipIcon.Error);
                    UpdateUi();
                }, null);
            });
        }

        private void ToggleMouseMode()
        {
            Mapper m = _profile.Mapper;
            if (m != null) m.MouseMode = !m.MouseMode;
            UpdateUi();
        }

        private void UpdateUi()
        {
            Mapper m = _profile.Mapper;
            bool enabled = _profile.Enabled;
            TrayState state;
            string tip;
            if (_busy)
            {
                state = TrayState.Waiting;
                tip = "RStickMouse: подождите…";
            }
            else if (!enabled)
            {
                state = _lastError != null ? TrayState.Error : TrayState.Off;
                tip = _lastError != null ? "RStickMouse: ошибка (см. журнал)" : "RStickMouse: выключен";
            }
            else if (m == null || !m.PadConnected)
            {
                state = TrayState.Waiting;
                tip = "RStickMouse: жду геймпад";
            }
            else if (m.MouseMode)
            {
                state = TrayState.Mouse;
                tip = "RStickMouse: правый стик = мышь";
            }
            else
            {
                state = TrayState.Stick;
                tip = "RStickMouse: правый стик = стик";
            }

            if (state != _shownState)
            {
                _icon.Icon = TrayIcons.Get(state);
                _shownState = state;
            }
            if (_icon.Text != tip) _icon.Text = tip;

            _miEnable.Text = _busy ? "Подождите…" : enabled ? "Выключить профиль" : "Включить профиль";
            _miEnable.Enabled = !_busy;
            _miMouseMode.Enabled = enabled && m != null;
            _miMouseMode.Checked = m != null && m.MouseMode;
        }

        private void ShowSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.Activate();
                return;
            }
            _settingsForm = new SettingsForm(_profile, _settings);
            _settingsForm.SettingsChanged += s =>
            {
                _settings = s;
                _profile.UpdateSettings(s);
            };
            _settingsForm.RestoreRequested += EmergencyRestore;
            _settingsForm.FormClosed += (s, e) => _settingsForm = null;
            _settingsForm.Show();
            _settingsForm.Activate();
        }

        private void ShowSetup()
        {
            if (_setupForm != null && !_setupForm.IsDisposed)
            {
                _setupForm.Activate();
                return;
            }
            _setupForm = new SetupForm();
            _setupForm.FormClosed += (s, e) =>
            {
                _setupForm = null;
                if (!_profile.Enabled && _settings.EnableOnStart && DriverSetup.IsReady(DriverSetup.ViGEm)) SetEnabled(true);
            };
            _setupForm.Show();
            _setupForm.Activate();
        }

        private void OpenLog()
        {
            try { Process.Start("notepad.exe", "\"" + AppPaths.LogFile + "\""); }
            catch (Exception ex) { Balloon("Журнал", ex.Message, ToolTipIcon.Error); }
        }

        private void EmergencyRestore()
        {
            if (_busy) return;
            _busy = true;
            UpdateUi();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                try
                {
                    if (_profile.Enabled) _profile.Disable(true);
                    msg = HiddenState.RestoreFromFile() ?? "Программа ничего не прятала — геймпад и так виден играм.";
                }
                catch (Exception ex)
                {
                    msg = ex.Message;
                }
                _ui.Post(__ =>
                {
                    _busy = false;
                    Balloon("Геймпад", msg, ToolTipIcon.Info);
                    UpdateUi();
                }, null);
            });
        }

        private void Balloon(string title, string text, ToolTipIcon icon)
        {
            if (string.IsNullOrEmpty(text)) text = title;
            _icon.ShowBalloonTip(4000, title, text, icon);
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Log.Info("Session ending");
            try { _profile.Disable(false); }
            catch (Exception ex) { Log.Error("Disable on session end: " + ex.Message); }
        }

        /// <summary>Last-chance cleanup from unhandled exception handlers.</summary>
        public void EmergencyShutdown()
        {
            try { _profile.Disable(true); }
            catch { }
        }

        private void ExitApp()
        {
            _uiTimer.Stop();
            _icon.Text = "RStickMouse: выход…";
            try { _profile.Disable(true); }
            catch (Exception ex) { Log.Error("Disable on exit: " + ex); }
            SystemEvents.SessionEnding -= OnSessionEnding;
            _icon.Visible = false;
            _icon.Dispose();
            ExitThread();
        }
    }
}
