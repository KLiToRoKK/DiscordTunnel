using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal sealed partial class App
    {
        readonly TableLayoutPanel layout = new TableLayoutPanel();
        readonly TableLayoutPanel options = new TableLayoutPanel();
        readonly Button ru = new Button(), en = new Button(), settings = new Button();
        readonly RadioButton selective = new RadioButton(), fullTun = new RadioButton();
        readonly Label proxyLabel = new Label(), modeLabel = new Label();
        readonly PulseHeader hero = new PulseHeader {Height = 148};
        bool expanded;
        bool english = Language.ReadEnglish();
        string statusMessage = "Туннель выключен.", voiceMessage = "";

        // Text used for saved diagnostics stays canonical across language changes.
        string T(string russian, string translated) { return english ? translated : russian; }
        string Local(string value) { return english ? Language.ToEnglish(value) : value; }

        static TableLayoutPanel Pair(Control first, Control second, float leftShare, int height)
        {
            var row = new TableLayoutPanel {ColumnCount = 2, RowCount = 1, Height = height, Margin = Padding.Empty};
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, leftShare));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100 - leftShare));
            row.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            first.Dock = second.Dock = DockStyle.Fill;
            first.Margin = new Padding(0,0,3,0);
            second.Margin = new Padding(3,0,0,0);
            row.Controls.Add(first, 0, 0);
            row.Controls.Add(second, 1, 0);
            return row;
        }

        static void AddRow(TableLayoutPanel table, Control c, Padding margin)
        {
            int row = table.RowCount++;
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            c.Margin = margin;
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
            table.Controls.Add(c, 0, row);
        }

        static void Column(TableLayoutPanel table)
        {
            table.AutoSize = true;
            table.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            table.ColumnCount = 1;
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            table.Margin = Padding.Empty;
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SystemInformation.HighContrast) return;
            int dark = 1;
            if (DwmSetWindowAttribute(Handle,20,ref dark,4) != 0)
                DwmSetWindowAttribute(Handle,19,ref dark,4);
            int caption = ColorTranslator.ToWin32(Pulse.Base), ink = ColorTranslator.ToWin32(Pulse.Ink);
            DwmSetWindowAttribute(Handle,35,ref caption,4);
            DwmSetWindowAttribute(Handle,36,ref ink,4);
        }

        void BuildWindow()
        {
            SuspendLayout();
            Text = "Discord Tunnel";
            Font = new Font("Segoe UI", 10);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(508, 549);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            BackColor = Pulse.Base;
            ForeColor = Pulse.Ink;
            StartPosition = FormStartPosition.CenterScreen;
            var scroll = new Panel {Dock = DockStyle.Fill, AutoScroll = true};
            Controls.Add(scroll);
            Column(layout);
            layout.Dock = DockStyle.Top;
            scroll.Controls.Add(layout);
            foreach (var b in new ButtonBase[] {ru,en,settings,selective,fullTun,connect,voice,checkLink,openClient,refresh,browse})
                Pulse.Style(b);

            var languages = Pair(ru,en,50,26);
            languages.SetBounds(400,10,84,26);
            hero.Controls.Add(languages);
            // Anchor after the header receives its actual client width.
            hero.SizeChanged += delegate {languages.Left = hero.ClientSize.Width - languages.Width - languages.Top;};
            ru.Text = "RU"; en.Text = "EN";
            ru.AccessibleName = "Русский"; en.AccessibleName = "English";
            ru.Click += delegate {SetLanguage(false);};
            en.Click += delegate {SetLanguage(true);};
            AddRow(layout, hero, Padding.Empty);

            proxyLabel.AutoSize = modeLabel.AutoSize = true;
            proxyLabel.Font = modeLabel.Font = new Font(Font, FontStyle.Bold);
            AddRow(layout, proxyLabel, new Padding(22,15,22,5));
            var input = new Panel {Height = 37, BackColor = Pulse.Deep, Padding = new Padding(10,7,10,5)};
            input.Paint += delegate(object sender, PaintEventArgs e) {
                using (var pen = new Pen(link.Focused ? Pulse.Sky : Pulse.Line))
                    e.Graphics.DrawRectangle(pen,0,0,input.ClientSize.Width-1,input.ClientSize.Height-1);
            };
            link.Enter += delegate {input.Invalidate();};
            link.Leave += delegate {input.Invalidate();};
            link.Dock = DockStyle.Fill;
            link.BackColor = Pulse.Deep;
            link.ForeColor = Pulse.Ink;
            link.BorderStyle = BorderStyle.None;
            link.UseSystemPasswordChar = true;
            link.MaxLength = 16384;
            Pulse.Style(clearLink);
            clearLink.Paint += Pulse.PaintTrashIcon;
            clearLink.ForeColor = Pulse.Sky;
            clearLink.BackColor = Pulse.Deep;
            clearLink.FlatAppearance.BorderSize = 0;
            clearLink.Dock = DockStyle.Right;
            clearLink.Width = 28;
            clearLink.Cursor = Cursors.Hand;
            link.EnabledChanged += delegate { clearLink.Visible = link.Enabled && link.TextLength > 0; };
            input.Controls.Add(link);
            input.Controls.Add(clearLink);
            AddRow(layout, input, new Padding(22,0,22,3));
            detail.AutoSize = true;
            detail.Font = new Font(Font.FontFamily, 9);
            detail.ForeColor = Pulse.Muted;
            AddRow(layout,detail,new Padding(22,0,22,7));

            linkHealth.AutoEllipsis = true;
            linkHealth.TextAlign = ContentAlignment.MiddleLeft;
            AddRow(layout,Pair(linkHealth,checkLink,73,32),new Padding(22,0,22,7));
            clients.AutoEllipsis = true;
            clients.TextAlign = ContentAlignment.MiddleLeft;
            settings.FlatAppearance.BorderSize = 0;
            settings.ForeColor = Pulse.Sky;
            settings.BackColor = Pulse.Base;
            settings.Click += delegate
            {
                expanded = !expanded;
                options.Visible = expanded;
                RefreshText();
                FitWindow();
            };
            AddRow(layout,Pair(clients,settings,71,31),new Padding(22,0,22,2));
            Column(options);
            AddRow(options,Pair(refresh,browse,50,32),new Padding(0,3,0,2));
            voice443.AutoSize = true;
            AddRow(options,voice443,new Padding(0,4,0,6));
            BuildAppsMenu();
            AddRow(layout,options,new Padding(22,0,22,0));
            options.Visible = false;

            AddRow(layout,modeLabel,new Padding(22,8,22,5));
            selective.Appearance = fullTun.Appearance = Appearance.Button;
            selective.TextAlign = fullTun.TextAlign = ContentAlignment.MiddleCenter;
            selective.Checked = true;
            fullTun.CheckedChanged += delegate {voice443.Enabled = engine == null && !fullTun.Checked; RefreshMode(); RefreshApps();};
            AddRow(layout,Pair(selective,fullTun,50,35),new Padding(22,0,22,12));
            connect.Height = 42;
            connect.Font = new Font(Font,FontStyle.Bold);
            connect.ForeColor = Pulse.Deep;
            connect.BackColor = Pulse.Sky;
            connect.FlatAppearance.BorderSize = 0;
            connect.FlatAppearance.MouseOverBackColor = Color.FromArgb(164,225,255);
            connect.FlatAppearance.MouseDownBackColor = Color.FromArgb(92,180,238);
            AddRow(layout,connect,new Padding(22,0,22,8));
            AddRow(layout,Pair(openClient,voice,50,34),new Padding(22,0,22,10));
            var divider = new Panel {BackColor=Pulse.Line, Height=1};
            AddRow(layout,divider,new Padding(0,0,0,5));
            status.AutoSize = true;
            status.MinimumSize = new Size(0,30);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.ForeColor = Pulse.Muted;
            AddRow(layout,status,new Padding(22,0,22,4));
            voiceResult.AutoSize = true;
            voiceResult.ForeColor = Pulse.Sky;
            AddRow(layout, voiceResult, new Padding(22,0,22,8));

            voice.Enabled = openClient.Enabled = false;
            AcceptButton = connect;
            RefreshText();
            ResumeLayout(true);
        }

        void SetLanguage(bool useEnglish)
        {
            english = useEnglish;
            Language.SaveEnglish(english);
            RefreshText();
        }

        void RefreshMode()
        {
            Pulse.SelectedButton(selective, !fullTun.Checked);
            Pulse.SelectedButton(fullTun, fullTun.Checked);
        }

        void RefreshConnectText(bool disconnecting = false)
        {
            connect.Text = disconnecting || stopping != null ? T("Отключаем TUN…","Disconnecting TUN…") :
                engine == null ? T("Включить TUN","Enable TUN") :
                waitingToRetry || !engine.Ready ? T("Отменить запуск","Cancel startup") :
                T("Выключить TUN","Disable TUN");
        }

        void RefreshText()
        {
            RefreshTrayMenu();
            Pulse.SelectedButton(ru,!english);
            Pulse.SelectedButton(en,english);
            RefreshMode();
            proxyLabel.Text = link.AccessibleName = T("Ссылка на прокси","Proxy link");
            clearLink.AccessibleName = T("Очистить ссылку", "Clear proxy link");
            paths.SetToolTip(clearLink, clearLink.AccessibleName);
            RenderLink();
            modeLabel.Text = T("Маршрутизация","Routing");
            RefreshApps();
            fullTun.Text = T("Весь ПК","Entire PC");
            paths.SetToolTip(fullTun,T("Весь трафик ПК через выбранный прокси.","Route all PC traffic through the selected proxy."));
            voice443.Text = T("Голосовой WebSocket через порт 443","Voice WebSocket on port 443");
            settings.Text = T("Настройки","Settings") + (expanded ? "  ▴" : "  ▾");
            refresh.Text = T("Найти снова","Scan again");
            browse.Text = T("Указать файл…","Choose file…");
            openClient.Text = T("Открыть Discord","Open Discord");
            paths.SetToolTip(openClient,T("Запустить Discord через локальный HTTP-прокси. Голосовой UDP идёт через TUN.",
                "Launch Discord through the local HTTP proxy. Voice UDP uses TUN."));
            voice.Text = T("Проверить голос","Test voice");
            RefreshConnectText();
            RefreshClients();
            SetStatus(statusMessage);
            SetVoice(voiceMessage);
        }

        void RefreshClients()
        {
            if (detected == null) return;
            var names = detected.Files.Select(Path.GetFileNameWithoutExtension).Distinct(StringComparer.OrdinalIgnoreCase);
            clients.Text = detected.Files.Count == 0 ? T("Discord не найден","Discord not found") :
                String.Join(", ",names) + T(" · найден"," · detected");
            paths.SetToolTip(clients,detected.Files.Count == 0 ?
                T("Выберите файл Discord в настройках.","Choose the Discord executable in Settings.") :
                String.Join(Environment.NewLine,detected.Files));
        }

        void SetStatus(string value)
        {
            statusMessage = value;
            status.Text = Local(value);
        }

        void SetVoice(string value)
        {
            voiceMessage = value;
            voiceResult.Text = Local(value);
            voiceResult.Visible = value.Length > 0;
        }
    }
}
