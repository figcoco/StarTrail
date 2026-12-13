using Microsoft.Win32;
using System.Reflection;
using System.Windows;
namespace StarTrail;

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
