using System;
using System.Drawing;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal sealed partial class App
    {
        const string ReopenEvent = @"Local\DiscordTunnel.UI.Open";
        readonly ToolStripMenuItem trayOpen = new ToolStripMenuItem(), trayExit = new ToolStripMenuItem();
        readonly ContextMenuStrip trayMenu = new ContextMenuStrip();
        readonly NotifyIcon tray = new NotifyIcon();
        Icon windowIcon, smallIcon;
        bool exitRequested;

        void InitializeTray()
        {
            windowIcon = new Icon(typeof(App), "Pulse.ico");
            smallIcon = new Icon(windowIcon, SystemInformation.SmallIconSize);
            Icon = windowIcon;
            trayMenu.Items.AddRange(new ToolStripItem[] {trayOpen, new ToolStripSeparator(), trayExit});
            trayOpen.Click += delegate { RestoreWindow(); };
            trayExit.Click += delegate { exitRequested = true; Close(); };
            tray.Icon = smallIcon;
            tray.Text = Text;
            tray.ContextMenuStrip = trayMenu;
            tray.MouseClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) RestoreWindow();
            };
            tray.Visible = true;
        }

        void RefreshTrayMenu()
        {
            trayOpen.Text = T("Открыть", "Open");
            trayExit.Text = T("Выход", "Exit");
        }

        void RestoreWindow()
        {
            if (closing || IsDisposed || Disposing) return;
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.Cancel || exitRequested || e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            Hide();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            tray.Visible = false;
            editDelay.Stop();
            CancelLinkCheck();
            SaveLink();
            Stop();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                tray.Dispose();
                trayMenu.Dispose();
                editDelay.Dispose();
                timer.Dispose();
                paths.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                if (smallIcon != null) { smallIcon.Dispose(); smallIcon = null; }
                if (windowIcon != null) { windowIcon.Dispose(); windowIcon = null; }
            }
        }
    }
}
