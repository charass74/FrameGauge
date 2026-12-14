using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace FrameGauge
{
    // One uniquely named trace per instance. No changes to existing sessions or OS permissions.
    sealed class Present : IDisposable
    {
        internal const string Hash = "809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a";
        const string Options = "--output_stdout --no_console_stats --no_track_input --no_track_display --no_track_gpu --v1_metrics";
        readonly string name = "FrameGauge-"+Guid.NewGuid().ToString("N");
        string directory, exe;
        Process process;
        FileStream held;
        IntPtr job;
        volatile bool denied;
        public readonly PresentData Data = new PresentData();

        public static bool HasRights
        {
            get
            {
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    var principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator) ||
                           principal.IsInRole(new SecurityIdentifier("S-1-5-32-559"));
                }
            }
        }
        public bool Running { get { return process != null && !process.HasExited; } }
        public bool Denied { get { return denied; } }

        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attr,string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int kind, IntPtr info, int size);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        static IntPtr BindLifetime(Process child)
        {
            // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, x64. Kill this helper if the GUI crashes.
            IntPtr j = CreateJobObject(IntPtr.Zero, null);
            if (j == IntPtr.Zero) return j;
            var data = new byte[144];
            data[17] = 0x20; // LimitFlags = 0x2000, KILL_ON_JOB_CLOSE
            var buffer = Marshal.AllocHGlobal(data.Length);
            try
            {
                Marshal.Copy(data,0,buffer,data.Length);
                if (SetInformationJobObject(j,9,buffer,data.Length) && AssignProcessToJobObject(j,child.Handle)) return j;
            }
            finally { Marshal.FreeHGlobal(buffer); }
            CloseHandle(j);
            return IntPtr.Zero;
        }

        static string Sha(Stream stream)
        {
            using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }

        internal static Stream Embedded()
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream("PresentMon.exe");
        }

        public static bool Verified()
        {
            using (var binary = Embedded()) return binary != null && Sha(binary)==Hash;
        }

        ProcessStartInfo Config(string args)
        {
            return new ProcessStartInfo(exe, args+" --session_name "+name)
            {
                UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Environment.SystemDirectory,
                RedirectStandardOutput=true, RedirectStandardError=true
            };
        }

        public void Start(string trace)
        {
            directory=Path.Combine(Path.GetTempPath(),name);
            Directory.CreateDirectory(directory);
            exe=Path.Combine(directory,"PresentMon.exe");
            using (var binary = Embedded())
            using (var file = new FileStream(exe,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                binary.CopyTo(file);
            held = new FileStream(exe,FileMode.Open,FileAccess.Read,FileShare.Read);
            if (Sha(held)!=Hash) throw new InvalidDataException("PresentMon SHA-256");
            string args = Options;
            if (trace != null) args += " --etl_file \""+Path.GetFullPath(trace)+"\"";
            var child = new Process { StartInfo = Config(args) };
            child.OutputDataReceived += delegate(object sender,DataReceivedEventArgs e) { Data.Accept(e.Data); };
            child.ErrorDataReceived += delegate(object sender,DataReceivedEventArgs e) {
                if (e.Data!=null && e.Data.IndexOf("access denied",StringComparison.OrdinalIgnoreCase)>=0) denied=true;
            };
            child.Start();
            process=child;
            job=BindLifetime(child);
            child.BeginOutputReadLine();
            child.BeginErrorReadLine();
        }

        internal void FinishTrace()
        {
            if (!process.WaitForExit(20000)) throw new TimeoutException();
            process.WaitForExit(); // flush asynchronous reads
            if (process.ExitCode != 0) throw new InvalidDataException("ETL exit "+process.ExitCode);
        }

        public void Dispose()
        {
            try
            {
                if (Running)
                {
                    using (var stop=Process.Start(Config("--terminate_existing_session")))
                    {
                        if (!stop.WaitForExit(1600)) stop.Kill();
                    }
                    if (!process.WaitForExit(1200)) { process.Kill(); process.WaitForExit(800); }
                }
            }
            catch (Exception) { }
            finally
            {
                if (job!=IntPtr.Zero) { CloseHandle(job); job=IntPtr.Zero; }
                if (process!=null) { process.Dispose(); process=null; }
                if (held!=null) { held.Dispose(); held=null; }
                try
                {
                    if (exe!=null) File.Delete(exe);
                    if (directory!=null) Directory.Delete(directory, false);
                }
                catch (IOException) {}
                catch (UnauthorizedAccessException) {}
            }
        }
    }
}
