using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StarTrail;

public partial class MainWindow
{
    string page="",home="";
    static Visibility VisibleIf(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
    void InitializeShell()
    {
        VersionLabel.Text="STARTRAIL  /  "+Releases.Current;
        BuildLabel.Text="StarTrail "+Releases.Current+"   ·   "+Releases.Edition;
        Mode.ItemsSource=new[]{Ui.T("通用游戏"),Ui.T("魔兽世界：无限")};
        Providers.ItemsSource=Provider.All;
        Providers.SelectedItem=Provider.All.First(x=>x.Id==Connection.Active);
        companion=new(this,rack);
        PanelHost.Content=companion;
        if(verification)companion.Attach("offline",new MemoryBook("fixture",Path.GetFullPath("obj/fixture-"+Guid.NewGuid())));
        SyncMode();
    }
    void SyncMode()
    {
        setting=true;Mode.SelectedIndex=General?0:1;setting=false;
        ModeNote.Text=Ui.T(General?"Ctrl + Alt + V  说话\nCtrl + Alt + G  看画面\nCtrl + Alt + H  隐藏字幕":"Ctrl + Alt + V  说话\nCtrl + Alt + G  看图规划\nCtrl + Alt + R  按状态规划");
        Tabs.Columns=General?1:2;
        ModeNote.Text=ModeNote.Text.Replace("\n","      ");
        Mask.Visibility=VisibleIf(!General);
        CaptureNote.Text=General?Ui.T("通用游戏保留所选窗口的完整画面，包括左下角。可用「本地预览」检查截图内容。"):
            Ui.T("仅截取选定窗口。遮挡范围为左下角宽 36%、高 30%，其他区域仍可能包含个人信息。");
        FrameLabel.Text="";
        Go(General?"chat":"route");
        Say(General?Ui.T("选好窗口后可按需看图，也可以直接聊天。"):Ui.T("先连接插件，再开始本地跟随。看图模式可独立使用。"));
    }
    void ModeChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||Mode.SelectedIndex<0||General==(Mode.SelectedIndex==0))return;
        if(op!=null||reading){
            setting=true;Mode.SelectedIndex=General?0:1;setting=false;return;
        }
        companion?.Stop();
        following=false;
        module=Mode.SelectedIndex==0?GameModules.General:GameModules.Wow;
        setting=true;Games.ItemsSource=null;setting=false;
        Reset();companion?.Draft.Clear();companion?.ResetChat();SyncMode();
        pendingFollow=!General&&opts.FollowOnStart;
        if(!verification){
            if(General&&hotR){UnregisterHotKey(Hwnd,3);hotR=false;}
            if(!General&&!hotR){
                hotR=RegisterHotKey(Hwnd,3,0x4003,0x52);
                if(!hotR)Say(Ui.T("有快捷键被占用：")+"Ctrl+Alt+R");
            }
            ScanGames();
        }
        UpdateUI();SaveOptions();
    }
    void SettingsClick(object sender,RoutedEventArgs e)=>Go(page==home?"model":home);
    void Navigate(object sender,RoutedEventArgs e)=>Go((string)((Button)sender).Tag);
    internal void Go(string next)
    {
        if(General&&next is "route" or "guide")return;
        if(page=="voice")companion?.CommitRounds();
        if(page!=next&&companion?.VoiceActive==true)companion.Stop();
        if(page=="model"&&next!="model")ProviderKey.Clear();
        page=next;
        bool settings=next is not ("chat" or "route");
        if(!settings)home=page;
        MainNav.Visibility=VisibleIf(!settings);
        SettingsNav.Visibility=VisibleIf(settings);
        Settings.Content=settings?Ui.T("←  返回游戏"):Ui.T("设置");
        ModeNote.Visibility=VisibleIf(!settings);
        foreach(var button in Tabs.Children.OfType<Button>().Concat(SettingsNav.Children.OfType<Button>())){
            if(button.Tag is not string key)continue;
            button.Visibility=VisibleIf(!General||key is not ("route" or "guide"));
            if(key==next){
                PageTitle.Text=button.Content.ToString();
                button.Foreground=(Brush)FindResource("Mint");
                button.Background=new SolidColorBrush(Color.FromRgb(30,67,71));
                button.BorderBrush=new SolidColorBrush(Color.FromRgb(55,120,112));
            }else{
                button.ClearValue(ForegroundProperty);button.ClearValue(BackgroundProperty);button.ClearValue(BorderBrushProperty);
            }
        }
        RoutePage.Visibility=VisibleIf(page=="route");
        GuidePage.Visibility=VisibleIf(page=="guide");
        ModelPage.Visibility=VisibleIf(page=="model");
        OverlayPage.Visibility=VisibleIf(page=="overlay");
        AboutPage.Visibility=VisibleIf(page=="about");
        PanelHost.Visibility=VisibleIf(page is "voice" or "memory" or "tools" or "chat");
        companion?.ShowPage(page);
    }

    void ModelChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!setting&&model!=null){UpdateUI();SaveOptions();}
    }
    internal void SaveConnection(Connections value)
    {
        if(op!=null)throw new Notice(Ui.T("请等待当前请求结束。"));
        if(!verification)value.Save();
        Connection=value;
    }
    void ProviderChanged(object sender,SelectionChangedEventArgs e)=>ProviderForm();
    void ProviderForm()
    {
        if(Providers.SelectedItem is not Provider p)return;
        bool subscription=p.Id=="ChatGPT";
        SubscriptionForm.Visibility=VisibleIf(subscription);
        UsePlan.Visibility=VisibleIf(ai?.External!=null);
        PlanDetails.Visibility=VisibleIf(ai?.External==null);
        KeyForm.Visibility=VisibleIf(!subscription);
        var saved=Connection.Profiles.GetValueOrDefault(p.Id);
        ProviderKey.Clear();
        ForgetKey.IsEnabled=saved!=null;
        BaseUrl.Text=saved?.BaseUrl??p.Url;
        ModelName.Text=saved?.Model??p.Hint;
        SupportsImage.IsChecked=saved?.Vision??false;
        KeyLabel.Text="API Key   ·   "+(saved?.Key.Length>0?Ui.T("已保存密钥。留空沿用，输入新密钥替换。"):Ui.T("本机服务可留空"));
    }
    ApiProfile FormValue()=>ApiProfile.Validate(BaseUrl.Text,ModelName.Text,ProviderKey.Password,SupportsImage.IsChecked==true,
        Connection.Profiles.GetValueOrDefault(((Provider)Providers.SelectedItem).Id));
    async void TestProvider(object sender,RoutedEventArgs e)
    {
        await Run(async ct=>{
            var candidate=FormValue();
            Say(Ui.T("正在测试连接…"));
            var payload=new ChatPrompt(candidate.Model,"Reply OK.",[new{role="user",content="OK?"}]);
            await KeyClient.Send(candidate,payload,ct);
            Say(Ui.T("测试成功。点击保存并启用以使用此模型。"));
        },35);
    }
    async void ApplyProvider(object sender,RoutedEventArgs e)
    {
        if(Providers.SelectedItem is not Provider p||op!=null)return;
        try{await SwitchConnection(Connection.WithProfile(p,p.Id=="ChatGPT"?null:FormValue()));}
        catch(Exception ex){Say(Error(ex),true);}
    }
    async void RemoveProvider(object sender,RoutedEventArgs e)
    {
        if(Providers.SelectedItem is not Provider p||op!=null)return;
        try{
            var saved=new Dictionary<string,ApiProfile>(Connection.Profiles);
            saved.Remove(p.Id);
            if(p.Id==Connection.Active)await SwitchConnection(Connection with{Active="ChatGPT",Profiles=saved});
            else {SaveConnection(Connection with{Profiles=saved});ProviderForm();}
            Say(Ui.T("配置已删除。"));
        }catch(Exception ex){Say(Error(ex),true);}
    }
    async Task SwitchConnection(Connections value)
    {
        var external=value.Selected;
        companion?.Stop();
        // Persist both opt-outs before activating a billable endpoint, even across restarts.
        if(external!=null){
            companion?.PauseImprov();
            Auto.IsChecked=false;
            opts=opts with{AutoPlan=false};
        }
        if(!SaveOptions())return;
        SaveConnection(value);
        ai!.External=external;
        Providers.SelectedItem=Provider.All.First(p=>p.Id==value.Active);
        ProviderForm();
        AccountsChanged();
        Say(Ui.T("当前服务")+" · "+Connection.Active);
        if(external==null&&account!.Connected)await LoadModels();
    }
    void HelpClick(object sender,RoutedEventArgs e)=>OpenLink(Releases.Home+(Ui.English?"/blob/main/README.en.md":"#readme"));
    void ReleasesClick(object sender,RoutedEventArgs e)=>OpenLink(Releases.Home+"/releases");
    void OpenLink(string url){try{Data.Browse(url);}catch{Say(url,true);}}
}
