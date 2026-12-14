using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("FrameGauge")]
[assembly: AssemblyProduct("FrameGauge")]
[assembly: AssemblyDescription("遊戲 FPS 與 CPU、GPU 使用率監測浮窗")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace FrameGauge
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            string arg=args.Length==1?args[0]:"";
            if (arg=="--self-test" || arg=="--smoke-test" || arg=="--exercise" || arg=="--borderless-test") return Checks.Run(arg);
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                using (var dashboard=new Dashboard(false))
                {
                    app.MainWindow=dashboard.Main;
                    return app.Run(dashboard.Main);
                }
            }
            catch (Exception e)
            {
                MessageBox.Show("無法啟動 FrameGauge，請確認使用 Windows 10 版本 2004 以上或 Windows 11（x64）。\n\n"+e.Message,
                    "FrameGauge",MessageBoxButton.OK,MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
