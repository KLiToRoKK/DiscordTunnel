using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace DiscordTunnel
{
    internal static class DiscordLaunch
    {
        [DllImport("user32")] static extern IntPtr GetShellWindow();
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("kernel32", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("advapi32", SetLastError = true)] static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32", SetLastError = true)]
        static extern bool GetTokenInformation(IntPtr token, int kind, out int value, int size, out int used);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

        static Version AppVersion(string path)
        {
            string folder = new FileInfo(path).Directory.Name;
            Version version;
            return folder.StartsWith("app-", StringComparison.OrdinalIgnoreCase) && Version.TryParse(folder.Substring(4), out version)
                ? version : new Version(0,0);
        }

        internal static void Start(DiscordClients clients, string manual, int port)
        {
            string exe = clients.Files.Contains(manual ?? "") ? manual : clients.Files
                .OrderBy(path => Array.FindIndex(DiscordClients.Names, n => String.Equals(n, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)))
                .ThenByDescending(AppVersion).FirstOrDefault();
            if (exe == null) throw new InvalidOperationException("Выберите файл установленного Discord.");
            var running = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe));
            try
            {
                if (running.Length > 0) throw new InvalidOperationException("Полностью выйдите из Discord через трей и снова нажмите «Открыть Discord».");
            }
            finally { foreach (var p in running) p.Dispose(); }
            StartViaExplorer(exe, port);
        }
        internal static void StartViaExplorer(string exe, int port)
        {
            // Verify that the Explorer desktop can launch applications with ordinary rights.
            uint shellPid;
            if (GetWindowThreadProcessId(GetShellWindow(), out shellPid) == 0) throw new InvalidOperationException("Не найден рабочий стол пользователя.");
            var shell = OpenProcess(0x1000, false, shellPid);
            if (shell == IntPtr.Zero) throw new Win32Exception();
            try
            {
                IntPtr token;
                if (!OpenProcessToken(shell, 0x0008, out token)) throw new Win32Exception();
                try
                {
                    int elevated, used;
                    if (!GetTokenInformation(token, 20, out elevated, sizeof(int), out used)) throw new Win32Exception();
                    if (elevated != 0)
                        throw new InvalidOperationException("Для запуска Discord нужен обычный сеанс Windows без повышения прав.");
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(shell); }
            // Ask the current Explorer desktop to start the client in the interactive user's environment.
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")));
            object location = 0, root = 0;
            int hwnd;
            dynamic desktop = windows.FindWindowSW(ref location, ref root, 8, out hwnd, 1);
            if (desktop == null) throw new InvalidOperationException("Не найден рабочий стол Проводника.");
            desktop.Document.Application.ShellExecute(exe, "--proxy-server=http://127.0.0.1:" + port,
                Path.GetDirectoryName(exe), "open", 1);
        }
    }
}
