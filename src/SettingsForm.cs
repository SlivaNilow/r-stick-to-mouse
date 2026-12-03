using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace RStickMouse
{
    public sealed class SettingsForm : Form
    {
        private readonly Profile _profile;
        private readonly Settings _original;
        private Settings _edit;
        private bool _loading;

        private TrackBar _speedX, _speedY, _deadzone, _curve;
        private Label _speedXVal, _speedYVal, _deadzoneVal, _curveVal;
        private CheckBox _invertY, _hide, _enableOnStart, _autostart, _startMouse, _mouseEmu, _blockStick;
        private ComboBox _poll, _combo, _output, _pad;

        private sealed class PadItem
        {
            public string Id;
            public string Title;

            public override string ToString()
            {
                return Title;
            }
        }
        private Panel _preview;
        private Label _status;
        private readonly Timer _timer;

        /// <summary>Raised with the new settings whenever the user changes something (live apply).</summary>
        public event Action<Settings> SettingsChanged;

        /// <summary>The user asked to give the real pad back to games (emergency restore).</summary>
        public event Action RestoreRequested;

        public SettingsForm(Profile profile, Settings current)
        {
            _profile = profile;
            _original = current.Clone();
            _edit = current.Clone();

            Text = "RStickMouse — настройки";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = TrayIcons.AppIcon;

            var outer = new TableLayoutPanel();
            outer.ColumnCount = 2;
            outer.AutoSize = true;
            outer.Padding = new Padding(12);
            outer.Dock = DockStyle.Fill;
            Controls.Add(outer);

            var grid = new TableLayoutPanel();
            grid.ColumnCount = 3;
            grid.AutoSize = true;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70));
            outer.Controls.Add(grid, 0, 0);

            _pad = AddCombo(grid, "Геймпад", new object[0]);
            _mouseEmu = AddCheck(grid, "Эмуляция мыши правым стиком");
            _blockStick = AddCheck(grid, "Отключить правый стик в игре (игра видит его в нуле)");
            _speedX = AddSlider(grid, "Скорость по горизонтали", 100, 8000, 50, out _speedXVal);
            _speedY = AddSlider(grid, "Скорость по вертикали", 100, 8000, 50, out _speedYVal);
            _deadzone = AddSlider(grid, "Мёртвая зона", 0, 40, 1, out _deadzoneVal);
            _curve = AddSlider(grid, "Кривая отклика", 10, 30, 1, out _curveVal);

            _invertY = AddCheck(grid, "Инвертировать вертикаль");
            _poll = AddCombo(grid, "Частота опроса", new object[] { "250 Гц", "500 Гц", "1000 Гц" });
            _combo = AddCombo(grid, "Переключить стик ↔ мышь", ComboOption.All);
            _output = AddCombo(grid, "Вывод мыши", new object[]
            {
                "Авто (FakerInput, если установлен)",
                "SendInput (стандартный)",
                "FakerInput (драйвер)"
            });
            _startMouse = AddCheck(grid, "При включении стик сразу работает как мышь");
            _hide = AddCheck(grid, "Прятать настоящий геймпад от игр (рекомендуется)");
            _enableOnStart = AddCheck(grid, "Включать профиль при запуске программы");
            _autostart = AddCheck(grid, "Запускать вместе с Windows");

            var hint = new Label();
            hint.AutoSize = true;
            hint.MaximumSize = new Size(560, 0);
            hint.ForeColor = SystemColors.GrayText;
            hint.Margin = new Padding(3, 10, 3, 3);
            hint.Text = "Скорость — сколько точек в секунду мышь проходит при полном отклонении стика. " +
                        "Кривая больше 1.0 даёт точное наведение при малом отклонении. " +
                        "Изменения применяются сразу; выбор геймпада и «Прятать геймпад» — со следующего включения профиля.";
            grid.Controls.Add(hint, 0, grid.RowCount);
            grid.SetColumnSpan(hint, 3);
            grid.RowCount++;

            // right column: live preview
            var right = new FlowLayoutPanel();
            right.FlowDirection = FlowDirection.TopDown;
            right.AutoSize = true;
            right.Margin = new Padding(16, 0, 0, 0);
            _preview = new DoubleBufferedPanel();
            _preview.Size = new Size(150, 150);
            _preview.Paint += PaintPreview;
            _status = new Label();
            _status.AutoSize = true;
            _status.MaximumSize = new Size(200, 0);
            _status.Margin = new Padding(0, 8, 0, 0);
            right.Controls.Add(_preview);
            right.Controls.Add(_status);
            outer.Controls.Add(right, 1, 0);

            var buttons = new FlowLayoutPanel();
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.Dock = DockStyle.Fill;
            buttons.Margin = new Padding(0, 10, 0, 0);
            var ok = new Button { Text = "Сохранить", AutoSize = true };
            var cancel = new Button { Text = "Отмена", AutoSize = true };
            var defaults = new Button { Text = "По умолчанию", AutoSize = true };
            ok.Click += (s, e) => SaveAndClose();
            cancel.Click += (s, e) => Close();
            defaults.Click += (s, e) => ResetDefaults();
            var restore = new Button { Text = "Вернуть геймпад играм", AutoSize = true };
            restore.Click += (s, e) =>
            {
                if (MessageBox.Show(this,
                        "Профиль выключится, а из HidHide будут убраны записи, которые добавила программа. " +
                        "Используй, если настоящий геймпад пропал из игр (например, после сбоя).\n\nПродолжить?",
                        "RStickMouse", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                var h = RestoreRequested;
                if (h != null) h();
            };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            buttons.Controls.Add(defaults);
            buttons.Controls.Add(restore);
            outer.Controls.Add(buttons, 0, 1);
            outer.SetColumnSpan(buttons, 2);
            AcceptButton = ok;
            CancelButton = cancel;

            LoadValues(_edit);

            foreach (TrackBar tb in new[] { _speedX, _speedY, _deadzone, _curve }) tb.ValueChanged += (s, e) => OnChanged();
            foreach (CheckBox cb in new[] { _invertY, _hide, _enableOnStart, _startMouse, _mouseEmu, _blockStick }) cb.CheckedChanged += (s, e) => OnChanged();
            foreach (ComboBox c in new[] { _poll, _combo, _output, _pad }) c.SelectedIndexChanged += (s, e) => OnChanged();

            _timer = new Timer();
            _timer.Interval = 50;
            _timer.Tick += (s, e) =>
            {
                _preview.Invalidate();
                UpdateStatus();
            };
            _timer.Start();
            FormClosed += (s, e) => _timer.Dispose();
            FormClosing += OnFormClosing;
        }

        private sealed class DoubleBufferedPanel : Panel
        {
            public DoubleBufferedPanel()
            {
                DoubleBuffered = true;
            }
        }

        private static TrackBar AddSlider(TableLayoutPanel grid, string title, int min, int max, int step, out Label value)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 12, 8, 3) }, 0, row);
            var tb = new TrackBar();
            tb.Minimum = min;
            tb.Maximum = max;
            tb.SmallChange = step;
            tb.LargeChange = step * 10;
            tb.TickStyle = TickStyle.None;
            tb.Dock = DockStyle.Fill;
            grid.Controls.Add(tb, 1, row);
            value = new Label { AutoSize = true, Margin = new Padding(3, 12, 3, 3) };
            grid.Controls.Add(value, 2, row);
            return tb;
        }

        private static CheckBox AddCheck(TableLayoutPanel grid, string title)
        {
            int row = grid.RowCount++;
            var cb = new CheckBox { Text = title, AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            grid.Controls.Add(cb, 0, row);
            grid.SetColumnSpan(cb, 3);
            return cb;
        }

        private static ComboBox AddCombo(TableLayoutPanel grid, string title, object[] items)
        {
            int row = grid.RowCount++;
            grid.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(3, 9, 8, 3) }, 0, row);
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill };
            c.Items.AddRange(items);
            grid.Controls.Add(c, 1, row);
            grid.SetColumnSpan(c, 2);
            return c;
        }

        private void LoadValues(Settings s)
        {
            _loading = true;
            _speedX.Value = Clamp((int)Math.Round(s.SpeedX), _speedX.Minimum, _speedX.Maximum);
            _speedY.Value = Clamp((int)Math.Round(s.SpeedY), _speedY.Minimum, _speedY.Maximum);
            _deadzone.Value = Clamp((int)Math.Round(s.Deadzone * 100), _deadzone.Minimum, _deadzone.Maximum);
            _curve.Value = Clamp((int)Math.Round(s.Curve * 10), _curve.Minimum, _curve.Maximum);
            _invertY.Checked = s.InvertY;
            _mouseEmu.Checked = s.MouseEmulation;
            _blockStick.Checked = s.BlockRightStick;
            _pad.Items.Clear();
            _pad.Items.Add(new PadItem { Id = "", Title = "Все найденные (авто)" });
            bool found = string.IsNullOrEmpty(s.PadId);
            try
            {
                foreach (PhysicalPad p in DeviceTree.FindPhysicalPads())
                {
                    _pad.Items.Add(new PadItem { Id = p.TopId, Title = p.Description + " (" + ShortId(p.TopId) + ")" });
                    if (string.Equals(p.TopId, s.PadId, StringComparison.OrdinalIgnoreCase)) found = true;
                }
            }
            catch (Exception ex)
            {
                Log.Error("Pad list: " + ex.Message);
            }
            if (!found) _pad.Items.Add(new PadItem { Id = s.PadId, Title = "Не подключён: " + ShortId(s.PadId) });
            foreach (PadItem it in _pad.Items)
                if (string.Equals(it.Id, s.PadId, StringComparison.OrdinalIgnoreCase)) _pad.SelectedItem = it;
            _poll.SelectedIndex = s.PollHz >= 1000 ? 2 : s.PollHz >= 500 ? 1 : 0;
            _combo.SelectedItem = ComboOption.Find(s.ToggleCombo);
            _output.SelectedIndex = s.MouseOutput == MouseOutputMode.SendInput ? 1 : s.MouseOutput == MouseOutputMode.FakerInput ? 2 : 0;
            _startMouse.Checked = s.StartInMouseMode;
            _hide.Checked = s.HidePhysical;
            _enableOnStart.Checked = s.EnableOnStart;
            bool auto = false;
            try { auto = Autostart.IsEnabled(); }
            catch { }
            _autostart.Checked = auto;
            UpdateValueLabels();
            _loading = false;
        }

        private static string ShortId(string id)
        {
            // USB\VID_2DC8&PID_310B&MI_00\... -> VID_2DC8&PID_310B
            int a = id.IndexOf("VID_", StringComparison.OrdinalIgnoreCase);
            if (a < 0) return id;
            int b = id.IndexOf("&MI_", a, StringComparison.OrdinalIgnoreCase);
            if (b < 0) b = id.IndexOf('\\', a);
            return b > a ? id.Substring(a, b - a) : id.Substring(a);
        }

        private static int Clamp(int v, int min, int max)
        {
            return v < min ? min : v > max ? max : v;
        }

        private void UpdateValueLabels()
        {
            _speedXVal.Text = _speedX.Value.ToString(CultureInfo.InvariantCulture);
            _speedYVal.Text = _speedY.Value.ToString(CultureInfo.InvariantCulture);
            _deadzoneVal.Text = _deadzone.Value + " %";
            _curveVal.Text = (_curve.Value / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
        }

        private void OnChanged()
        {
            UpdateValueLabels();
            if (_loading) return;
            var s = _edit.Clone();
            s.SpeedX = _speedX.Value;
            s.SpeedY = _speedY.Value;
            s.Deadzone = _deadzone.Value / 100.0;
            s.Curve = _curve.Value / 10.0;
            s.InvertY = _invertY.Checked;
            s.MouseEmulation = _mouseEmu.Checked;
            s.BlockRightStick = _blockStick.Checked;
            var pad = _pad.SelectedItem as PadItem;
            s.PadId = pad != null ? pad.Id : "";
            s.PollHz = _poll.SelectedIndex == 2 ? 1000 : _poll.SelectedIndex == 1 ? 500 : 250;
            var combo = _combo.SelectedItem as ComboOption;
            s.ToggleCombo = combo != null ? combo.Key : "Off";
            s.MouseOutput = _output.SelectedIndex == 1 ? MouseOutputMode.SendInput
                : _output.SelectedIndex == 2 ? MouseOutputMode.FakerInput : MouseOutputMode.Auto;
            s.StartInMouseMode = _startMouse.Checked;
            s.HidePhysical = _hide.Checked;
            s.EnableOnStart = _enableOnStart.Checked;
            _edit = s;
            var h = SettingsChanged;
            if (h != null) h(s);
        }

        private void ResetDefaults()
        {
            var d = new Settings();
            d.EnableOnStart = _edit.EnableOnStart;
            LoadValues(d);
            OnChanged();
        }

        private bool _saved;

        private void SaveAndClose()
        {
            try
            {
                _edit.Save();
                bool want = _autostart.Checked;
                if (want != Autostart.IsEnabled()) Autostart.Set(want);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "RStickMouse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            _saved = true;
            Close();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (_saved) return;
            var h = SettingsChanged; // revert live changes
            if (h != null) h(_original.Clone());
        }

        private void UpdateStatus()
        {
            Mapper m = _profile.Mapper;
            if (!_profile.Enabled || m == null)
            {
                _status.Text = "Профиль выключен.\nВключи его (двойной клик по значку в трее), чтобы видеть стик.";
                return;
            }
            _status.Text =
                "Геймпад: " + (m.PadConnected ? "слот " + m.PhysicalSlot : "не найден") + "\n" +
                "Виртуальный: " + (m.VirtualSlot >= 0 ? "слот " + m.VirtualSlot : "…") + "\n" +
                "Режим стика: " + (m.MouseMode ? "мышь" : "стик") + "\n" +
                "Мышь через: " + (m.Mouse != null ? m.Mouse.Name : "—") + "\n" +
                "Скрыто: " + (_profile.HiddenSummary ?? "—");
        }

        private void PaintPreview(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(SystemColors.Window);
            float size = Math.Min(_preview.Width, _preview.Height) - 10;
            float cx = _preview.Width / 2f, cy = _preview.Height / 2f, r = size / 2f;
            using (var p = new Pen(SystemColors.ControlDark)) g.DrawEllipse(p, cx - r, cy - r, 2 * r, 2 * r);
            float dz = r * _deadzone.Value / 100f;
            using (var b = new SolidBrush(Color.FromArgb(40, 230, 150, 30))) g.FillEllipse(b, cx - dz, cy - dz, 2 * dz, 2 * dz);

            Mapper m = _profile.Mapper;
            if (m == null || !m.PadConnected) return;
            float x = m.RawRX / 32767f, y = m.RawRY / 32767f;
            float px = cx + x * r, py = cy - y * r;
            Color dot = Math.Sqrt(x * x + y * y) <= _deadzone.Value / 100.0 ? Color.Gray : Color.FromArgb(46, 160, 67);
            using (var b = new SolidBrush(dot)) g.FillEllipse(b, px - 6, py - 6, 12, 12);
        }
    }
}
