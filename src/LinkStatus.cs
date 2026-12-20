using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal sealed partial class App
    {
        readonly string savedLinkPath;
        enum LinkState { Empty, Pending, Invalid, Testing, Online, Failed, WrongRoute, DnsFailed }
        readonly Button clearLink = new Button();
        readonly Button checkLink = new PulseButton();
        readonly Label linkHealth = new Label();
        readonly System.Windows.Forms.Timer editDelay = new System.Windows.Forms.Timer {Interval = 850};
        CancellationTokenSource linkCheck;
        LinkState linkState;
        string country = "", protocol = "";
        bool linkEdited, storageError, closing, activeCheckStarted;

        void InitializeLink()
        {
            try { link.Text = SavedProxy.Read(savedLinkPath); }
            catch (IOException) { storageError = true; }
            catch (UnauthorizedAccessException) { storageError = true; }
            catch (CryptographicException) { storageError = true; }
            link.TextChanged += delegate
            {
                linkEdited = true;
                storageError = false;
                ScheduleLinkCheck();
            };
            editDelay.Tick += delegate
            {
                editDelay.Stop();
                SaveLink();
                if (engine == null && link.TextLength != 0) StartLinkCheck();
            };
            clearLink.Click += delegate
            {
                link.Clear();
                editDelay.Stop();
                SaveLink();
                link.Focus();
            };
            checkLink.Click += delegate { editDelay.Stop(); StartLinkCheck(); };
            ScheduleLinkCheck();
        }

        void CancelLinkCheck()
        {
            if (linkCheck != null)
            {
                linkCheck.Cancel();
                linkCheck = null;
            }
        }

        void ScheduleLinkCheck()
        {
            editDelay.Stop();
            CancelLinkCheck();
            protocol = country = "";
            linkState = link.TextLength == 0 ? LinkState.Empty : LinkState.Pending;
            RenderLink();
            if (linkEdited || link.TextLength != 0) editDelay.Start();
        }

        void SaveLink()
        {
            if (!linkEdited) return;
            string value = link.Text.Trim();
            if (value.Length != 0)
            {
                try { Profile.Parse(value); }
                catch (FormatException) { return; }
            }
            try
            {
                SavedProxy.Write(savedLinkPath, value);
                linkEdited = storageError = false;
            }
            catch (IOException) { storageError = true; }
            catch (UnauthorizedAccessException) { storageError = true; }
            catch (CryptographicException) { storageError = true; }
            RenderLink();
        }

        async void StartLinkCheck()
        {
            CancelLinkCheck();
            Dictionary<string,object> profile;
            try { profile = Profile.Parse(link.Text); }
            catch (FormatException) { linkState = LinkState.Invalid; RenderLink(); return; }
            SaveLink();
            protocol = ((string)profile["type"]).ToUpperInvariant();
            if (protocol == "HYSTERIA2") protocol = "Hysteria 2";
            if (protocol == "HYSTERIA") protocol = "Hysteria";
            int port = engine == null ? 0 : engine.HttpPort;
            bool full = engine != null && fullTun.Checked;
            if (engine != null && (!engine.Ready || (!full && port == 0))) return;
            var pending = new CancellationTokenSource();
            linkCheck = pending;
            pending.CancelAfter(24000);
            linkState = LinkState.Testing;
            RenderLink();
            try
            {
                string result = await Task.Run(() => full ? ProxyCheck.ViaTun(pending.Token) :
                    port == 0 ? ProxyCheck.BeforeConnect(profile,pending.Token) :
                    ProxyCheck.ViaPort(port,pending.Token));
                if (!closing && linkCheck == pending) {country = result; linkState = LinkState.Online;}
            }
            catch (Exception ex)
            {
                if (!closing && linkCheck == pending)
                    linkState = ex is ProxyCheck.RouteMismatch ? LinkState.WrongRoute :
                        ex is ProxyCheck.DnsFailure ? LinkState.DnsFailed : LinkState.Failed;
            }
            finally
            {
                if (linkCheck == pending)
                {
                    if (engine != null && activeCheckStarted && exitCheckMs < 0) exitCheckMs = launch.ElapsedMilliseconds;
                    linkCheck = null;
                }
                pending.Dispose();
                if (!closing && !IsDisposed) RenderLink();
            }
        }

        void RenderLink()
        {
            string text;
            Color color = Pulse.Muted;
            switch (linkState)
            {
                case LinkState.Invalid:
                    text = T("Проверьте формат ссылки","Check the link format"); color = Color.LightSalmon; break;
                case LinkState.Testing:
                    text = T("Проверяем выход…","Checking exit…"); color = Color.Khaki; break;
                case LinkState.Online:
                    text = ProxyCheck.Country(country,english); color = Color.FromArgb(118,228,174); break;
                case LinkState.WrongRoute:
                    text = T("Проверьте маршрут TUN","Check TUN routing"); color = Color.LightSalmon; break;
                case LinkState.DnsFailed:
                    text = T("Ошибка DNS","DNS failed"); color = Color.LightSalmon; break;
                case LinkState.Failed:
                    text = T("Связь не подтверждена","Connection unconfirmed"); color = Color.LightSalmon; break;
                default:
                    text = T("Не проверено","Not checked"); break;
            }
            linkHealth.ForeColor = color;
            linkHealth.Text = "●  " + (protocol.Length == 0 ? "" : protocol + "  ·  ") + text;
            linkHealth.AccessibleName = linkHealth.Text.TrimStart('●',' ');
            paths.SetToolTip(linkHealth,linkHealth.AccessibleName);
            clearLink.Visible = link.TextLength > 0 && link.Enabled;
            checkLink.Text = T("Проверить","Check proxy");
            checkLink.Enabled = !closing && stopping == null && !preparing && link.TextLength != 0 && linkState != LinkState.Testing && (engine == null || engine.Ready);
            RenderDetail();
        }

        void RenderDetail()
        {
            detail.Text = storageError ? T("Не удалось прочитать или сохранить ссылку в профиле Windows.",
                "Could not read or save the link in your Windows profile.") :
                BrowserDns ? T("Системный DNS всего ПК через прокси при включённом TUN.", "TUN will route system DNS for all apps through the proxy.") :
                T("Ссылка сохраняется с шифрованием Windows.", "Link saved with Windows encryption.");
        }
    }
}
