using System.Diagnostics;
using System.Windows;

namespace StarTrail;

public partial class MainWindow
{
    ReleasePackage? available;
    CancellationTokenSource? updates;
    async void CheckClick(object sender,RoutedEventArgs e)=>await CheckRelease(true);
    async Task CheckRelease(bool manual)
    {
        if(updates!=null)return;
        using var source=updates=new CancellationTokenSource(TimeSpan.FromSeconds(20));
        CheckUpdates.IsEnabled=UpdateNow.IsEnabled=false;
        try{
            if(manual)Say(Ui.T("正在检查更新…"));
            available=await Releases.Check(source.Token);
            if(closing)return;
            UpdateBanner.Visibility=VisibleIf(available!=null);
            if(available is {} pkg){
                UpdateText.Text=$"StarTrail {pkg.Version}  ·  {Releases.Edition}  ·  {pkg.Bytes/1048576.0:F1} MB";
                if(manual)Say(Ui.T("发现新版本。"));
            }else if(manual)Say(Ui.T("当前已是最新稳定版。"));
        }catch(Exception ex){if(manual&&!closing)Say(Error(ex),true);}
        finally{updates=null;CheckUpdates.IsEnabled=UpdateNow.IsEnabled=true;}
    }
    void LaterClick(object sender,RoutedEventArgs e)
    {
        if(updates!=null)updates.Cancel();
        else UpdateBanner.Visibility=Visibility.Collapsed;
    }
    async void UpdateClick(object sender,RoutedEventArgs e)
    {
        if(updates!=null||available is not {} pkg)return;
        if(op!=null||companion?.Engaged==true){Say(Ui.T("请等待当前请求结束。"));return;}
        using var source=updates=new CancellationTokenSource(TimeSpan.FromMinutes(30));
        CheckUpdates.IsEnabled=UpdateNow.IsEnabled=false;
        Later.Content=Ui.T("取消");
        string label=UpdateText.Text;
        try{
            var progress=new Progress<int>(n=>{if(updates==source&&n<100)UpdateText.Text=$"{Releases.Edition}   ·   {n}%";});
            string exe=await Task.Run(()=>Releases.Install(pkg,progress,source.Token));
            UpdateText.Text=Ui.T("更新已就绪，当前操作结束后重启。");
            while(!closing&&(op!=null||reading||companion?.Engaged==true||rack.Busy||!IsEnabled))
                await Task.Delay(300,source.Token);
            source.Token.ThrowIfCancellationRequested();
            if(closing)return;
            var start=new ProcessStartInfo(exe){WorkingDirectory=Path.GetDirectoryName(exe)!,UseShellExecute=false,
                ArgumentList={"--after-update",Environment.ProcessId.ToString()}};
            using var child=Process.Start(start)??throw new IOException();
            Close();
        }catch(Exception ex){
            if(!closing)Say(ex is OperationCanceledException?Error(ex):Ui.T("更新失败，已保留原版本。可在发布页手动下载。"),true);
        }finally{
            updates=null;CheckUpdates.IsEnabled=UpdateNow.IsEnabled=true;
            Later.Content=Ui.T("稍后");UpdateText.Text=label;
        }
    }
}
