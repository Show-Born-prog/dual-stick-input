using System.Windows;

namespace DualStick.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Length==2 && args[0]=="--smoke-test") return SmokeTest.Run(args[1]);
        if(args.Length==2 && args[0]=="--device-trace") return DeviceTrace.Run(args[1]);
        if(args.Length==2 && args[0]=="--live-device-trace") return DeviceTrace.RunLive(args[1]);
        if(args.Length==1 && args[0]=="--device-check")
        {
            try
            {
                using var input=new SdlInput();var sample=input.Read();
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"device-check.txt"),$"SDL {input.Version}\n{sample.Device}\n{sample.Diagnostic}\n");
                return 0;
            }
            catch(Exception ex) { File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"device-check.txt"),"FAIL "+ex.Message);return 1; }
        }
        using var mutex=new Mutex(true,"Local\\DualStick-USB-Prototype",out bool first);
        if(!first) { MessageBox.Show("DualStickInputは既に起動しています。既存の画面を使用してください。","DualStickInput");return 1; }
        var host=new ControllerHost();
        var ui=new Thread(()=>
        {
            try
            {
                var app=new Application { ShutdownMode=ShutdownMode.OnMainWindowClose };
                app.DispatcherUnhandledException+=(_,e)=> {host.Stop();MessageBox.Show("出力を停止しました："+e.Exception.Message,"DualStickInput");e.Handled=true;app.Shutdown(1);};
                app.Run(new MainWindow(host));
            }
            catch(Exception ex) { MessageBox.Show("起動できません："+ex.Message,"DualStickInput"); }
            finally { host.Stop(); }
        }) { Name="DualStick UI" };
        ui.SetApartmentState(ApartmentState.STA);ui.Start();
        host.Run();ui.Join();return 0;
    }
}
