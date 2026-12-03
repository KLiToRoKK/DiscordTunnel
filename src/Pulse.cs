using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal static class Pulse
    {
        internal static readonly Color Base = Color.FromArgb(15, 26, 43);
        internal static readonly Color Deep = Color.FromArgb(9, 19, 33);
        internal static readonly Color Surface = Color.FromArgb(23, 41, 64);
        internal static readonly Color Selected = Color.FromArgb(30, 66, 103);
        internal static readonly Color Line = Color.FromArgb(55, 78, 106);
        internal static readonly Color Ink = Color.FromArgb(237, 246, 255);
        internal static readonly Color Muted = Color.FromArgb(164, 188, 213);
        internal static readonly Color Sky = Color.FromArgb(130, 210, 255);

        internal static void Style(ButtonBase b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Line;
            b.FlatAppearance.MouseOverBackColor = Selected;
            b.FlatAppearance.MouseDownBackColor = Line;
            b.BackColor = Surface;
            b.ForeColor = Ink;
            b.UseVisualStyleBackColor = false;
            b.UseMnemonic = false;
        }

        internal static void PaintTrashIcon(object sender, PaintEventArgs e)
        {
            var button = (Button)sender;
            float size = Math.Min(button.ClientSize.Width, button.ClientSize.Height) * 0.74f;
            if (size <= 0) return;
            var g = e.Graphics;
            var state = g.Save();
            g.TranslateTransform((button.ClientSize.Width - size) / 2, (button.ClientSize.Height - size) / 2);
            g.ScaleTransform(size / 18, size / 18);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(button.ForeColor, 1.5f))
            {
                pen.LineJoin = LineJoin.Round;
                pen.StartCap = pen.EndCap = LineCap.Round;
                g.DrawLines(pen, new[] {new Point(6, 4), new Point(7, 2), new Point(11, 2), new Point(12, 4)});
                g.DrawLine(pen, 2, 5, 16, 5);
                g.DrawLines(pen, new[] {new Point(4, 5), new Point(5, 16), new Point(13, 16), new Point(14, 5)});
                g.DrawLine(pen, 7.5f, 8, 7.8f, 13);
                g.DrawLine(pen, 10.5f, 8, 10.2f, 13);
            }
            g.Restore(state);
        }

        internal static void SelectedButton(ButtonBase b, bool selected)
        {
            b.BackColor = selected ? Selected : Deep;
            b.ForeColor = selected ? Sky : Muted;
            b.FlatAppearance.BorderColor = selected ? Sky : Line;
            b.FlatAppearance.CheckedBackColor = selected ? Selected : Deep;
        }
    }

    // Windows paints disabled flat-button captions black even on dark backgrounds.
    internal sealed class PulseButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(BackColor);
            using (var pen = new Pen(Pulse.Line))
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Pulse.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class PulseHeader : Panel
    {
        internal PulseHeader()
        {
            DoubleBuffered = true;
            BackColor = Pulse.Deep;
            AccessibleName = "Discord Tunnel · from Ambulance";
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 1 || Height < 1) return;
            Graphics g = e.Graphics;
            var state = g.Save();
            float scale = Height / 148f;
            g.ScaleTransform(scale, scale);
            float w = Width / scale;
            using (var gradient = new LinearGradientBrush(new RectangleF(0, 0, w, 149),
                    Pulse.Base, Color.FromArgb(19, 43, 70), 0f))
                g.FillRectangle(gradient, 0, 0, w, 149);
            using (var dots = new SolidBrush(Color.FromArgb(55, 117, 170, 216)))
                for (int x = 6; x < w; x += 12)
                    for (int y = 6; y < 148; y += 12) g.FillRectangle(dots, x, y, 1, 1);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rings = g.Save();
            g.TranslateTransform(w - 159, 47);
            g.RotateTransform(-16);
            for (int i = 0; i < 9; i++)
            {
                float x = i * 4.8f, y = i * 4f;
                using (var path = new GraphicsPath())
                using (var pen = new Pen(Color.FromArgb(72 + i * 21, 114, 205, 255), 1.7f))
                {
                    path.AddArc(x, y, 25, 25, 180, 90);
                    path.AddArc(x + 56, y, 25, 25, 270, 90);
                    path.AddArc(x + 56, y + 53, 25, 25, 0, 90);
                    path.AddArc(x, y + 53, 25, 25, 90, 90);
                    path.CloseFigure();
                    g.DrawPath(pen, path);
                }
            }
            g.Restore(rings);
            using (var title = new Font("Segoe UI", 39, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var credit = new Font("Segoe UI Semibold", 17, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Pulse.Ink))
            using (var sky = new SolidBrush(Pulse.Sky))
            {
                g.DrawString("Discord", title, ink, 20, 8);
                g.DrawString("Tunnel", title, ink, 20, 47);
                g.DrawString("from Ambulance", credit, sky, 23, 108);
            }
            g.Restore(state);
        }
    }
}
