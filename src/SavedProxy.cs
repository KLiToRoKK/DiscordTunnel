using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DiscordTunnel
{
    internal static class SavedProxy
    {
        internal static readonly string PathName = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiscordTunnel", "proxy.bin");

        internal static string Read(string path)
        {
            if (!File.Exists(path)) return "";
            var data = File.ReadAllBytes(path);
            if (data.Length > 131072) throw new InvalidDataException();
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
        }

        internal static void Write(string path, string link)
        {
            if (link.Length == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, ProtectedData.Protect(Encoding.UTF8.GetBytes(link), null, DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
