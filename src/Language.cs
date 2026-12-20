using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace DiscordTunnel
{
    internal static class Language
    {
        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscordTunnel");
        static readonly string Preference = Path.Combine(Folder, "language.txt");

        internal static bool ReadEnglish()
        {
            try
            {
                var code = File.ReadAllText(Preference).Trim();
                if (code == "en" || code == "ru") return code == "en";
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "ru";
        }

        internal static void SaveEnglish(bool english)
        {
            try { Directory.CreateDirectory(Folder); File.WriteAllText(Preference, english ? "en" : "ru"); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }

        // Also render reports written by earlier Russian-only releases. Replace known labels
        // in a single pass so connection IDs, counters and protocol parameters stay intact.
        static readonly Dictionary<string,string> English = new Dictionary<string,string>
        {
            {"Проверьте адрес сервера и порт в ссылке.", "Check the server address and port in the link."},
            {"Путь транспорта должен быть в параметрах ссылки.", "Specify the transport path in the link parameters."},
            {"В ссылке повторяется параметр.", "The link contains a duplicate parameter."},
            {"Укажите порт сервера в ссылке.", "Specify the server port in the link."},
            {"Вставьте ссылку VLESS, Hysteria или Hysteria 2.", "Paste a VLESS, Hysteria or Hysteria 2 link."},
            {"Приложение пока не поддерживает параметр", "Unsupported parameter"},
            {"В ссылке есть неизвестный параметр.", "The link contains an unknown parameter."},
            {"Некорректное значение параметра проверки TLS.", "Invalid TLS verification setting."},
            {"Проверьте UUID в ссылке VLESS.", "Check the UUID in the VLESS link."},
            {"Для packetEncoding поддерживаются xudp, auto, packet, packetaddr и none.", "Supported packetEncoding values: xudp, auto, packet, packetaddr and none."},
            {"Для этого шифрования VLESS нужна другая сборка ядра.", "This VLESS encryption requires a different engine build."},
            {"Неподдерживаемый режим flow в ссылке VLESS.", "Unsupported VLESS flow."},
            {"Неподдерживаемый режим TLS в ссылке VLESS.", "Unsupported TLS mode in the VLESS link."},
            {"Для REALITY нужны параметры pbk и sni.", "REALITY requires pbk and sni."},
            {"Поддерживается TCP без дополнительного заголовка.", "TCP requires an unmodified header."},
            {"Поддерживается режим gRPC gun.", "Use gun mode for gRPC."},
            {"Для VLESS поддерживаются транспорты TCP, WebSocket и gRPC.", "Supported VLESS transports: TCP, WebSocket and gRPC."},
            {"Поддерживается обфускация Hysteria 2 salamander.", "Use salamander obfuscation for Hysteria 2."},
            {"В ссылке отсутствует пароль обфускации.", "The link is missing an obfuscation password."},
            {"Для Hysteria 1 нужен режим UDP и пароль в параметре auth.", "Hysteria 1 requires UDP and a password in the auth parameter."},
            {"Для Hysteria 1 укажите upmbps и downmbps.", "Specify upmbps and downmbps for Hysteria 1."},
            {"Для Hysteria 1 поддерживается обфускация xplus.", "Use xplus obfuscation for Hysteria 1."},
            {"Отсутствует пароль obfsParam.", "Missing obfsParam password."},
            {"Выберите файл установленного Discord.", "Choose an installed Discord executable."},
            {"Полностью выйдите из Discord через трей и снова нажмите «Открыть Discord».", "Quit Discord from the system tray, then click Open Discord again."},
            {"Не найден рабочий стол пользователя.", "The user desktop could not be found."},
            {"Для запуска Discord нужен обычный сеанс Windows без повышения прав.", "Launch Discord from a standard Windows desktop session."},
            {"Не найден рабочий стол Проводника.", "The Explorer desktop could not be found."},
            {"Проверьте распаковку архива. Отсутствует или изменён файл", "Extract the entire archive. Missing or modified file:"},
            {"Проверьте сертификат и SNI сервера.", "Check the server certificate and SNI."},
            {"Узел не ответил. Проверьте адрес, порт и доступность сервера.", "The server did not respond. Check its address, port and availability."},
            {"Ядро отклонило настройки сервера. Проверьте ссылку.", "The engine rejected the server settings. Check the link."},
            {"Ядро:", "Engine:"}, {"Код выхода", "Exit code"},
            {"Отключаем TUN…", "Disconnecting TUN…"},
            {"Туннель выключен.", "Tunnel off."}, {"Создаётся сетевой интерфейс…", "Creating the network interface…"},
            {"Не удалось запустить ядро. Проверьте распаковку архива и права доступа.", "Engine startup failed. Check the extracted files and permissions."},
            {"За 25 секунд ядро не подтвердило запуск TUN.", "The engine did not confirm TUN startup within 25 seconds."},
            {"Проверяем IPv6 через прокси…", "Checking IPv6 through the proxy…"},
            {"Весь ПК: HTTPS работает. DNS использует только IPv4.", "Entire PC: HTTPS works. DNS is using IPv4 only."},
            {"Весь ПК: проверка HTTPS через TUN прошла.", "Entire PC: HTTPS check through TUN passed."},
            {"Маршрут через TUN не подтверждён. Проверьте другие VPN и повторите проверку.", "TUN route unconfirmed. Check other VPNs and retry."},
            {"DNS не смог найти адреса проверочных сайтов.", "DNS could not resolve the test sites."},
            {"TUN запущен, но выход по HTTPS не подтверждён.", "TUN started, but the HTTPS check failed."},
            {"Проверка TUN не завершена.", "TUN check incomplete."},
            {"Проверяем системный маршрут и HTTPS…", "Checking system routing and HTTPS…"},
            {"Туннель остановлен.", "Tunnel stopped."}, {"Полный TUN включён для всего ПК.", "Full TUN is active for the entire PC."},
            {"TUN включён для Discord.", "Discord TUN is active."}, {"Запустите Discord обычным способом.", "Launch Discord normally."},
            {"Для HTTP-прокси запустите клиент кнопкой «Открыть Discord».", "Click Open Discord to use the local HTTP proxy."},
            {"Проверяем UDP и голосовой WebSocket…", "Testing UDP and the voice WebSocket…"},
            {"Не удалось завершить проверку голоса.", "The voice test could not finish."},
            {"нет адреса IPv4", "no IPv4 address"}, {"привязка к интерфейсу", "interface binding"},
            {"повторный запрос", "repeat request"}, {"нет повторного ответа", "no second reply"},
            {"HTTP 101 за", "HTTP 101 in"}, {"мс", "ms"},
            {"получен ответ STUN", "received STUN response"}, {"получено приветствие Discord", "received Discord Hello"},
            {"приветствие Discord", "Discord Hello"}, {"истекло время ожидания", "timed out"},
            {"неожиданный ответ", "unexpected response"}, {"ошибка соединения", "connection error"},
            {"маршрут не подтверждён", "route unconfirmed"}, {"нет адреса шлюза в журнале Discord", "no gateway in the Discord log"},
            {"журнал Discord недоступен", "Discord log unavailable"}, {"нет доступа к журналу Discord", "access to the Discord log denied"},
            {"Голосовой WebSocket", "Voice WebSocket"}, {"Отдельная проверка приложения:", "Application voice test:"},
            {"Предыдущий отчёт недоступен.", "Previous report unavailable."}, {"Нет доступа к предыдущему отчёту.", "Access to the previous report was denied."},
            {"диагностика сеанса", "session diagnostics"}, {"Режим:", "Mode:"}, {"полный TUN для всего ПК", "full TUN for the entire PC"},
            {"выборочный TUN для Discord", "selective TUN for Discord"}, {"IPv4 и IPv6", "IPv4 and IPv6"},
            {"Голосовой шлюз через локальный HTTP CONNECT, запросов:", "Voice gateway requests via local HTTP CONNECT:"},
            {"Начало UTC", "Started UTC"}, {"Состояние:", "State:"}, {"Перенос WebSocket на 443:", "Voice WebSocket port override (443):"},
            {"Последняя ошибка Edge в ядре:", "Last Edge error in the engine:"},
            {"Распознано голосовых TCP-маршрутов", "Recognized voice TCP routes"},
            {"Внешний FakeIP голосового шлюза, прокси получил имя / IP:", "External voice gateway FakeIP, hostname / IP sent to proxy:"},
            {"Ошибок DNS голосового шлюза:", "Voice gateway DNS errors:"}, {"Последняя ошибка соединения:", "Last connection error:"},
            {"Фатальная ошибка:", "Fatal error:"}, {"TUN включён", "TUN active"}, {"включён", "on"}, {"выключен", "off"},
            {"остановлен пользователем", "stopped by user"}, {"ошибка запуска", "startup error"}, {"запуск", "starting"},
            {"голосовой шлюз", "voice gateway"}, {"сертификат TLS", "TLS certificate"}, {"тайм-аут", "timeout"},
            {"соединение отклонено", "connection refused"}, {"соединение сброшено", "connection reset"},
            {"нет маршрута", "no route"}, {"недостаточно прав", "insufficient permissions"},
            {"запуск адаптера TUN", "starting the TUN adapter"}, {"настройка маршрута TUN", "setting the TUN route"},
            {"назначение адреса TUN", "assigning the TUN address"}, {"открытие адаптера TUN", "opening the TUN adapter"},
            {"Windows ещё освобождает адрес TUN. При запуске проверим его снова.", "Windows is still releasing the TUN address. It will be checked again on startup."},
            {"Windows не освободила адаптер TUN. Повторите подключение.", "Windows has not released the TUN adapter. Try connecting again."},
            {"Адаптер занят. Повторяем подключение с резервным именем…", "Adapter busy. Retrying with an alternate name…"},
            {"Адрес TUN занят другим интерфейсом.", "Another interface is using the TUN address."},
            {"Остановите конфликтующий туннель и повторите подключение.", "Stop the conflicting tunnel and reconnect."},
            {"Не удалось проверить приложения. Нажмите «Найти снова».", "Could not detect applications. Click Scan again."},
            {"Не удалось сохранить список приложений.", "Could not save app selection."},
            {"приложение не найдено. Проверьте выбор в настройках.", "app not found. Check your selection in Settings."},
            {"TUN включён для Discord и выбранных приложений.", "TUN is active for Discord and selected apps."},
            {"ресурс уже занят", "resource already in use"}, {"ресурс не найден", "resource not found"},
            {"адаптер TUN", "TUN adapter"}, {"настройки прокси", "proxy settings"}, {"соединение закрыто", "connection closed"},
            {"ошибка ядра", "engine error"}, {"прокси", "proxy"}, {"напрямую", "direct"}, {"нет", "none"}
        };
        static readonly Regex KnownText = new Regex("(?<![А-Яа-яЁё])(?:" +
            String.Join("|",English.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape)) + ")(?![А-Яа-яЁё])",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal static string ToEnglish(string text)
        {
            return String.IsNullOrEmpty(text) ? text : KnownText.Replace(text,m => English[m.Value]);
        }
    }
}
