using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FrameGauge
{
    static class Checks
    {
        static readonly StringBuilder log=new StringBuilder();
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,uint cmd);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long point);
        static void Require(bool value, string name)
        {
            if (!value) throw new InvalidOperationException(name);
            log.AppendLine("PASS  "+name);
        }
        static void Near(double? actual, double expected, string name)
        {
            Require(actual.HasValue && Math.Abs(actual.Value-expected)<0.001,name+" = "+actual);
        }
        public static int Run(string mode)
        {
            try
            {
                if (mode=="--self-test") Metrics();
                else Interface(mode=="--exercise",mode=="--borderless-test");
                return 0;
            }
            catch (Exception e) { log.AppendLine(e.ToString()); return 1; }
            finally { File.WriteAllText(mode.Substring(2)+".txt",log.ToString()); }
        }
        static void Metrics()
        {
            Require(Environment.Is64BitProcess, "x64");
            Require(Present.Verified(),"PresentMon resource SHA-256");
            Near(Load.CpuUsage(40,60,40),60,"kernel includes idle");
            Require(!Load.CpuUsage(0,0,0).HasValue,"undefined CPU sample");
            var engines=new Dictionary<string,double>();
            Load.AddEngine(engines,"pid_1_luid_1_phys_0_eng_0_engtype_3D",48);
            Load.AddEngine(engines,"pid_2_luid_1_phys_0_eng_0_engtype_3D",41);
            Load.AddEngine(engines,"pid_1_luid_1_phys_0_eng_1_engtype_Copy",52);
            Load.AddEngine(engines,"pid_1_luid_2_phys_0_eng_0_engtype_3D",60);
            Near(Load.Peak(engines),89,"GPU per-engine aggregation across adapters");
            Load.AddEngine(engines,"pid_1_luid_2_phys_0_eng_0_engtype_3D",60);
            Near(Load.Peak(engines),100,"GPU percentage cap");
            Near(Rtss.Decode(50,UInt32.MaxValue-49,50,6),60,"RTSS clock rollover");
            Require(!Rtss.Decode(9000,1000,2000,50).HasValue,"discard stale RTSS entries");
            RtssOsd.Check(Require);
            var rate=new Rate();
            for (int i=0;i<=240;i++) rate.Add(i/120.0,-1);
            rate.Add(2,-1);
            Near(rate.Value(1.5),120,"120 Hz stream, skip duplicate times");
            rate.Add(10,-1);
            Require(!rate.Value(1.5).HasValue,"reset after pause");
            var data=new PresentData();
            data.Accept("Application,ProcessID,SwapChainAddress,TimeInSeconds,msBetweenPresents");
            data.Accept("test.exe,1,0x1,0.01,10");
            data.Accept("test.exe,1,0x2,0.02,50");
            data.Accept("app,with,comma.exe,1,0x1,0.04,30");
            data.Accept("test.exe,1,0x1,0.05,NA");
            data.Accept("test.exe,2,0x1,0.01,20");
            Near(data.Get(1),50,"weighted intervals and independent swap chains");
            Require(!data.Get(3).HasValue,"unknown PID");
            using (var pm=new Present())
            {
                pm.Start("sample.etl");
                pm.FinishTrace();
                Near(pm.Data.Get(10792),68.8827579206108,"PresentMon 2.6.1 official ETL replay");
            }
        }
        static void Snapshot(Window window,string file)
        {
            var root=(FrameworkElement)window.Content;
            window.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling((root.ActualWidth+root.Margin.Left+root.Margin.Right)*1.5),
                (int)Math.Ceiling((root.ActualHeight+root.Margin.Top+root.Margin.Bottom)*1.5),144,144,PixelFormats.Pbgra32);
            bitmap.Render(window);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream=File.Create(file)) png.Save(stream);
        }
        static bool Above(IntPtr hud,IntPtr other)
        {
            for(int i=0;i<2000 && other!=IntPtr.Zero;i++)
            {
                other=GetWindow(other,3); // GW_HWNDPREV
                if (other==hud) return true;
            }
            return false;
        }

        static void Interface(bool exercise, bool borderless)
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
            using (var ui=new Dashboard(true))
            {
                app.MainWindow=ui.Main;
                var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(exercise?32:250) };
                Window test=null;
                int frames=0;
                double start=0;
                Exception failed=null;
                ui.Main.Loaded+=delegate {
                    try
                    {
                        if (borderless)
                        {
                            test=new Window { Left=0,Top=0,Width=SystemParameters.PrimaryScreenWidth,Height=SystemParameters.PrimaryScreenHeight,
                                ShowActivated=false,Topmost=true,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                                Content="FrameGauge  •  Borderless display test",Foreground=Brushes.White,Background=Brushes.DarkSlateBlue };
                            test.Show();
                        }
                        else if (exercise)
                        {
                            test=new Window { Width=340,Height=150,Top=0,Left=0,ShowInTaskbar=false,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,
                                              ShowActivated=false,Topmost=true,Background=Brushes.Teal,Content="FrameGauge  •  HUD test",Foreground=Brushes.White };
                            test.Show();
                            var box=(ComboBox)ui.Main.FindName("Game");
                            box.ItemsSource=new[] { new Target(),new Target { Name="FrameGauge",Title="Test",Pid=Native.Self,Handle=new WindowInteropHelper(test).Handle } };
                            box.SelectedIndex=1;
                        }
                        start=Clock.Now;
                        timer.Start();
                    }
                    catch (Exception e) { failed=e; ui.Main.Close(); }
                };
                timer.Tick+=delegate {
                    try
                    {
                        ++frames;
                        if (exercise) test.Background=new SolidColorBrush(Color.FromRgb(15,45,(byte)(65+frames%160)));
                        if (frames<(exercise?150:10)) return;
                        timer.Stop();
                        var handle=ui.HudHandle;
                        int flags=Native.GetWindowLong(handle,-20);
                        Require(ui.Hud.IsVisible && (flags & (Native.HudFlags|8))==(Native.HudFlags|8), "topmost, click-through, no focus, tool window");
                        Native.Rect rect;
                        Native.GetWindowRect(handle,out rect);
                        Require(rect.Left>=0 && rect.Top>=0 && rect.Left<100 && rect.Top<100,"top left "+rect.Left+","+rect.Top);
                        if (borderless)
                        {
                            var backdrop=new WindowInteropHelper(test).Handle;
                            Require(Above(handle,backdrop),"HUD above borderless full-screen window");
                            long inside=((long)(rect.Top+15)<<32) | (uint)(rect.Left+22);
                            Require(WindowFromPoint(inside)==backdrop,"hit test reaches the full-screen window through the HUD");
                            Require(Native.GetForegroundWindow()!=handle,"HUD has no keyboard focus");
                        }
                        if (exercise)
                        {
                            Require(Above(handle,new WindowInteropHelper(test).Handle),"HUD above newly opened topmost window");
                            double actual=frames/(Clock.Now-start);
                            string text=((TextBlock)ui.Hud.FindName("Fps")).Text;
                            double measured;
                            Require(Double.TryParse(text,out measured) && Math.Abs(measured/actual-1)<0.30,
                                "Windows Graphics Capture measured "+text+" Hz, test timer "+actual+" Hz");
                            Require(((TextBlock)ui.Hud.FindName("FpsLabel")).Text=="≈ FPS","mark estimates in the HUD");
                        }
                        Require(((TextBlock)ui.Main.FindName("Cpu")).Text!="—","live CPU");
                        log.AppendLine("CPU "+((TextBlock)ui.Main.FindName("Cpu")).Text+", GPU "+((TextBlock)ui.Main.FindName("Gpu")).Text);
                        if (exercise)
                        {
                            Snapshot(ui.Main,"Dashboard.png");
                            Snapshot(ui.Hud,"HUD.png");
                        }
                        ((CheckBox)ui.Main.FindName("Small")).IsChecked=true;
                        ui.Hud.UpdateLayout();
                        Require(((StackPanel)ui.Hud.FindName("Details")).Visibility==Visibility.Collapsed,"FPS-only HUD");
                        ui.Main.WindowState=WindowState.Minimized;
                        Require(ui.Hud.IsVisible,"HUD independent of minimized dashboard");
                        ((CheckBox)ui.Main.FindName("ShowHud")).IsChecked=false;
                        Require(!ui.Hud.IsVisible,"hide HUD");
                        ((CheckBox)ui.Main.FindName("ShowHud")).IsChecked=true;
                        Require(ui.Hud.IsVisible,"restore HUD");
                    }
                    catch (Exception e) { failed=e; }
                    finally
                    {
                        if (!timer.IsEnabled)
                        {
                            if (test!=null) test.Close();
                            ui.Main.Close();
                        }
                    }
                };
                app.Run(ui.Main);
                if (failed!=null) throw failed;
            }
        }
    }
}
