// Isolated D3D11/WARP integration test. This file isn't compiled into FrameGauge.exe.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using FrameGauge;

static class PresentLoop
{
    [StructLayout(LayoutKind.Sequential)]
    struct SwapDescription
    {
        public uint Width, Height, Numerator, Denominator, Format, Scanline, Scaling;
        public uint Samples, Quality, Usage, Buffers;
        public IntPtr Window;
        public int Windowed, Effect, Flags;
    }

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDeviceAndSwapChain(IntPtr adapter,int type,IntPtr software,uint flags,
        IntPtr levels,uint count,uint sdk,ref SwapDescription description,
        out IntPtr swap,out IntPtr device,out int feature,out IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int Submit(IntPtr chain,uint interval,uint flags);

    [STAThread]
    static int Main(string[] args)
    {
        bool renderOnly=args.Length==1 && args[0]=="--render-only";
        using (var form=new Form { Width=264,Height=158,Text="FrameGauge D3D11 test",ShowInTaskbar=false })
        using (var pm=new Present())
        {
            if (!renderOnly)
            {
                if (!Present.HasRights) throw new InvalidOperationException("Live test needs ETW trace rights.");
                pm.Start(null);
            }
            IntPtr chain=IntPtr.Zero, dev=IntPtr.Zero, ctx=IntPtr.Zero;
            try
            {
                form.Show();
                var desc=new SwapDescription { Width=240,Height=120,Format=28,Samples=1,Usage=32,Buffers=2,Window=form.Handle,Windowed=1 };
                int feature;
                Marshal.ThrowExceptionForHR(D3D11CreateDeviceAndSwapChain(IntPtr.Zero,5,IntPtr.Zero,0,IntPtr.Zero,0,7,
                    ref desc,out chain,out dev,out feature,out ctx));
                // IDXGISwapChain::Present, following IUnknown, IDXGIObject, IDXGIDeviceSubObject.
                var fn=Marshal.ReadIntPtr(Marshal.ReadIntPtr(chain),8*IntPtr.Size);
                var submit=(Submit)Marshal.GetDelegateForFunctionPointer(fn,typeof(Submit));
                var elapsed=Stopwatch.StartNew();
                int submitted=0;
                double? last=null;
                var pid=Process.GetCurrentProcess().Id;
                while (elapsed.Elapsed.TotalSeconds<7)
                {
                    Application.DoEvents();
                    Marshal.ThrowExceptionForHR(submit(chain,0,0));
                    submitted++;
                    Thread.Sleep(20);
                    if (!renderOnly)
                    {
                        if (!pm.Running) throw new InvalidOperationException(pm.Denied?"ETW access denied":"PresentMon exited");
                        last=pm.Data.Get(pid);
                    }
                }
                double rate=submitted/elapsed.Elapsed.TotalSeconds;
                Console.WriteLine("D3D11 WARP submitted {0:F2} FPS, live PresentMon {1:F2} FPS",rate,last);
                if (!renderOnly && (!last.HasValue || Math.Abs(last.Value/rate-1)>0.25)) return 1;
                return 0;
            }
            finally
            {
                foreach (var p in new[] {chain,ctx,dev}) if (p!=IntPtr.Zero) Marshal.Release(p);
            }
        }
    }
}
