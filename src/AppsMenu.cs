using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal sealed class AppChoice : CheckBox
    {
        internal readonly TunnelApp App;
        readonly Bitmap logo;
        readonly Font nameFont = new Font("Segoe UI Semibold", 11.5f);
        readonly Font statusFont = new Font("Segoe UI", 9.5f);
        internal bool? Found { get; set; }
        internal string DetectionText;

        internal AppChoice(TunnelApp app)
        {
            App = app;
            logo = new Bitmap(typeof(AppChoice), app.Name + ".png");
            Appearance = Appearance.Button;
            Cursor = Cursors.Hand;
            AccessibleName = app.Name;
            DoubleBuffered = true;
            FlatStyle = FlatStyle.Flat;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            int pad = Math.Max(1, Height / 6);
            int icon = Height / 2;
            g.Clear(Checked ? Pulse.Selected : Pulse.Surface);
            using (var pen = new Pen(Focused || Checked ? Pulse.Sky : Pulse.Line))
                g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            g.DrawImage(logo, pad, (Height - icon) / 2, icon, icon);
            int left = icon + 2 * pad;
            var area = new Rectangle(left, 0, Width - left - 3 * pad, Height / 2);
            const TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g, App.Name, nameFont, area, Enabled || Checked ? Pulse.Ink : Pulse.Muted, flags | TextFormatFlags.Bottom);
            area.Y = area.Height;
            TextRenderer.DrawText(g, DetectionText, statusFont, area, Found == true ? Color.FromArgb(118,228,174) : Pulse.Muted, flags);
            var box = new Rectangle(Width - 3 * pad, (Height - 2 * pad) / 2, 2 * pad, 2 * pad);
            if (Checked)
            {
                using (var brush = new SolidBrush(Pulse.Sky)) g.FillRectangle(brush, box);
                using (var pen = new Pen(Pulse.Deep, Math.Max(2, pad / 4)))
                    g.DrawLines(pen, new[] {new Point(box.Left + pad/3, box.Top + pad),
                        new Point(box.Left + pad*4/5, box.Top + pad*3/2), new Point(box.Right - pad/3, box.Top + pad/2)});
            }
            else using (var pen = new Pen(Pulse.Muted)) g.DrawRectangle(pen, box);
            if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -3, -3));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                logo.Dispose();
                nameFont.Dispose();
                statusFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal sealed partial class App
    {
        readonly Button appsMenu = new PulseButton();
        readonly TableLayoutPanel appsPanel = new TableLayoutPanel();
        readonly AppChoice[] choices = TunnelApp.Catalog.Select(a => new AppChoice(a)).ToArray();
        bool appsExpanded, scanningApps;
        string AppsPath { get { return Path.Combine(Path.GetDirectoryName(savedLinkPath), "apps.txt"); } }

        void BuildAppsMenu()
        {
            Pulse.Style(appsMenu);
            appsMenu.Font = new Font(Font.FontFamily, 11, FontStyle.Bold);
            appsMenu.ForeColor = Pulse.Sky;
            appsMenu.Height = 32;
            appsMenu.Click += delegate
            {
                appsExpanded = !appsExpanded;
                appsPanel.Visible = appsExpanded;
                RefreshApps();
                FitWindow();
                if (appsExpanded) ScanApps();
            };
            AddRow(options, appsMenu, new Padding(0,2,0,4));
            Column(appsPanel);
            for (int i = 0; i < choices.Length; i += 2)
                AddRow(appsPanel, Pair(choices[i], choices[i+1], 50, 54), new Padding(0,0,0,5));
            AddRow(options, appsPanel, Padding.Empty);
            appsPanel.Visible = false;
            string[] saved = new string[0];
            try { if (File.Exists(AppsPath)) saved = File.ReadAllLines(AppsPath); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            foreach (var choice in choices)
            {
                choice.Checked = saved.Contains(choice.App.Name);
                choice.CheckedChanged += delegate { RefreshApps(); SaveApps(); };
            }
            link.EnabledChanged += delegate { RefreshApps(); };
        }

        void FitWindow()
        {
            int height = 549 + (expanded ? 125 + (appsExpanded ? 118 : 0) : 0);
            var area = Screen.FromControl(this).WorkingArea;
            int chrome = Height - ClientSize.Height;
            ClientSize = new Size(ClientSize.Width, Math.Min(height * hero.Height / 148, area.Height - chrome));
            if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
        }

        void SaveApps()
        {
            string temp = AppsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AppsPath));
                try
                {
                    File.WriteAllLines(temp, choices.Where(c => c.Checked).Select(c => c.App.Name));
                    if (File.Exists(AppsPath)) File.Replace(temp, AppsPath, null);
                    else File.Move(temp, AppsPath);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (IOException) { SetStatus("Не удалось сохранить список приложений."); }
            catch (UnauthorizedAccessException) { SetStatus("Не удалось сохранить список приложений."); }
        }

        async void ScanApps()
        {
            if (scanningApps) return;
            scanningApps = true;
            try
            {
                var results = await Task.Run(() => TunnelApp.Catalog.Select(app => app.Find()).ToArray());
                if (closing || IsDisposed) return;
                for (int i = 0; i < choices.Length; i++)
                {
                    choices[i].Found = results[i].Length > 0;
                    paths.SetToolTip(choices[i], String.Join(Environment.NewLine, results[i]));
                }
                RefreshApps();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                if (!closing && !IsDisposed) SetStatus("Не удалось проверить приложения. Нажмите «Найти снова».");
            }
            finally { scanningApps = false; }
        }

        bool BrowserDns { get { return !fullTun.Checked && choices.Any(c => c.Checked && c.App.IsBrowser); } }

        void RefreshApps()
        {
            foreach (var choice in choices)
            {
                choice.Enabled = link.Enabled && !fullTun.Checked && (choice.Found == true || choice.Checked);
                choice.DetectionText = !choice.Found.HasValue ? T("Поиск…","Scanning…") :
                    choice.Found.Value ? T("Найдено","Detected") : T("Не найдено","Not found");
                choice.AccessibleDescription = choice.DetectionText;
                choice.Invalidate();
            }
            RenderDetail();
            var names = choices.Where(c => c.Checked).Select(c => c.App.Name).ToArray();
            string count = names.Length == 0 ? "" : "  ·  " + names.Length;
            appsMenu.Text = T("Добавить в TUN","Add to TUN") + count + (appsExpanded ? "  ▴" : "  ▾");
            selective.Text = names.Length == 0 ? T("Только Discord","Discord only") :
                "Discord + " + (names.Length == 1 ? names[0] : names.Length.ToString());
            paths.SetToolTip(selective, String.Join(" + ", new[] {"Discord"}.Concat(names)));
        }
    }
}
