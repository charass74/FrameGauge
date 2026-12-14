using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FrameGauge
{
    sealed class Trace
    {
        readonly Canvas canvas;
        readonly Brush ink;
        readonly List<double?> points=new List<double?>();
        readonly bool fps;
        public Trace(Window owner,string element,string brush)
        {
            canvas=(Canvas)owner.FindName(element);
            ink=(Brush)owner.FindResource(brush);
            fps=element=="FpsTrace";
            canvas.SizeChanged+=delegate { Draw(); };
        }
        public void Clear() { points.Clear(); Draw(); }
        public void Sample(double? v)
        {
            if (points.Count>=60) points.RemoveAt(0);
            points.Add(v);
            Draw();
        }
        void Draw()
        {
            double w=canvas.ActualWidth, h=canvas.ActualHeight;
            if (w<6 || h<6) return;
            double max=fps?Math.Max(60,30*Math.Ceiling((points.Count>0?(points.Max()??0):0)/30)):100;
            canvas.Children.Clear();
            for (int i=0; i<=2; i++)
            {
                double y=2+(h-4)*i/2;
                canvas.Children.Add(new Line { X1=0, Y1=y, X2=w,Y2=y,Stroke=Brushes.White,Opacity=0.09 });
            }
            Polyline run=null;
            double x=0, lastY=0;
            for (int i=0; i<points.Count; i++)
            {
                if (!points[i].HasValue) { run=null; continue; }
                if (run==null)
                {
                    run=new Polyline { Stroke=ink, StrokeThickness=2, StrokeLineJoin=PenLineJoin.Round, StrokeEndLineCap=PenLineCap.Round };
                    canvas.Children.Add(run);
                }
                x=w*(60-points.Count+i)/59;
                lastY=2+(h-4)*(1-Math.Min(1,points[i].Value/max));
                run.Points.Add(new Point(x,lastY));
            }
            if (run!=null)
            {
                var dot=new Ellipse { Width=6, Height=6, Fill=ink };
                Canvas.SetLeft(dot,x-3); Canvas.SetTop(dot,lastY-3); canvas.Children.Add(dot);
            }
        }
    }

    sealed class Dashboard : IDisposable
    {
        const int Shortcut=0x46A;
        public readonly Window Main=WindowFrom("Main.xaml");
        public readonly Window Hud=WindowFrom("Hud.xaml");
        readonly CheckBox show, compact, embedded;
        readonly RtssOsd osd = new RtssOsd();
        readonly ComboBox choices;
        readonly Button mode;
        readonly DispatcherTimer timer;
        readonly Trace cpuHistory,gpuHistory,fpsHistory;
        readonly Load load=new Load();
        readonly bool testing;
        Present pm;
        WindowRate estimate;
        Target target;
        IntPtr mainHandle, hudHandle, previousForeground;
        bool updating, hotKey, disposed, blocked, fallback;
        double? fps, cpu, gpu;
        int iteration;
        string alert;
        public IntPtr HudHandle { get { return hudHandle; } }

        static Window WindowFrom(string name)
        {
            using (Stream data=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return (Window)XamlReader.Load(data);
        }
        static void Set(Window w, string id, string value)
        {
            var field=(TextBlock)w.FindName(id);
            if (field.Text!=value) field.Text=value;
        }
        T Control<T>(string id) where T:FrameworkElement { return (T)Main.FindName(id); }
        public Dashboard(bool testMode)
        {
            testing=testMode;
            if (testing) { Main.ShowActivated=false; Main.ShowInTaskbar=false; }
            var logo=new BitmapImage();
            using (var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("FrameGauge.png"))
            {
                logo.BeginInit(); logo.CacheOption=BitmapCacheOption.OnLoad; logo.StreamSource=s; logo.EndInit(); logo.Freeze();
            }
            Main.Icon=logo;
            Control<Image>("Brand").Source=logo;
            show=Control<CheckBox>("ShowHud");
            compact=Control<CheckBox>("Small");
            embedded=Control<CheckBox>("Rtss");
            choices=Control<ComboBox>("Game");
            mode=Control<Button>("Elevate");
            cpuHistory=new Trace(Main,"CpuTrace","Blue");
            gpuHistory=new Trace(Main,"GpuTrace","Lilac");
            fpsHistory=new Trace(Main,"FpsTrace","Mint");
            Main.SourceInitialized+=delegate {
                mainHandle=new WindowInteropHelper(Main).Handle;
                Native.DarkCaption(mainHandle);
                if (!testing)
                {
                    hotKey=Native.RegisterHotKey(mainHandle,Shortcut,0x4003,0x79); // Ctrl+Alt+F10
                    if (!hotKey) Set(Main,"Key","快捷鍵已被占用");
                    HwndSource.FromHwnd(mainHandle).AddHook(Messages);
                }
            };
            Hud.SourceInitialized+=delegate {
                hudHandle=new WindowInteropHelper(Hud).Handle;
                Native.MakeHud(hudHandle);
            };
            Control<Button>("Refresh").Click+=delegate { Refresh(); };
            Control<Button>("Help").Click+=delegate { Help(); };
            choices.SelectionChanged+=delegate { if (!updating) SelectGame(); };
            mode.Click+=delegate { ChangeMode(); };
            show.Checked+=delegate { Position(); };
            show.Unchecked+=delegate { Position(); };
            compact.Checked+=delegate { Position(); };
            compact.Unchecked+=delegate { Position(); };
            embedded.Checked+=delegate {
                if (osd.TryEnable()) Position();
                else { embedded.IsChecked=false; alert="其他 FrameGauge 視窗正在使用 RTSS。"; }
            };
            embedded.Unchecked+=delegate { osd.Dispose(); alert=null; Position(); };
            timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(500) };
            timer.Tick+=delegate { Tick(); };
            Main.Loaded+=delegate {
                if (!testing && Present.HasRights) StartPresent();
                Refresh();
                Follow();
                Tick(); timer.Start();
            };
            Main.Closed+=delegate { Dispose(); };
        }

        IntPtr Messages(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if (message==0x0312 && w.ToInt32()==Shortcut)
            {
                show.IsChecked=show.IsChecked!=true;
                handled=true;
            }
            return IntPtr.Zero;
        }

        void Help()
        {
            MessageBox.Show(Main,
                "1. 一般模式：從選單指定遊戲視窗。若沒有 RTSS 讀數，Windows 會擷取該視窗以統計更新時間，可能顯示系統邊框。切回「自動」即停止擷取。\n\n"+
                "2. PresentMon：允許系統管理員重新啟動後，可自動追蹤前景程式的畫格提交率。也能指定遊戲。部分遊戲或顯示模式可能不提供資料。\n\n"+
                "3. Ctrl + Alt + F10 切換浮窗。主視窗縮小後仍可使用。若遊戲獨佔螢幕，請使用無邊框全螢幕。\n\n"+
                "4. 若已安裝並啟用 RTSS 的遊戲內顯示，可勾選「RTSS 內嵌」。支援時會改用 RTSS 的全域位置與樣式，其他使用 RTSS 的遊戲也看得到數字。取消勾選可回到桌面浮窗。\n\n"+
                "≈ FPS 是視窗更新率估計，受螢幕更新率限制。— 表示暫無資料。全程不儲存或上傳畫面。\n\n"+
                "FrameGauge 1.0.0  ·  內含 Intel PresentMon 2.6.1（MIT）",
                "FrameGauge 使用說明", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        bool HasPresent { get { return pm!=null && pm.Running; } }
        bool Manual { get { return choices.SelectedIndex>0; } }

        void StartPresent()
        {
            pm=new Present();
            try { pm.Start(null); }
            catch (Exception) {
                pm.Dispose(); pm=null;
                alert="PresentMon 無法啟動。請從清單選擇遊戲以估算 FPS。";
            }
        }

        void ChangeMode()
        {
            if (HasPresent)
            {
                if (!Manual)
                {
                    choices.IsDropDownOpen=true;
                    return;
                }
                fallback=!fallback;
                SelectGame();
                return;
            }
            try
            {
                var cfg=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location)
                    { UseShellExecute=true, Verb="runas", WorkingDirectory=Environment.SystemDirectory };
                using (var started=Process.Start(cfg)) if (started!=null) Main.Close();
            }
            catch (System.ComponentModel.Win32Exception) { alert="未啟用 PresentMon。可從清單選擇遊戲，使用視窗估算。"; }
        }

        void Refresh()
        {
            var selected=Manual?target:null;
            var list=Native.Choices();
            int index=selected==null?0:list.FindIndex(t=>t.Handle==selected.Handle && t.Pid==selected.Pid);
            updating=true;
            choices.ItemsSource=list;
            choices.SelectedIndex=Math.Max(0,index);
            updating=false;
            if (index<0) { SelectGame(); alert="原視窗已關閉，請重新選擇。"; }
            else if (index>0) target=list[index];
        }

        void StopEstimate()
        {
            if (estimate!=null) { estimate.Dispose(); estimate=null; }
        }

        void SelectGame()
        {
            StopEstimate();
            blocked=false; alert=null; fps=null;
            fpsHistory.Clear();
            previousForeground=IntPtr.Zero;
            target=Manual?(Target)choices.SelectedItem:null;
            if (!Manual) { fallback=false; Follow(); }
            if (Manual && Native.Exists(target) && (fallback || !HasPresent) && (testing || !Rtss.Read(target.Pid).HasValue)) BeginEstimate();
            UpdateValues();
            Position();
        }
        void BeginEstimate()
        {
            if (blocked || estimate!=null || !Manual || !Native.Exists(target) || (testing && target.Pid!=Native.Self)) return;
            estimate=new WindowRate();
            try { estimate.Start(target.Handle); }
            catch (Exception) { StopEstimate(); blocked=true; alert="無法擷取這個視窗。請改用 PresentMon，或重新選擇其他視窗。"; }
        }

        void Follow()
        {
            if (Manual || testing) return;
            var fg=Native.GetForegroundWindow();
            if (previousForeground==fg) return;
            previousForeground=fg;
            if (Native.Pid(fg)==Native.Self) return;
            var next=Native.Describe(fg);
            if (next==null) return;
            if (target==null || next.Pid!=target.Pid) { fpsHistory.Clear(); fps=null; }
            target=next;
        }

        void Tick()
        {
            if (disposed) return;
            if (pm!=null && !pm.Running)
            {
                alert=pm.Denied?"追蹤權限不足，請選取遊戲視窗或啟用系統管理員模式。":"PresentMon 已停止，請再選一次遊戲或重試。";
                pm.Dispose(); pm=null;
                fallback=false;
                if (Manual) blocked=true; // Never silently switch an existing trace to capture.
            }
            if (target!=null && !Native.Exists(target))
            {
                if (Manual) { choices.SelectedIndex=0; Refresh(); alert="遊戲已關閉。請重新整理並選擇視窗。"; }
                else { target=null; fps=null; fpsHistory.Clear(); }
            }
            if (estimate!=null && estimate.Stopped)
            {
                StopEstimate(); blocked=true;
                alert="視窗擷取中斷。請切回自動，再重新選擇遊戲。";
            }
            Follow();
            load.Get(out cpu,out gpu);
            UpdateValues();
            if (iteration++%2==0)
            {
                cpuHistory.Sample(cpu); gpuHistory.Sample(gpu); fpsHistory.Sample(fps);
                if (pm!=null) pm.Data.Prune();
            }
            Position();
        }

        static string Number(double? value, bool percent)
        {
            return value.HasValue?value.Value.ToString("0")+(percent?"%":""):"—";
        }

        void UpdateValues()
        {
            var live=HasPresent;
            string source=live && !fallback?"PresentMon":"等待遊戲";
            fps=null;
            bool approx=estimate!=null;
            if (target!=null && !Native.IsIconic(target.Handle))
            {
                if (live && !fallback) fps=pm.Data.Get(target.Pid);
                if (!fps.HasValue && estimate==null)
                {
                    fps=Rtss.Read(target.Pid);
                    if (fps.HasValue) source="RTSS";
                }
                if (estimate!=null) fps=estimate.FPS;
            }
            if (approx) source="視窗估算";
            string label=approx?"≈ FPS":"FPS";
            foreach (var w in new[] { Main,Hud })
            {
                Set(w,"FpsLabel",label);
                Set(w,"Fps",Number(fps,false));
                Set(w,"Cpu",Number(cpu,true));
                Set(w,"Gpu",Number(gpu,true));
            }
            Set(Main,"FrameTime",fps.HasValue && fps>0?(1000/fps.Value).ToString("0.0")+" ms / 幀":"— ms / 幀");
            Set(Main,"Source",source);
            mode.Content=live?(fallback?"使用 PresentMon":"改用視窗估算"):"啟用 PresentMon";
            mode.IsEnabled=!live || Manual;
            mode.ToolTip=live?"先指定視窗，可切換估算或 PresentMon。":"以系統管理員身分重新開啟，讀取遊戲提交的畫格。";
            string text;
            if (!String.IsNullOrEmpty(alert)) text=alert;
            else if (approx) text="正在估算所選視窗的更新率，受螢幕更新率限制。切回自動即停止擷取。";
            else if (live || fps.HasValue)
            {
                string name=target!=null?target.Name:"等待前景遊戲";
                text=(Manual?"已指定  ·  ":"自動追蹤  ·  ")+name+(fps.HasValue?"":"  ·  等待畫格資料");
            }
            else text="從清單選擇遊戲，會擷取該視窗來估算 FPS，不儲存畫面。也可以啟用 PresentMon 自動追蹤前景遊戲。";
            Set(Main,"Status",text);
        }

        public void Position()
        {
            if (disposed) return;
            if (show.IsChecked!=true) { osd.Send(null); if (Hud.IsVisible) Hud.Hide(); return; }
            if (embedded.IsChecked==true && !testing)
            {
                bool supported=target!=null && !Native.IsIconic(target.Handle) && Rtss.Read(target.Pid).HasValue;
                if (supported)
                {
                    string line=(estimate==null?"FPS ":"~FPS ")+(fps.HasValue?Number(fps,false):"--");
                    if (compact.IsChecked!=true) line+="   CPU "+(cpu.HasValue?Number(cpu,true):"--")+"   GPU "+(gpu.HasValue?Number(gpu,true):"--");
                    if (osd.Send(line))
                    {
                        if (Hud.IsVisible) Hud.Hide();
                        Set(Main,"Status","已切換至 RTSS 全域顯示。若遊戲未顯示數字，請取消「RTSS 內嵌」。");
                        return;
                    }
                }
                osd.Send(null);
                Set(Main,"Status","尚未取得 RTSS 遊戲資料或可用欄位，暫時保留左上角桌面浮窗。");
            }
            ((StackPanel)Hud.FindName("Details")).Visibility=compact.IsChecked==true?Visibility.Collapsed:Visibility.Visible;
            if (!Hud.IsVisible) Hud.Show();
            Native.Place(hudHandle, target==null?IntPtr.Zero:target.Handle);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            timer.Stop();
            if (hotKey) Native.UnregisterHotKey(mainHandle,Shortcut);
            osd.Dispose();
            Hud.Close();
            StopEstimate();
            if (pm!=null) pm.Dispose();
            load.Dispose();
        }
    }
}
