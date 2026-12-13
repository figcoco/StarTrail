using Microsoft.Win32;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace StarTrail;

public partial class App:Application
{
    Mutex? single;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool compare=e.Args.Contains("--asr-bench");
        bool audioCheck=e.Args.Contains("--verify-input")||compare;
        bool samples=e.Args.Contains("--voice-samples");
        bool database=e.Args.Contains("--verify-db");
        bool web=e.Args.Contains("--verify-web"),package=e.Args.Contains("--verify-package");
        bool test=web||package||audioCheck||samples||database||e.Args.Contains("--verify");
        if(test) ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try {
            if(test) {
                if(web)await Verify.LiveWeb();
                else if(package)await Verify.Package();
                else if(database)await Verify.LiveDatabase();
                else if(samples)await Task.Run(()=>Verify.VoiceSamples(e.Args.Contains("--melo-only")));
                else if(compare)await Verify.Transcripts();
                else if(audioCheck)await Verify.CheckInput();else await Verify.Run();
                Shutdown(0);
                return;
            }
            Ui.Load();
            if(e.Args is ["--after-update",var pidText]&&int.TryParse(pidText,out int pid)&&pid>0&&pid!=Environment.ProcessId){
                try{
                    using var previous=System.Diagnostics.Process.GetProcessById(pid);
                    if(previous.ProcessName.Equals("StarTrail",StringComparison.OrdinalIgnoreCase))
                        await Task.Run(()=>previous.WaitForExit(15000));
                }catch(ArgumentException){}
            }
            single=new Mutex(true,@"Local\StarTrailGuide-Desktop",out bool first);
            if(!first) {MessageBox.Show(Ui.T("星径正在运行，请从任务栏打开。"),Ui.T("星径"));Shutdown();return;}
            var main=new MainWindow(false);
            MainWindow=main;
            main.Show();
        } catch(Exception ex) {
            if(test)File.WriteAllText("verify.error",ex.ToString());
            else MessageBox.Show(Ui.T("启动异常：")+ex.GetType().Name+Ui.T("。请检查 %LOCALAPPDATA%\\StarTrail 的读写权限和系统组件。"),Ui.T("星径"));
            Shutdown(1);
        }
    }
}

public partial class Overlay:Window
{
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")]static extern int GetStyle(nint h,int n);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")]static extern int SetStyle(nint h,int n,int style);
    [DllImport("user32.dll")]static extern bool SetWindowPos(nint h,nint after,int x,int y,int w,int height,uint flags);
    public Overlay(){InitializeComponent();}
    public bool Locked {get;private set;}=true;
    public Action? Moved;
    public nint Handle=>new WindowInteropHelper(this).Handle;
    public void Lock(bool value) {
        Locked=value;
        if(Handle==0)return;
        int style=GetStyle(Handle,-20) | 0x08000080;
        SetStyle(Handle,-20,value?style|0x20:style & ~0x20);
        Cursor=value?Cursors.Arrow:Cursors.SizeAll;
        Card.BorderBrush=(Brush)new BrushConverter().ConvertFrom(value?"#977B58":"#79E2C4")!;
    }
    public void Position(int x,int y)=>SetWindowPos(Handle,-1,x,y,0,0,0x11);
    void MoveHud(object sender,MouseButtonEventArgs e)
    {
        if(Locked||e.LeftButton!=MouseButtonState.Pressed)return;
        try {DragMove();Moved?.Invoke();} catch(InvalidOperationException){}
    }
    public void Zoom(double scale) {
        Card.LayoutTransform=new ScaleTransform(scale,scale);
        Width=Math.Round(366*scale);
    }
    static void Fill(TextBlock b,string s) {b.Text=s;b.Visibility=s==""?Visibility.Collapsed:Visibility.Visible;}
    internal void Bind(Guide g,string hint)
    {
        HudTag.Text=Ui.T("星径   /   ")+g.Source;
        Stamp.Text=DateTime.Now.ToString("HH:mm:ss");
        Fill(Place,g.Location);Fill(First,g.Head);Fill(Dest,g.Where);Fill(Detail,g.Detail);
        Fill(B,g.Next==""?"":"02    "+g.Next);Fill(C,g.Then==""?"":"03    "+g.Then);
        Fill(Reason,g.Why);Fill(Bar,hint);
    }
}
