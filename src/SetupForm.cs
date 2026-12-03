using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace RStickMouse
{
    /// <summary>Driver installation window, in the spirit of DS4Windows' welcome screen.</summary>
    public sealed class SetupForm : Form
    {
        private sealed class Step
        {
            public DriverInfo Info;
            public Label Status;
            public Button Install;
        }

        private readonly List<Step> _steps = new List<Step>();
        private readonly ProgressBar _progress;
        private readonly Label _progressText;
        private readonly Button _done;
        private bool _busy;

        public SetupForm()
        {
            Text = "RStickMouse — установка драйверов";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Icon = TrayIcons.AppIcon;

            var root = new TableLayoutPanel();
            root.ColumnCount = 1;
            root.AutoSize = true;
            root.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            root.Padding = new Padding(16, 12, 16, 12);
            root.Dock = DockStyle.Fill;
            Controls.Add(root);

            root.Controls.Add(MakeText(
                "Для работы нужны два бесплатных драйвера. Кнопка «Установить» скачивает официальный установщик " +
                "с GitHub разработчика и запускает его — дальше следуй его окну. После установки HidHide Windows " +
                "может попросить перезагрузку.", false));

            AddStep(root, "Шаг 1. ViGEmBus — обязательно",
                "Создаёт виртуальный геймпад Xbox 360. Игры видят его вместо настоящего: в него уходят все кнопки, " +
                "триггеры и левый стик, а правый стик всегда в нуле.", DriverSetup.ViGEm);
            AddStep(root, "Шаг 2. HidHide — обязательно",
                "Прячет настоящий геймпад от игр, чтобы не было двойного ввода. Сама программа продолжает его видеть: " +
                "она добавляет себя в белый список HidHide.", DriverSetup.HidHide);
            AddStep(root, "Шаг 3. FakerInput — по желанию",
                "Виртуальная мышь на уровне драйвера. Нужна, только если игра не реагирует на мышь от программы " +
                "(так бывает с античитами). Без неё используется стандартный SendInput.", DriverSetup.FakerInput);

            var bottom = new FlowLayoutPanel();
            bottom.AutoSize = true;
            bottom.FlowDirection = FlowDirection.LeftToRight;
            bottom.Margin = new Padding(0, 12, 0, 0);
            _progress = new ProgressBar();
            _progress.Width = 260;
            _progress.Visible = false;
            _progressText = new Label();
            _progressText.AutoSize = true;
            _progressText.Margin = new Padding(8, 6, 8, 0);
            _done = new Button();
            _done.Text = "Готово";
            _done.AutoSize = true;
            _done.DialogResult = DialogResult.OK;
            bottom.Controls.Add(_done);
            bottom.Controls.Add(_progress);
            bottom.Controls.Add(_progressText);
            root.Controls.Add(bottom);
            AcceptButton = _done;

            FormClosing += (s, e) =>
            {
                if (_busy) e.Cancel = true;
            };
            Shown += (s, e) => RefreshStatus();
        }

        private static Label MakeText(string text, bool bold)
        {
            var l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.MaximumSize = new Size(560, 0);
            l.Margin = new Padding(0, bold ? 14 : 2, 0, 2);
            if (bold) l.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            return l;
        }

        private void AddStep(TableLayoutPanel root, string title, string description, DriverInfo info)
        {
            root.Controls.Add(MakeText(title, true));
            root.Controls.Add(MakeText(description, false));

            var row = new FlowLayoutPanel();
            row.AutoSize = true;
            row.FlowDirection = FlowDirection.LeftToRight;
            row.Margin = new Padding(0, 4, 0, 0);

            var step = new Step();
            step.Info = info;
            step.Install = new Button();
            step.Install.Text = "Установить";
            step.Install.AutoSize = true;
            step.Install.Click += (s, e) => InstallAsync(step);
            step.Status = new Label();
            step.Status.AutoSize = true;
            step.Status.Margin = new Padding(8, 7, 8, 0);
            var link = new LinkLabel();
            link.Text = "страница релизов";
            link.AutoSize = true;
            link.Margin = new Padding(8, 7, 0, 0);
            link.LinkClicked += (s, e) => Process.Start(info.ReleasesPage);

            row.Controls.Add(step.Install);
            row.Controls.Add(step.Status);
            row.Controls.Add(link);
            root.Controls.Add(row);
            _steps.Add(step);
        }

        private void RefreshStatus()
        {
            foreach (Step step in _steps)
            {
                string details;
                DriverState state = DriverSetup.GetState(step.Info, out details);
                step.Status.Text = details;
                step.Status.ForeColor = state == DriverState.Installed ? Color.ForestGreen
                    : state == DriverState.NeedsReboot ? Color.DarkOrange : SystemColors.ControlText;
                step.Install.Text = state == DriverState.NotInstalled ? "Установить" : "Переустановить";
                step.Install.Enabled = !_busy;
            }
            _done.Enabled = !_busy;
        }

        private void InstallAsync(Step step)
        {
            if (_busy) return;
            _busy = true;
            RefreshStatus();
            _progress.Visible = true;
            _progress.Value = 0;
            _progressText.Text = "Ищу установщик " + step.Info.Name + "…";

            var t = new Thread(() =>
            {
                string message = null;
                try
                {
                    string url = DriverSetup.ResolveDownloadUrl(step.Info);
                    Ui(() => _progressText.Text = "Скачиваю " + url.Substring(url.LastIndexOf('/') + 1) + "…");
                    string file = DriverSetup.Download(url, p => Ui(() => _progress.Value = Math.Max(0, Math.Min(100, p))));
                    Ui(() => _progressText.Text = "Жду завершения установщика…");
                    int code = DriverSetup.RunInstaller(file);
                    message = code == 0 || code == 3010 || code == 1641
                        ? (code == 0 ? "Установщик завершился." : "Установлено, нужна перезагрузка.")
                        : "Установщик завершился с кодом " + code + ".";
                }
                catch (Exception ex)
                {
                    Log.Error("Install " + step.Info.Name + ": " + ex);
                    message = "Ошибка: " + ex.Message;
                }
                Ui(() =>
                {
                    _busy = false;
                    _progress.Visible = false;
                    _progressText.Text = message;
                    RefreshStatus();
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void Ui(Action a)
        {
            if (IsDisposed) return;
            try { BeginInvoke(a); }
            catch (InvalidOperationException) { }
        }
    }
}
