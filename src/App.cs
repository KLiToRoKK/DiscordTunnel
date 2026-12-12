using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DiscordTunnel
{
    internal sealed partial class App : Form
    {
        readonly TextBox link = new TextBox();
        readonly Label clients = new Label(), status = new Label(), detail = new Label();
        readonly Button connect = new PulseButton(), browse = new PulseButton(), refresh = new PulseButton();
        readonly Button voice = new PulseButton();
        readonly Button openClient = new PulseButton();
        readonly string reportFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DiscordTunnel", "last-session.txt");
        readonly CheckBox voice443 = new CheckBox();
        readonly Label voiceResult = new Label();
        readonly ToolTip paths = new ToolTip();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 400 };
        readonly Stopwatch startup = new Stopwatch();
        string manual;
        DiscordClients detected;
        Engine engine;
        Engine checking;

        internal App() : this(SavedProxy.PathName) {}

        internal App(string savedLinkPath)
        {
            this.savedLinkPath = savedLinkPath;
            BuildWindow();
            InitializeTray();
            InitializeLink();
            openClient.Click += delegate
            {
                try { FindClients(); DiscordLaunch.Start(detected, manual, engine.HttpPort); }
                catch (Exception ex) { MessageBox.Show(this, Local(ex.Message), T("Запуск Discord","Launch Discord")); }
            };
            refresh.Click += delegate { FindClients(); ScanApps(); };
            browse.Click += delegate { Browse(); };
            connect.Click += delegate { Toggle(); };
            voice.Click += async delegate
            {
                var active = engine;
                if (active == null || !active.Ready || checking == active) return;
                checking = active;
                voice.Enabled = false;
                SetVoice("Проверяем UDP и голосовой WebSocket…");
                try
                {
                    string result = await Task.Run(() => VoiceCheck.Run(active.Probe, IPAddress.Parse(Routing.TunIPv4)));
                    if (engine == active) SetVoice(result);
                }
                catch (Exception)
                {
                    if (engine == active) SetVoice("Не удалось завершить проверку голоса.");
                }
                finally { if (checking == active) checking = null; }
            };
            timer.Tick += delegate { UpdateState(); };
            Shown += delegate { FindClients(); link.Focus(); };
        }

        void FindClients()
        {
            detected = DiscordClients.Find(manual);
            RefreshClients();
        }

        void Browse()
        {
            using (var dialog = new OpenFileDialog { Filter = T("Клиент Discord","Discord client") + "|Discord.exe;DiscordPTB.exe;DiscordCanary.exe" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                manual = dialog.FileName;
                FindClients();
            }
        }

        bool preparing;
        ProxyCheck.Connectivity connectivity;

        bool usedAlternateAdapter, waitingToRetry;

        void Toggle()
        {
            if (preparing) return;
            if (engine != null) { Stop(); return; }
            StartTunnel(false);
        }

        async void StartTunnel(bool alternateAdapter)
        {
            usedAlternateAdapter = alternateAdapter;
            try
            {
                var proxy = Profile.Parse(link.Text);
                editDelay.Stop();
                CancelLinkCheck();
                SaveLink();
                linkState = LinkState.Pending;
                activeCheckStarted = false;
                preparing = true;
                connect.Enabled = link.Enabled = browse.Enabled = refresh.Enabled = voice443.Enabled = selective.Enabled = fullTun.Enabled = false;
                RenderLink();
                SetStatus("Создаётся сетевой интерфейс…");
                bool full = fullTun.Checked, rewrite = voice443.Checked;
                if (!alternateAdapter) connectivity = ProxyCheck.Connectivity.Unknown;
                if (full && !alternateAdapter) SetStatus("Проверяем IPv6 через прокси…");
                string selected = manual;
                var additional = choices.Where(c => !full && c.Checked).Select(c => c.App).ToArray();
                var prepared = await Task.Run(() =>
                {
                    bool ipv6 = full || Routing.HasIPv6Route();
                    if (alternateAdapter && Routing.TunAddressInUse(ipv6))
                        throw new System.IO.IOException("Адрес TUN занят другим интерфейсом. Остановите конфликтующий туннель и повторите подключение.");
                    Engine.Verify();
                    var support = full && !alternateAdapter ? ProxyCheck.DetectConnectivity(proxy) : connectivity;
                    var clientsFound = DiscordClients.Find(selected);
                    var patterns = additional.SelectMany(app =>
                    {
                        var files = app.Find();
                        if (files.Length == 0)
                            throw new IOException(app.Name + " — приложение не найдено. Проверьте выбор в настройках.");
                        return app.Patterns(files);
                    }).Distinct().ToArray();
                    string config = Routing.Build(proxy, clientsFound, rewrite, fullTun: full, httpPort: 0, ipv6Route: ipv6, alternateAdapter: alternateAdapter, extraApps: patterns,
                        ipv4Dns: support == ProxyCheck.Connectivity.IPv4Only);
                    return new { Support = support, Clients = clientsFound, Config = config,
                        Session = new SessionReport(clientsFound.ProcessPatterns(), !full && rewrite, full, ipv6) };
                });
                if (closing || IsDisposed) return;
                connectivity = prepared.Support;
                detected = prepared.Clients;
                RefreshClients();
                engine = new Engine();
                engine.Session = prepared.Session;
                engine.Start(prepared.Config);
                connect.Text = T("Выключить TUN","Disable TUN");
                startup.Restart();
                timer.Start();
            }
            catch (Exception ex)
            {
                if (closing || IsDisposed) return;
                Stop("ошибка запуска");
                SetStatus(ex is FormatException || ex is IOException || ex is System.ComponentModel.Win32Exception ?
                    ex.Message : "Не удалось запустить ядро. Проверьте распаковку архива и права доступа.");
            }
            finally
            {
                preparing = false;
                if (!closing && !IsDisposed) { connect.Enabled = true; RenderLink(); }
            }
        }

        void UpdateState()
        {
            if (engine == null) return;
            if (waitingToRetry)
            {
                if (startup.ElapsedMilliseconds < 1800) return;
                waitingToRetry = false;
                timer.Stop();
                engine.Dispose();
                engine = null;
                StartTunnel(true);
                return;
            }
            if (engine.Ended || (!engine.Ready && startup.Elapsed.TotalSeconds >= 25))
            {
                string reason = engine.Ended ? "Код выхода " + engine.ExitCode + ". " + engine.Hint
                    : "За 25 секунд ядро не подтвердило запуск TUN.";
                // ExitCode above drains redirected output before we inspect the final error.
                if (!engine.Ready && engine.TunOpenConflict)
                {
                    if (!usedAlternateAdapter)
                    {
                        waitingToRetry = true;
                        startup.Restart();
                        SetStatus("Адаптер занят. Повторяем подключение с резервным именем…");
                        return;
                    }
                    reason += " Остановите конфликтующий туннель и повторите подключение.";
                }
                Stop(reason);
                SetStatus("Туннель остановлен. " + reason);
                return;
            }
            if (engine.Ready)
            {
                if (!activeCheckStarted && (fullTun.Checked || engine.HttpPort > 0)) { activeCheckStarted = true; StartLinkCheck(); }
                voice.Enabled = checking != engine;
                openClient.Enabled = !fullTun.Checked && engine.HttpPort > 0;
                if (fullTun.Checked)
                {
                    SetStatus(FullStatus());
                    return;
                }
                string mode = choices.Any(c => c.Checked) ? "TUN включён для Discord и выбранных приложений. " : "TUN включён для Discord. ";
                SetStatus(mode + (engine.Hint ?? "Для HTTP-прокси запустите клиент кнопкой «Открыть Discord»."));
            }
        }

        string FullStatus()
        {
            switch (linkState)
            {
                case LinkState.Online: return connectivity == ProxyCheck.Connectivity.IPv4Only ?
                    "Весь ПК: HTTPS работает. DNS использует только IPv4." : "Весь ПК: проверка HTTPS через TUN прошла.";
                case LinkState.WrongRoute: return "Маршрут через TUN не подтверждён. Проверьте другие VPN и повторите проверку.";
                case LinkState.DnsFailed: return "DNS не смог найти адреса проверочных сайтов.";
                case LinkState.Failed: return "TUN запущен, но выход по HTTPS не подтверждён.";
                default: return "Проверяем системный маршрут и HTTPS…";
            }
        }

        string CurrentReport(string state)
        {
            string result = engine.Session.Summary(state);
            if (fullTun.Checked) result += Environment.NewLine + "IPv6 probe: " + connectivity;
            if (fullTun.Checked && activeCheckStarted)
                result += Environment.NewLine + (linkState == LinkState.Testing ? "Проверка TUN не завершена." : FullStatus());
            if (voiceMessage.StartsWith("UDP:", StringComparison.Ordinal))
                result += Environment.NewLine + "Отдельная проверка приложения:" + Environment.NewLine + voiceMessage;
            return result;
        }

        void Stop(string reason = "остановлен пользователем")
        {
            waitingToRetry = false;
            timer.Stop();
            voice.Enabled = false;
            openClient.Enabled = false;
            if (engine != null)
            {
                CancelLinkCheck();
                engine.Dispose();
                string previousReport = CurrentReport(reason);
                linkState = LinkState.Pending;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(reportFile));
                    File.WriteAllText(reportFile, previousReport);
                }
                catch (IOException) {}
                catch (UnauthorizedAccessException) {}
                engine = null;
                RenderLink();
            }
            SetVoice("");
            link.Enabled = browse.Enabled = refresh.Enabled = selective.Enabled = fullTun.Enabled = true;
            voice443.Enabled = !fullTun.Checked;
            connect.Text = T("Включить TUN","Enable TUN");
            SetStatus("Туннель выключен.");
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool first;
            using (var mutex = new Mutex(true, @"Local\DiscordTunnel.UI.1", out first))
            {
                if (first)
                {
                    using (var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, ReopenEvent))
                    using (var app = new App())
                    {
                        using (var ui = new WindowsFormsSynchronizationContext())
                        {
                            var wait = ThreadPool.RegisterWaitForSingleObject(reopen,
                                delegate { ui.Post(delegate { app.RestoreWindow(); }, null); }, null, Timeout.Infinite, false);
                            try { Application.Run(app); }
                            finally { wait.Unregister(null); }
                        }
                    }
                }
                else
                {
                    try { using (var reopen = EventWaitHandle.OpenExisting(ReopenEvent)) reopen.Set(); }
                    catch (WaitHandleCannotBeOpenedException)
                    {
                        MessageBox.Show(Language.ReadEnglish() ? "Discord Tunnel is already running." : "Discord Tunnel уже запущен.", "Discord Tunnel");
                    }
                }
            }
        }
    }
}
