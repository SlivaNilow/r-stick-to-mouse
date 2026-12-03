using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RStickMouse
{
    public enum TrayState
    {
        Off,
        Mouse,
        Stick,
        Waiting,
        Error,
    }

    /// <summary>Tray icons drawn at runtime: a stick cap whose color shows the state.</summary>
    public static class TrayIcons
    {
        private static readonly Dictionary<TrayState, Icon> Cache = new Dictionary<TrayState, Icon>();
        private static Icon _app;

        public static Icon AppIcon
        {
            get { return _app ?? (_app = Draw(Color.FromArgb(46, 160, 67), 32)); }
        }

        public static Icon Get(TrayState state)
        {
            Icon icon;
            if (Cache.TryGetValue(state, out icon)) return icon;
            Color c;
            switch (state)
            {
                case TrayState.Mouse: c = Color.FromArgb(46, 160, 67); break;     // green
                case TrayState.Stick: c = Color.FromArgb(56, 132, 230); break;    // blue
                case TrayState.Waiting: c = Color.FromArgb(230, 150, 30); break;  // orange
                case TrayState.Error: c = Color.FromArgb(210, 50, 50); break;     // red
                default: c = Color.FromArgb(140, 140, 140); break;                // gray
            }
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            icon = Draw(c, size);
            Cache[state] = icon;
            return icon;
        }

        private static Icon Draw(Color color, int size)
        {
            using (var bmp = new Bitmap(size, size))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float pad = size * 0.06f;
                    var outer = new RectangleF(pad, pad, size - 2 * pad, size - 2 * pad);
                    using (var b = new SolidBrush(color)) g.FillEllipse(b, outer);
                    using (var p = new Pen(Color.FromArgb(70, 0, 0, 0), Math.Max(1f, size / 16f))) g.DrawEllipse(p, outer);
                    float inner = size * 0.36f;
                    var cap = new RectangleF((size - inner) / 2f + size * 0.1f, (size - inner) / 2f - size * 0.1f, inner, inner);
                    using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, cap);
                }
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon copy = (Icon)tmp.Clone();
                tmp.Dispose();
                Win32.DestroyIcon(h);
                return copy;
            }
        }
    }
}
