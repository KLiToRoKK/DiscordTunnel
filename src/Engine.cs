using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DiscordTunnel
{
    internal sealed class Engine : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct JobLimits
        {
            public long processTime, jobTime;
            public uint flags;
            public UIntPtr minWorkingSet, maxWorkingSet;
            public uint maxProcesses;
            public UIntPtr affinity;
            public uint priority, scheduling;
            public ulong readOps, writeOps, otherOps, readBytes, writeBytes, otherBytes;
            public UIntPtr processMemory, jobMemory, peakProcessMemory, peakJobMemory;
        }

        [DllImport("kernel32", SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string name);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int info, ref JobLimits data, int length);
        [DllImport("kernel32", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32")] static extern bool AttachConsole(uint process);
        [DllImport("kernel32")] static extern bool FreeConsole();
        delegate bool ConsoleHandler(uint kind);
        // A null handler enables an inherited "ignore Ctrl+C" flag. That makes
        // every subsequent sing-box child ignore our shutdown request.
        static readonly ConsoleHandler HandleOwnInterrupt = kind => kind == 0;
        [DllImport("kernel32")] static extern bool SetConsoleCtrlHandler(ConsoleHandler handler, bool add);
        [DllImport("kernel32")] static extern bool GenerateConsoleCtrlEvent(uint kind, uint group);

        internal static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine");
        internal static readonly string Binary = Path.Combine(Folder, "sing-box.exe");
        readonly bool gracefulStop;
        internal Engine(bool gracefulStop = true) { this.gracefulStop = gracefulStop; }

        Process child;
        IntPtr job;
        internal volatile bool Ready, TunOpenConflict;
        internal Action Started;
        internal bool ForcedStop;
        internal volatile int HttpPort;
        internal volatile string Hint;
        internal readonly ProbeRoute Probe = new ProbeRoute();
        internal SessionReport Session;
        internal bool Ended { get { return child == null || child.HasExited; } }
        internal int ExitCode { get { child.WaitForExit(); return child.ExitCode; } }

        // Keep verified files open without write/delete sharing for the lifetime of this process.
        static readonly object verificationLock = new object();
        static FileStream verifiedBinary, verifiedLibrary;

        internal static void Verify()
        {
            lock (verificationLock)
            {
                if (verifiedBinary != null && verifiedLibrary != null) return;
                var binary = OpenVerified(Binary, "7BBEF1DEA9189EE12799AE834EA4B4658355DA25C47A21AD8804904C0CCD9410");
                try
                {
                    verifiedLibrary = OpenVerified(Path.Combine(Folder, "libcronet.dll"), "3217C6260FBCA5F16072E0B79735742F40109A63BB0FF88FD6B96DD6B54A2928");
                    verifiedBinary = binary;
                }
                catch { binary.Dispose(); throw; }
            }
        }

        static FileStream OpenVerified(string file, string hash)
        {
            var stream = File.OpenRead(file);
            try
            {
                using (var sha = SHA256.Create())
                    if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == hash) return stream;
                throw new IOException("Проверьте распаковку архива. Отсутствует или изменён файл " + Path.GetFileName(file) + ".");
            }
            catch { stream.Dispose(); throw; }
        }

        internal void Start(string config)
        {
            Verify();
            job = CreateJobObject(IntPtr.Zero, null);
            var limits = new JobLimits {flags = 0x2000}; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job == IntPtr.Zero || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf(limits)))
                throw new Win32Exception(Marshal.GetLastWin32Error());

            var info = new ProcessStartInfo(Binary, "run --disable-color -c stdin") {
                WorkingDirectory = Folder, CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            child = Process.Start(info);
            if (!AssignProcessToJobObject(job, child.Handle))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            child.OutputDataReceived += OnOutput;
            child.ErrorDataReceived += OnOutput;
            child.BeginErrorReadLine();
            child.BeginOutputReadLine();
            byte[] bytes = Encoding.UTF8.GetBytes(config);
            child.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
            child.StandardInput.BaseStream.Close();
        }

        void OnOutput(object sender, DataReceivedEventArgs e)
        {
            // Raw engine output can contain connection details. Only show fixed diagnostic messages.
            string line = e.Data ?? "";
            const string listening = "inbound/http[discord-http]: tcp server started at 127.0.0.1:";
            int marker = line.IndexOf(listening, StringComparison.Ordinal);
            int port;
            if (marker >= 0 && Int32.TryParse(line.Substring(marker + listening.Length), out port) && port > 0 && port <= 65535)
                HttpPort = port;
            Probe.Observe(line);
            if (Session != null) Session.Observe(line);
            if (line.Contains("sing-box started"))
            {
                Ready = true;
                var callback = Started;
                if (callback != null) callback();
            }
            if (line.StartsWith("FATAL", StringComparison.Ordinal))
            {
                TunOpenConflict = SessionReport.IsTunOpenConflict(line);
                Hint = "Ядро: " + SessionReport.ErrorKind(line) + ".";
            }
            else if (line.Contains("certificate") && line.Contains("error")) Hint = "Проверьте сертификат и SNI сервера.";
            else if (line.StartsWith("ERROR", StringComparison.Ordinal) && (line.Contains("timeout") || line.Contains("connection refused")))
                Hint = "Узел не ответил. Проверьте адрес, порт и доступность сервера.";
            else if (line.Contains("initialize outbound") || line.Contains("create outbound"))
                Hint = "Ядро отклонило настройки сервера. Проверьте ссылку.";
        }

        public void Dispose()
        {
            try
            {
                if (child != null && !child.HasExited)
                {
                    // A GUI launch gives the console application its own console.
                    if (gracefulStop && AttachConsole((uint)child.Id))
                    {
                        try
                        {
                            if (SetConsoleCtrlHandler(HandleOwnInterrupt, true) && GenerateConsoleCtrlEvent(0, 0))
                                child.WaitForExit(6500);
                        }
                        finally { FreeConsole(); } // Also unregisters our temporary handler.
                    }
                    if (!child.HasExited) { ForcedStop = true; child.Kill(); }
                    child.WaitForExit(2500);
                }
            }
            catch (InvalidOperationException) {}
            finally
            {
                if (job != IntPtr.Zero) { CloseHandle(job); job = IntPtr.Zero; }
                if (child != null) { child.Dispose(); child = null; }
            }
        }
    }
}
