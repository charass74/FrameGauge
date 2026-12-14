using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace FrameGauge
{
    static class Clock
    {
        public static double Now { get { return (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency; } }
    }

    // Use source times, not the rate at which an ETW buffer or capture callback is delivered.
    sealed class Rate
    {
        struct Interval { public double Time, Ms; }
        readonly Queue<Interval> samples = new Queue<Interval>();
        double sumMs, lastArrival, last = -1;
        public int Count { get { return samples.Count; } }
        public double Age { get { return Clock.Now - lastArrival; } }

        public void Add(double time, double interval)
        {
            if (time < 0 || Double.IsNaN(time) || Double.IsInfinity(time) || time <= last) return;
            if (last >= 0 && time - last > 2) { samples.Clear(); sumMs = 0; last = -1; }
            if (interval < 0 && last >= 0) interval = (time-last)*1000;
            last = time;
            if (Double.IsNaN(interval) || interval <= 0 || interval > 2000) return;
            samples.Enqueue(new Interval { Time = time, Ms = interval });
            sumMs += interval;
            lastArrival = Clock.Now;
            while (samples.Count > 2048 || time - samples.Peek().Time > 1.0)
                sumMs -= samples.Dequeue().Ms;
        }

        public double? Value(double maxAge)
        {
            if (Age > maxAge || Count == 0 || sumMs <= 0) return null;
            return 1000.0 * Count / sumMs;
        }
    }

    sealed class PresentData
    {
        readonly object gate = new object();
        readonly Dictionary<int,Dictionary<string,Rate>> byPid = new Dictionary<int,Dictionary<string,Rate>>();
        int columns, pidIndex, chainIndex, secIndex, msIndex;

        public void Accept(string row)
        {
            if (String.IsNullOrEmpty(row)) return;
            string[] a = row.Split(',');
            if (a[0].Trim('\uFEFF').Equals("Application", StringComparison.OrdinalIgnoreCase))
            {
                for (int i=0; i<a.Length; ++i) a[i]=a[i].Trim().ToLowerInvariant();
                pidIndex = Array.IndexOf(a,"processid");
                chainIndex = Array.IndexOf(a,"swapchainaddress");
                secIndex = Array.IndexOf(a,"timeinseconds");
                msIndex = Array.IndexOf(a,"msbetweenpresents");
                columns = pidIndex > 0 && chainIndex > 0 && secIndex > 0 && msIndex > 0 ? a.Length : 0;
                return;
            }
            if (columns == 0 || a.Length < columns) return;
            // The executable name itself may contain commas. Other fields here are numeric.
            int extra = a.Length - columns;
            int pid;
            double seconds, ms;
            if (!Int32.TryParse(a[pidIndex+extra], out pid) || pid <= 0 ||
                !Double.TryParse(a[secIndex+extra], NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) ||
                !Double.TryParse(a[msIndex+extra], NumberStyles.Float, CultureInfo.InvariantCulture, out ms) || !(ms>0)) return;
            string swap = a[chainIndex+extra];
            lock (gate)
            {
                Dictionary<string,Rate> chains;
                Rate rate;
                if (!byPid.TryGetValue(pid, out chains)) byPid[pid] = chains = new Dictionary<string,Rate>();
                if (!chains.TryGetValue(swap, out rate)) chains[swap] = rate = new Rate();
                rate.Add(seconds, ms);
            }
        }

        public double? Get(int pid)
        {
            lock (gate)
            {
                Dictionary<string,Rate> chains;
                if (!byPid.TryGetValue(pid, out chains)) return null;
                Rate active = null;
                foreach (Rate r in chains.Values)
                    if (r.Age < 2.5 && r.Count > 0 && (active == null || r.Count > active.Count)) active = r;
                return active == null ? null : active.Value(2.5);
            }
        }

        public void Prune()
        {
            lock (gate)
            {
                foreach (int pid in new List<int>(byPid.Keys))
                {
                    var group = byPid[pid];
                    foreach (string swap in new List<string>(group.Keys))
                        if (group[swap].Age > 8) group.Remove(swap);
                    if (group.Count == 0) byPid.Remove(pid);
                }
            }
        }
    }

    // If RTSS is already providing statistics, use its documented read-only v2 shared section.
    static class Rtss
    {
        internal static double? Decode(uint now, uint start, uint end, uint frames)
        {
            uint ms = unchecked(end - start);
            if (ms == 0 || ms > 10000 || frames == 0 || unchecked(now - end) > 3000) return null;
            return 1000.0 * frames / ms;
        }

        public static double? Read(int pid)
        {
            try
            {
                using (var mm = MemoryMappedFile.OpenExisting("RTSSSharedMemoryV2", MemoryMappedFileRights.Read))
                using (var v = mm.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (v.Capacity < 20 || v.ReadUInt32(0) != 0x52545353 || v.ReadUInt32(4)>>16 != 2) return null;
                    long size = v.ReadUInt32(8), pos = v.ReadUInt32(12), count = v.ReadUInt32(16);
                    if (size < 280 || count > 4096 || pos + count*size > v.Capacity) return null;
                    for (int i=0; i<count; i++, pos+=size)
                    {
                        if (v.ReadInt32(pos) != pid) continue;
                        uint end = v.ReadUInt32(pos+272), start = v.ReadUInt32(pos+268), frames = v.ReadUInt32(pos+276);
                        if (v.ReadUInt32(pos+272) != end || v.ReadInt32(pos) != pid) return null;
                        return Decode(unchecked((uint)Environment.TickCount), start, end, frames);
                    }
                }
            }
            catch (FileNotFoundException) {}
            catch (UnauthorizedAccessException) {}
            catch (IOException) {}
            catch (ArgumentException) {}
            return null;
        }
    }

    // Explicitly selected window only. We count timestamps and immediately release each surface.
    sealed class WindowRate : IDisposable
    {
        [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IGraphicsCaptureItemInterop
        {
            IntPtr CreateForWindow(IntPtr hwnd, ref Guid iid);
            IntPtr CreateForMonitor(IntPtr hmon, ref Guid iid);
        }
        [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(IntPtr adapter, int type, IntPtr software, uint flags,
            IntPtr levels, uint n, uint sdk, out IntPtr device, out int actualLevel, out IntPtr context);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgi, out IntPtr device);

        IDirect3DDevice d3d;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        GraphicsCaptureItem item;
        volatile bool stopped;
        readonly Rate rate = new Rate();
        public bool Stopped { get { return stopped; } }
        public double? FPS { get { lock (rate) return stopped ? null : rate.Value(1.5); } }

        static IDirect3DDevice Device()
        {
            IntPtr dev=IntPtr.Zero, ctx=IntPtr.Zero, dxgi=IntPtr.Zero, result=IntPtr.Zero;
            try
            {
                int level;
                Marshal.ThrowExceptionForHR(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out dev, out level, out ctx));
                Guid iid = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
                Marshal.ThrowExceptionForHR(Marshal.QueryInterface(dev, ref iid, out dxgi));
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out result));
                return (IDirect3DDevice)Marshal.GetObjectForIUnknown(result);
            }
            finally
            {
                foreach (var ptr in new[] { result, dxgi, ctx, dev }) if (ptr != IntPtr.Zero) Marshal.Release(ptr);
            }
        }

        public void Start(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !GraphicsCaptureSession.IsSupported()) throw new NotSupportedException();
            var factory = (IGraphicsCaptureItemInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(GraphicsCaptureItem));
            Guid iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            IntPtr raw = factory.CreateForWindow(hwnd, ref iid);
            if (raw == IntPtr.Zero) throw new InvalidOperationException();
            try { item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(raw); }
            finally { Marshal.Release(raw); }
            d3d = Device();
            item.Closed += Closed;
            // A small cropped surface is enough to receive the window's frame timestamps.
            var size=item.Size;
            size.Width=Math.Min(64,size.Width);
            size.Height=Math.Min(64,size.Height);
            pool = Direct3D11CaptureFramePool.CreateFreeThreaded(d3d, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
            pool.FrameArrived += Frame;
            session = pool.CreateCaptureSession(item);
            session.IsCursorCaptureEnabled = false;
            session.StartCapture();
        }

        void Closed(GraphicsCaptureItem sender, object args) { stopped = true; }
        void Frame(Direct3D11CaptureFramePool sender, object args)
        {
            if (stopped) return;
            try
            {
                using (var frame = sender.TryGetNextFrame())
                {
                    if (frame != null)
                        lock (rate) rate.Add(frame.SystemRelativeTime.TotalSeconds, -1);
                }
            }
            catch (Exception) { stopped = true; }
        }

        public void Dispose()
        {
            stopped = true;
            if (item != null) item.Closed -= Closed;
            if (pool != null) pool.FrameArrived -= Frame;
            if (session != null) session.Dispose();
            if (pool != null) pool.Dispose();
            if (d3d != null) d3d.Dispose();
            item = null; session = null; pool = null; d3d = null;
        }
    }
}
