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
        bool test=audioCheck||samples||database||e.Args.Contains("--verify");
        if(test) ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try {
            if(test) {
                if(database)await Verify.LiveDatabase();
                else if(samples)await Task.Run(()=>Verify.VoiceSamples(e.Args.Contains("--melo-only")));
                else if(compare)await Verify.Transcripts();
                else if(audioCheck)await Verify.CheckInput();else await Verify.Run();
                Shutdown(0);
                return;
            }
            Ui.Load();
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

static class Integration
{
    const string file="StarTrailLens.lua";
    public static void Install(Window owner)
    {
        var dialog=new OpenFolderDialog {Title=Ui.T("选择魔兽世界 _forever_ 目录或其中的 Interface\\AddOns")};
        if(dialog.ShowDialog(owner)!=true)return;
        string chosen=dialog.FolderName;
        string folder=new[]{chosen,Path.Combine(chosen,"Interface","AddOns"),Path.Combine(chosen,"_forever_","Interface","AddOns")}
            .FirstOrDefault(d=>Directory.Exists(d) && Path.GetFileName(d).Equals("AddOns",StringComparison.OrdinalIgnoreCase))
            ??throw new Notice(Ui.T("请选择 _forever_ 文件夹或其中的 Interface\\AddOns。"));
        if(MessageBox.Show(owner,Ui.T("确认安装独立插件到：\n\n")+Path.Combine(folder,"StarTrailState")+Ui.T("\n\n原版 1.1 会先备份再更新。保留同行升级和现有设置。游戏内请只开启一条数据条。"),
           Ui.T("安装星径状态"),MessageBoxButton.OKCancel,MessageBoxImage.Question)!=MessageBoxResult.OK)return;
        InstallState(folder);
        MessageBox.Show(owner,Ui.T("已安装星径状态。首次安装请重启游戏并启用插件，已启用的旧版可输入 /reload。请禁用同行升级或用 /stlens 关闭旧条。"),Ui.T("星径"));
    }
    internal static void InstallState(string root)
    {
        string dir=Path.Combine(root,"StarTrailState");
        string[] files=["Stripe.lua","State.lua","StarTrailState.toc"];
        var assembly=Assembly.GetExecutingAssembly();
        var contents=files.ToDictionary(name=>name,name=>{
            using var src=assembly.GetManifestResourceStream("StarTrailState."+name)??throw new Notice(Ui.T("安装资源不完整。"));
            using var stream=new StreamReader(src);return stream.ReadToEnd();
        });
        Directory.CreateDirectory(dir);
        if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new Notice(Ui.T("请使用普通的插件文件夹。"));
        var original=new Dictionary<string,string>{
            ["StarTrailState.toc"]="AB8DAE19549F92AD5875F79DAFB4970636FA220D0E89528A87B7206D5F1B6498",
            ["State.lua"]="366646540016985E6194AC1F0CED6D9680C1CEBAB4439CED49989A503AC2DC04",
            ["Stripe.lua"]="E3718CB34E1271B3CF1948A1FEBB6C425329DA2298BC931270CC7E90251015D3"
        };
        var upgrades=new List<string>();
        foreach(var name in files) {
            string path=Path.Combine(dir,name);
            if(!File.Exists(path))continue;
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new Notice(Ui.T("插件文件是链接，已停止更新。"));
            if(File.ReadAllText(path)==contents[name])continue;
            if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)))!=original[name])
                throw new Notice(Ui.T("插件文件与官方版本不同，已保留本地修改。请先备份原目录，再安装。"));
            upgrades.Add(name);
        }
        if(upgrades.Count>0){
            string backup=Path.Combine(Data.Folder,"backups","StarTrailState-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(backup);
            foreach(string name in files)if(File.Exists(Path.Combine(dir,name)))File.Copy(Path.Combine(dir,name),Path.Combine(backup,name));
            foreach(string name in upgrades){
                var path=Path.Combine(dir,name);
                var tmp=path+".new-"+Guid.NewGuid().ToString("N");
                File.WriteAllText(tmp,contents[name]);
                File.Move(tmp,path,true);
            }
        }
        foreach(var name in files){
            string path=Path.Combine(dir,name);
            if(File.Exists(path))continue;
            using var dst=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
            dst.Write(Encoding.UTF8.GetBytes(contents[name]));
        }
    }
    internal static void Patch(string folder)
    {
        string toc=Path.Combine(folder,"PartyLevelGuide.toc"), path=Path.Combine(folder,file);
        string old=File.ReadAllText(toc);
        if(!Regex.IsMatch(old,@"(?m)^## Version:\s*0\.3\.0\s*$") || !File.Exists(Path.Combine(folder,"Main.lua")) ||
           !File.Exists(Path.Combine(folder,"Window.lua")))throw new Notice(Ui.T("只支持同行升级 0.3.0，请使用随附的增强版插件。"));
        using var resource=Assembly.GetExecutingAssembly().GetManifestResourceStream("StarTrail.Lens.lua")!;
        using var reader=new StreamReader(resource);
        string script=reader.ReadToEnd();
        if(File.Exists(path) && File.ReadAllText(path)!=script) throw new Notice(Ui.T("发现其他版本的数据条。请备份后安装随附的增强版插件。"));
        if(!File.Exists(path)) File.WriteAllText(path,script);
        if(old.Split('\n').Any(x=>x.Trim()==file))return;
        var backup=toc+".pre-startrail";
        if(!File.Exists(backup))File.Copy(toc,backup);
        string tmp=toc+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(tmp,old.TrimEnd()+"\r\n"+file+"\r\n");
        File.Move(tmp,toc,true);
    }
}
