using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace DiscordTunnel
{
    internal sealed class TunnelApp
    {
        internal readonly string Name;
        internal bool IsBrowser { get { return Name == "Chrome" || Name == "Edge"; } }
        readonly string executable;
        readonly string relativePath;

        TunnelApp(string name, string path)
        {
            Name = name;
            executable = Path.GetFileName(path);
            relativePath = path;
        }

        internal static readonly TunnelApp[] Catalog = {
            new TunnelApp("Chrome", @"Google\Chrome\Application\chrome.exe"),
            new TunnelApp("Edge", @"Microsoft\Edge\Application\msedge.exe"),
            new TunnelApp("Codex", @"Codex\Codex.exe"),
            new TunnelApp("Antigravity", @"Antigravity\Antigravity.exe")
        };

        static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        internal string[] Find()
        {
            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in new[] { Local, Path.Combine(Local, "Programs"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                string path = Path.Combine(root, relativePath);
                if (File.Exists(path)) files.Add(path);
            }
            try
            {
                foreach (string hive in new[] {"HKEY_CURRENT_USER", "HKEY_LOCAL_MACHINE"})
                {
                    string key = hive + @"\Software\Microsoft\Windows\CurrentVersion\App Paths\" + executable;
                    string path = (Registry.GetValue(key, "", "") as string ?? "").Trim('"');
                    if (File.Exists(path) && String.Equals(Path.GetFileName(path), executable, StringComparison.OrdinalIgnoreCase))
                        files.Add(path);
                }
                if (Name == "Codex") FindCodexPackages(files);
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
            catch (System.Security.SecurityException) {}

            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(executable)))
            using (process)
            {
                try
                {
                    var module = process.MainModule;
                    if (module == null) continue;
                    string path = module.FileName;
                    if (Name == "Codex" && !File.Exists(Path.Combine(Path.GetDirectoryName(path), "resources", "app.asar")))
                        continue;
                    if (File.Exists(path)) files.Add(path);
                }
                catch (System.ComponentModel.Win32Exception) {}
                catch (InvalidOperationException) {}
            }
            return files.ToArray();
        }

        static void FindCodexPackages(HashSet<string> files)
        {
            using (var packages = Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
            {
                if (packages == null) return;
                foreach (string id in packages.GetSubKeyNames())
                {
                    if (!id.StartsWith("OpenAI.Codex_", StringComparison.OrdinalIgnoreCase)) continue;
                    using (var package = packages.OpenSubKey(id))
                    {
                        string root = package == null ? null : package.GetValue("PackageRootFolder") as string;
                        if (String.IsNullOrEmpty(root)) continue;
                        foreach (var exe in new[] {"Codex.exe", "ChatGPT.exe"})
                        {
                            string path = Path.Combine(root, "app", exe);
                            if (File.Exists(path)) files.Add(path);
                        }
                    }
                }
            }
        }

        internal IEnumerable<string> Patterns(string[] files)
        {
            foreach (string file in files)
            {
                yield return "(?i)^" + DiscordClients.DirectoryPattern(file) + "$";
                if (Name != "Antigravity" && Name != "Codex") continue;
                string dir = DiscordClients.DirectoryPattern(Path.GetDirectoryName(file));
                if (Name == "Antigravity")
                    yield return "(?i)^" + dir + @"\\resources\\(?:bin|app\\extensions\\antigravity\\bin)\\language_server(?:_windows_(?:x64|arm64))?\.exe$";
                if (Name == "Codex")
                    yield return "(?i)^" + dir + @"\\resources\\(?:codex|codex-code-mode-host)\.exe$";
            }
            if (Name == "Codex" && files.Length > 0)
            {
                string root = DiscordClients.DirectoryPattern(Path.Combine(Local, "OpenAI", "Codex"));
                yield return "(?i)^" + root + @"\\bin\\[^\\]+\\(?:codex|codex-code-mode-host)\.exe$";
            }
        }
    }
}
