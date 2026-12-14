using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace FrameGauge
{
    // One counter per physical engine. Add clients of the same engine before taking the peak.
    internal sealed class Load : IDisposable
    {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string source, IntPtr data, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr data, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint size, out uint count, IntPtr data);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);

        ulong idle, kernel, user;
        IntPtr query, counter, memory;
        uint capacity;
        int cycles;
        bool warm;
        readonly object gate = new object();
        readonly ManualResetEvent quit = new ManualResetEvent(false);
        readonly Thread worker;
        double? cpu, gpu;
        public void Get(out double? cpuValue, out double? gpuValue)
        {
            lock (gate) { cpuValue = cpu; gpuValue = gpu; }
        }

        public Load()
        {
            worker = new Thread(Poll) { IsBackground = true, Name = "CPU/GPU sampler" };
            worker.Start();
        }

        static double Limit(double x) { return Math.Max(0, Math.Min(100, x)); }
        internal static double? CpuUsage(ulong inactive, ulong kernelTime, ulong userTime)
        {
            ulong total = kernelTime + userTime; // kernel includes idle
            if (total == 0 || inactive > total) return null;
            return Limit(100.0 * (total - inactive) / total);
        }

        double? SampleCPU()
        {
            ulong i, k, u;
            if (!GetSystemTimes(out i, out k, out u)) return null;
            double? usage = kernel == 0 || i < idle || k < kernel || u < user ? null : CpuUsage(i-idle, k-kernel, u-user);
            idle = i; kernel = k; user = u;
            return usage;
        }

        void CloseGPU()
        {
            if (query != IntPtr.Zero) PdhCloseQuery(query);
            query = counter = IntPtr.Zero;
            warm = false;
        }

        internal static void AddEngine(Dictionary<string,double> totals, string name, double value)
        {
            if (name == null || Double.IsNaN(value) || Double.IsInfinity(value) || value < 0) return;
            int start = name.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            if (start < 0) return;
            int end = name.IndexOf("_engtype_", start, StringComparison.OrdinalIgnoreCase);
            if (end < 0) end = name.Length;
            string key = name.Substring(start, end-start);
            double before;
            totals.TryGetValue(key, out before);
            totals[key] = Limit(before + value);
        }

        internal static double? Peak(Dictionary<string,double> totals)
        {
            double? peak = null;
            foreach (double n in totals.Values) peak = Math.Max(peak ?? 0, n);
            return peak;
        }

        double? SampleGPU()
        {
            if (query == IntPtr.Zero)
            {
                if (cycles++ % 10 != 0) return null;
                if (PdhOpenQueryW(null, IntPtr.Zero, out query) != 0 ||
                    PdhAddEnglishCounterW(query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out counter) != 0)
                { CloseGPU(); return null; }
            }
            if (PdhCollectQueryData(query) != 0) { CloseGPU(); return null; }
            if (!warm) { warm = true; return null; }
            const uint format = 0x200 | 0x8000; // DOUBLE | NOCAP100
            for (int attempt = 0; attempt < 3; attempt++)
            {
                uint bytes = capacity, n;
                uint status = PdhGetFormattedCounterArrayW(counter, format, ref bytes, out n, memory);
                if (status == 0x800007D2 && bytes > 0 && bytes < 32*1024*1024)
                {
                    // Count can change between the sizing and data calls.
                    IntPtr bigger = Marshal.AllocHGlobal((int)bytes + 65536);
                    if (memory != IntPtr.Zero) Marshal.FreeHGlobal(memory);
                    memory = bigger;
                    capacity = bytes + 65536;
                    continue;
                }
                // PDH_FMT_COUNTERVALUE_ITEM_W is 24 bytes in this x64 build.
                if (status != 0 || n > capacity / 24) return null;
                var totals = new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < n; ++i)
                {
                    int offset = i*24;
                    uint state = (uint)Marshal.ReadInt32(memory, offset + 8);
                    if (state > 1) continue;
                    string name = Marshal.PtrToStringUni(Marshal.ReadIntPtr(memory, offset));
                    double value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(memory, offset + 16));
                    AddEngine(totals, name, value);
                }
                return Peak(totals);
            }
            return null;
        }

        void Poll()
        {
            try
            {
                do {
                    double? c = SampleCPU(), g = null;
                    try { g = SampleGPU(); }
                    catch (Exception) { CloseGPU(); }
                    lock (gate) { cpu = c; gpu = g; }
                } while (!quit.WaitOne(950));
            }
            finally
            {
                CloseGPU();
                if (memory != IntPtr.Zero) Marshal.FreeHGlobal(memory);
            }
        }

        public void Dispose()
        {
            quit.Set();
            if (worker.Join(1500)) quit.Dispose();
        }
    }
}
