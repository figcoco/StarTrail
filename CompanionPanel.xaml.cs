using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace StarTrail;

public partial class CompanionPanel:UserControl
{
    readonly MainWindow host;
    readonly VoiceRack rack;
    readonly LocalEar ear=new();
    readonly System.Windows.Threading.DispatcherTimer saveLevels=new(){Interval=TimeSpan.FromMilliseconds(350)};
    readonly Campfire camp=new();
    readonly Dialogue dialogue=new();
    List<long>? improvCalls;
    MemoryBook? book;
    string? identity;
    bool setting,shutdown,sending,improvising,voiceTurn,pausedImprov;
    int generation;
    static long Seconds=>Environment.TickCount64/1000;
    internal bool VoiceActive=>ear.Listening||voiceTurn;
    PlaybackReference? monitor;
    internal bool Monitoring=>monitor!=null;
    internal bool Engaged=>ear.Listening||sending;
    bool CanContinueVoice=>host.IsActive||host.InGame||host.Resident;
    internal CompanionPanel(MainWindow parent,VoiceRack voices,
        Func<DigestJob,CancellationToken,Task<(string Text,int? Tokens)>>? digestService=null)
    {
        host=parent;rack=voices;summarize=digestService??parent.Summarize;
        InitializeComponent();
        ear.LevelChanged=level=>{
            Meter.Width=((Border)Meter.Parent).ActualWidth*level/100;
            MeterText.Text=$"{level} / 100";
        };
        ear.Decoding=()=>{
            Meter.Width=0;MeterText.Text=Ui.T("峰值 ")+ear.Peak;
            Mic.Content=Ui.T("取消听写");Report(Ui.Pick($"麦克风已关闭，{ear.EngineName} 正在本机听写…",$"Mic off. {ear.EngineName} is transcribing locally…"));
        };
        SyncSettings();
        SearchEngine.ItemsSource=new[]{"Exa","Tavily","Brave"};
        SearchEngine.SelectedItem=host.Connection.Search;
        ShowPage("chat");
        Gain.ValueChanged+=(_,_)=>LevelsChanged();
        Volume.ValueChanged+=(_,_)=>LevelsChanged();
        AutoLevel.Click+=(_,_)=>LevelsChanged();
        saveLevels.Tick+=(_,_)=>FlushLevels();
    }
    internal void ShowPage(string page)
    {
        if(page!="voice")CommitRounds();
        if(page!="tools")SearchKey.Clear();
        ChatPage.Visibility=VisibleIf(page=="chat");
        MemoryPage.Visibility=VisibleIf(page=="memory");
        if(page=="memory")LoadMemoryPanel();
        AudioPage.Visibility=VisibleIf(page=="voice");
        ToolPage.Visibility=VisibleIf(page=="tools");
        foreach(var item in new FrameworkElement[]{AllowDatabase,AllowState,Proactive,AutoTalk,EventNote})
            item.Visibility=VisibleIf(!host.General);
    }
    static Visibility VisibleIf(bool on)=>on?Visibility.Visible:Visibility.Collapsed;
    void SyncRounds()
    {
        var s=rack.Settings;
        ContinueTalk.IsChecked=s.Continue;
        Unlimited.IsChecked=s.Unlimited;
        AutoStopListening.IsChecked=s.AutoStopListening;
        AutoStopListening.IsEnabled=Unlimited.IsEnabled=s.Continue;
        Rounds.IsEnabled=s.Continue&&!s.Unlimited;
        Rounds.Text=Math.Clamp(s.RoundLimit,1,999).ToString();
        ConversationMode.Text=!s.Continue?Ui.T("单轮对话"):s.Unlimited?(s.AutoStopListening?Ui.T("连续对话 · 不限轮数"):Ui.T("不限轮数 · 静音时保持监听")):
            Ui.Pick($"连续对话 · 最多 {s.Turns} 轮",$"Conversation · Up to {s.Turns} turns");
    }
    void RoundsKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){e.Handled=true;CommitRounds();Rounds.SelectAll();}
    }
    void RoundsLostFocus(object sender,RoutedEventArgs e)=>CommitRounds();
    internal void CommitRounds()
    {
        if(setting||shutdown||!Rounds.IsEnabled)return;
        if(!int.TryParse(Rounds.Text,System.Globalization.NumberStyles.None,null,out var n)||n is <1 or >999){
            SyncRounds();HintText(Ui.T("请输入 1 到 999 的整数，已保留原值。"));return;
        }
        if(n==rack.Settings.RoundLimit){SyncRounds();return;}
        Guard(()=>{
            if(Engaged)Stop();
            rack.Change(rack.Settings with{RoundLimit=n});
            SyncRounds();HintText(ConversationMode.Text);
        });
    }
    string SavedSearchKey=>SearchEngine.SelectedItem switch{"Brave"=>host.Connection.Brave,"Tavily"=>host.Connection.Tavily,_=>""};
    void SearchChanged(object sender,SelectionChangedEventArgs e)=>SearchForm();
    void SearchForm()
    {
        bool key=SearchEngine.SelectedItem is "Tavily" or "Brave";
        SearchKey.Clear();
        SearchKey.Visibility=ForgetSearch.Visibility=VisibleIf(key);
        ForgetSearch.IsEnabled=SavedSearchKey!="";
        SearchNote.Text=!key?Ui.T("Exa 公共 MCP · 免填密钥，有服务限额。"):SavedSearchKey==""?"API Key":Ui.T("已保存密钥。留空沿用，输入新密钥替换。");
    }
    void ApplySearch(object sender,RoutedEventArgs e)=>SaveSearch(false);
    void RemoveSearch(object sender,RoutedEventArgs e)=>SaveSearch(true);
    void SaveSearch(bool remove)=>Guard(()=>{
        string provider=(string)SearchEngine.SelectedItem;
        string key=SearchKey.Password.Trim();
        if(key=="")key=SavedSearchKey;
        if(remove)key="";
        else if(provider!="Exa"&&(key==""||key.Length>4096||key.Any(c=>c<'!'||c>'~'))){
            HintText(Ui.T("请在工具与搜索中设置搜索密钥。"));return;
        }
        var old=host.Connection;
        var next=old with{Search=remove?(old.Search==provider?"Exa":old.Search):provider,
            Tavily=provider=="Tavily"?key:old.Tavily,Brave=provider=="Brave"?key:old.Brave};
        host.SaveConnection(next);
        SearchEngine.SelectedItem=next.Search;SearchForm();
        HintText(Ui.T("网页搜索服务")+" · "+next.Search);
    });
    void ScreenClick(object sender,RoutedEventArgs e)=>AskScreen();
    internal async void AskScreen()
    {
        if(Engaged||host.RequestBusy)return;
        if(!host.CanSee){Report(Ui.T("请选择支持图片的模型。"));return;}
        if(!rack.Settings.AllowImage){Report(Ui.T("请先在工具与搜索中允许看图。"));return;}
        await Submit(Ui.Pick("请调用截图工具看看当前游戏画面，告诉我你看到了什么。","Use the screenshot tool to describe the current game screen."),0);
    }
    void ShowLevels()
    {
        ear.InputGain=(int)Gain.Value;
        ear.AutoLevel=AutoLevel.IsChecked==true;
        GainLabel.Text=ear.InputGain==0?Ui.T("静音"):ear.InputGain+"%";
        VolumeLabel.Text=Volume.Value==0?Ui.T("静音"):(int)Volume.Value+"%";
    }
    void LevelsChanged()
    {
        if(setting)return;
        ShowLevels();
        rack.SetLevels(ear.InputGain,(int)Volume.Value,ear.AutoLevel);
        if(ear.InputGain==0&&ear.Listening){Stop();HintText(Ui.T("麦克风已静音，请调高麦克风增益。"));}
        if(rack.Muted&&Monitoring)Stop();
        // Apply on the next audio buffer, but save just once per adjustment.
        saveLevels.Stop();saveLevels.Start();
    }
    void FlushLevels()
    {
        if(!saveLevels.IsEnabled)return;
        saveLevels.Stop();
        try{rack.Change(rack.Settings);}
        catch{HintText(Ui.T("本地配置保存失败。"));}
    }
    void ResetAudioClick(object sender,RoutedEventArgs e)
    {
        setting=true;
        Gain.Value=100;Volume.Value=100;AutoLevel.IsChecked=true;
        setting=false;
        LevelsChanged();
        HintText(Ui.T("已还原麦克风增益和播放音量。"));
    }
    internal void Finish(){CommitRounds();FlushLevels();shutdown=true;CancelDigest();Stop();}
    internal void Attach(string key,MemoryBook? fixture=null)
    {
        if(identity==key)return;
        Stop();identity=key;book=null;Draft.Text="";pausedImprov=false;
        AutoTalk.IsChecked=rack.Settings.Proactive&&rack.Settings.Improvise;
        Library=null;
        try{
            var original=fixture??new MemoryBook(key);
            Library=new ChatLibrary(original,host.General);book=Library.Pins;
        }catch{book=null;}
        ResetChat();
        HintText(rack.Warning??(book==null?Ui.T("记忆读取失败，已停用。"):Ui.T("麦克风已关闭  ·  点「说一句」，停顿后自动发送。")));
        AccountLabel.Text=key=="offline"?Ui.T("离线  /  本地记忆与事件"):host.Connection.Active;
    }
    internal void Line(string role,string text,bool scroll=true)
    {
        var block=new StackPanel{Margin=new Thickness(0,5,10,12)};
        block.Children.Add(new TextBlock{Text=role,FontWeight=FontWeights.SemiBold,FontSize=12.5,
            Foreground=(Brush)FindResource(role==Ui.T("你")||role==Ui.T("你")+Ui.T(" · 语音")?"Gold":role==Ui.T("提示")?"Muted":"Mint")});
        block.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,LineHeight=23,Margin=new Thickness(0,4,0,0),
            Foreground=(Brush)FindResource(role==Ui.T("提示")?"Muted":"Ink")});
        Chat.Children.Add(block);
        if(scroll)Scroll.ScrollToEnd();
    }
    internal void HintText(string text){Hint.Text=text;Hint.ToolTip=text;}
    internal void TraceTool(string text){Line(Ui.T("工具 · 本轮"),text);Report(text);}
    internal void Reference(string url,string? title=null,bool replay=false)
    {
        if(!WebSearch.Link(url))return;
        if(!replay&&sending)currentLinks.Add(new(url,title));
        var link=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(title==null?Ui.T("无限图鉴 · ")+url:title+"  ·  "+new Uri(url).Host)){Foreground=(Brush)FindResource("Mint")};
        link.Click+=(_,_)=>Guard(()=>Data.Browse(url));
        Chat.Children.Add(new TextBlock(link){Margin=new Thickness(0,0,0,12),TextWrapping=TextWrapping.Wrap});
        if(!replay)Scroll.ScrollToEnd();
    }
    void Report(string text){HintText(text);host.Caption(text);}
    void Guard(Action action)
    {
        try{action();}
        catch(Exception ex){Report(ex is Notice?ex.Message:Ui.T("本地配置保存失败。"));SyncSettings();RefreshMemory();}
    }
    void SyncSettings()
    {
        setting=true;
        var devices=MicDevice.Available();
        Gain.Value=rack.Settings.InputGain;Volume.Value=rack.Settings.PlaybackVolume;
        AutoLevel.IsChecked=rack.Settings.AutoLevel;
        ShowLevels();
        Inputs.ItemsSource=devices;
        Inputs.SelectedItem=rack.Settings.InputName==""?devices[0]:devices.FirstOrDefault(d=>d.Label==rack.Settings.InputName);
        Voices.ItemsSource=rack.Choices.ToArray();Voices.SelectedItem=rack.Active;
        UpdateVoiceLabel();
        ReadChat.IsChecked=rack.Settings.ReadChat;Proactive.IsChecked=rack.Settings.Proactive;Shortcut.IsChecked=rack.Settings.Shortcut;
        InterruptChoice.ItemsSource=new[]{Ui.T("关闭打断"),Ui.T("仅语音对话"),Ui.T("全部朗读（不含试听）")};
        InterruptChoice.SelectedIndex=host.InterruptMode;
        ear.Pace=Enum.IsDefined(rack.Settings.Pace)?rack.Settings.Pace:PauseMode.Natural;
        PauseChoice.ItemsSource=new[]{Ui.T("自然 · 按句尾等待 1.4–3.6 秒"),Ui.T("慢说 · 等待 4 秒"),Ui.T("快速 · 等待 1.1 秒")};
        PauseChoice.SelectedIndex=(int)ear.Pace;
        SyncRounds();
        AllowWeb.IsChecked=rack.Settings.AllowWeb;
        AllowState.IsChecked=rack.Settings.AllowState;AllowImage.IsChecked=rack.Settings.AllowImage;
        AllowDatabase.IsChecked=rack.Settings.AllowDatabase;
        AutoTalk.IsChecked=rack.Settings.Proactive&&rack.Settings.Improvise&&!pausedImprov;
        ear.Enhanced=ear.Installed&&!rack.Settings.PreferWindows;
        Recognizer.ItemsSource=ear.Installed?new[]{Ui.T("SenseVoice  ·  中文增强  /  本机 CPU"),Ui.T("Windows  ·  系统听写")}:
            new[]{Ui.T("Windows  ·  未发现 ASR 中文增强包")};
        Recognizer.SelectedIndex=ear.Installed&&!ear.Enhanced?1:0;
        setting=false;
    }
    void PermissionsChanged(object sender,RoutedEventArgs e)=>Guard(()=>{
        if(Engaged)Stop();
        rack.Change(rack.Settings with {AllowWeb=AllowWeb.IsChecked==true,AllowState=AllowState.IsChecked==true,AllowImage=AllowImage.IsChecked==true,AllowDatabase=AllowDatabase.IsChecked==true});
        HintText(Ui.T("对话工具权限已保存。"));
    });
    void RecognizerChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||Recognizer.SelectedIndex<0||!ear.Installed||Engaged)return;
        Guard(()=>{
            rack.Change(rack.Settings with {PreferWindows=Recognizer.SelectedIndex==1});
            ear.Enhanced=!rack.Settings.PreferWindows;
            HintText(Ui.T("已切换到 ")+ear.EngineName+Ui.T("，点「测麦克风」试试。"));
        });
    }
    void RefreshClick(object sender,RoutedEventArgs e)
    {
        SyncSettings();
        HintText(Inputs.SelectedIndex<0?Ui.T("原设备已断开，请重选麦克风。"):Ui.T("麦克风列表已刷新。"));
    }
    void InputChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||Inputs.SelectedItem is not MicDevice picked)return;
        Guard(()=>{
            rack.Change(rack.Settings with {InputName=picked.Number<0?"":picked.Label});
            HintText(Ui.T("已选 ")+picked.Label+Ui.T("，点「测麦克风」做本地测试。"));
        });
    }
    void ProbeClick(object sender,RoutedEventArgs e)
    {
        if(!Engaged)StartListening(-1);
    }
    void Preferences(object sender,RoutedEventArgs e)=>Guard(()=>{
        bool enable=Shortcut.IsChecked==true;
        if(enable&&!host.EnableHotkey(true)){enable=false;Shortcut.IsChecked=false;HintText(Ui.T("Ctrl + Alt + V 已被占用，仍可使用说话按钮。"));}
        if(!enable)host.EnableHotkey(false);
        rack.Change(rack.Settings with {ReadChat=ReadChat.IsChecked==true,Proactive=Proactive.IsChecked==true,Shortcut=enable});
        if(sender==Proactive){camp.Reset();pausedImprov=false;AutoTalk.IsChecked=rack.Settings.Proactive&&rack.Settings.Improvise;if(improvising)Stop();}
        if(sender==ReadChat||sender==Shortcut)Stop();
    });
    internal void PauseImprov()
    {
        rack.Change(rack.Settings with{Improvise=false});
        AutoTalk.IsChecked=false;
    }
    void ImprovChanged(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        pausedImprov=false;
        rack.Change(rack.Settings with {Improvise=AutoTalk.IsChecked==true});
        if(AutoTalk.IsChecked!=true&&improvising)Stop();
        HintText(AutoTalk.IsChecked==true?Ui.T("即兴搭话已开启，最多每小时两次，未登录时使用本地对白。"):Ui.T("即兴搭话已关闭，事件对白只在本机生成。"));
    });
    void SelectVoice(object sender,SelectionChangedEventArgs e)
    {
        if(setting||Voices.SelectedItem is not Timbre picked)return;
        Guard(()=>{Stop();rack.Change(rack.Settings with {Selected=picked});VoiceHint();});
    }
    void VoiceStatus(string text="",bool error=false)
    {
        VoiceFeedback.Foreground=(Brush)FindResource(error?"Gold":"Mint");
        VoiceFeedback.Text=text.Split(Ui.T("  诊断 ID："))[0];
        VoiceFeedback.ToolTip=text;
        VoiceFeedback.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
        EventNote.Visibility=text==""?Visibility.Visible:Visibility.Collapsed;
    }
    void UpdateVoiceLabel()
    {
        var voice=Library?.Voice;
        PersonaVoiceLabel.Visibility=VisibleIf(voice!=null);
        if(voice==null){PersonaVoiceLabel.Text="";return;}
        var speaker=rack.Resolve(voice);
        PersonaVoiceLabel.Text=Ui.T("角色声线")+" · "+Speaker+"   /   "+(speaker?.ToString()??Ui.T("不可用"))+
            (speaker?.Type==Doubao.Type?Ui.T(" · 豆包单独计费"):"");
    }
    void VoiceHint()
    {
        bool cloud=rack.Active?.Type==Doubao.Type;
        VoiceStatus(cloud?(rack.Settings.CloudChatOnly?Ui.T("仅对话回复和试听使用豆包。路线、主动搭话在本机朗读。"):Ui.T("点「试听」验证当前音色。豆包按朗读文字单独计费。")):
            LocalTts.For(rack.Active)!=null?Ui.T("全局声线为本机音色。单独设置的角色声线不变。"):"");
        HintText(Ui.T("全局声线：")+rack.Active+(cloud?Ui.T(" · 朗读文字将交给火山引擎合成。"):""));
    }
    void DoubaoClick(object sender,RoutedEventArgs e)
    {
        Stop();
        new DoubaoWindow(rack){Owner=host}.ShowDialog();
        SyncSettings();VoiceHint();
    }
    void PacksClick(object sender,RoutedEventArgs e)
    {
        Stop();new PacksWindow(rack){Owner=host}.ShowDialog();
        SyncSettings();VoiceHint();
    }
    async void PreviewClick(object sender,RoutedEventArgs e)=>await PreviewVoice();
    internal async Task PreviewVoice()
    {
        Stop();int id=generation;
        var selected=rack.Active;
        VoiceStatus(Ui.T("正在试听  ·  ")+selected);
        HintText(rack.Active?.Type==Doubao.Type?Ui.T("正在使用火山引擎合成试听…"):Ui.T("正在合成试听，首次加载请稍候…"));
        var err=await rack.Speak(Ui.T("我在呢。先去营地交任务，还是等队友一起出发？"),preview:true);
        if(generation!=id||selected!=rack.Active)return;
        if(err==null){
            VoiceStatus(Ui.T("试听完成  ·  ")+selected);
            HintText(Ui.T("已播放所选音色：")+selected);
        }else{
            VoiceStatus(Ui.T("试听失败 · ")+err,true);
            HintText(err);
            Line(Ui.T("试听失败 · ")+selected,err+Ui.T(" 未播放替代音色。"));
        }
    }
    void RefreshMemory()
    {
        setting=true;
        Remember.IsEnabled=book!=null;Remember.IsChecked=book?.Enabled==true;
        Roles.ItemsSource=book?.Names;Roles.SelectedItem=book?.Current;Notes.ItemsSource=book?.Notes;
        MemoryHint.Text=(identity=="offline"?Ui.T("离线库"):Ui.T("账号库"))+$"  ·  {book?.Notes.Count??0} / 30  ·  "+(book?.Enabled==true?Ui.T("固定偏好 · 跨对话使用"):Ui.T("已关闭，不写入或发送"));
        setting=false;
    }
    void Switch(string name)
    {
        if(book==null)return;
        Stop();book.Select(name);Draft.Text="";RefreshMemory();ResetChat();camp.Reset();HintText(Ui.T("已切换到 ")+name+"。");
    }
    void RoleChanged(object sender,SelectionChangedEventArgs e)
    {
        if(!setting&&Roles.SelectedItem is string name)Guard(()=>Switch(name));
    }
    void MemoryChanged(object sender,RoutedEventArgs e)=>Guard(()=>{
        Stop();book?.Enable(Remember.IsChecked==true);RefreshMemory();ResetChat();
        HintText(book?.Enabled==true?Ui.T("固定记忆已启用，同一笔记本内的新对话也能使用。"):Ui.T("已停用。原来保存的记忆仍可查看和删除。"));
    });
    string? Input(string title,int limit,string content="")
    {
        Stop();
        var entry=new TextBox{Text=content,MaxLength=limit,Style=(Style)FindResource("Entry")};
        var save=new Button{Content=Ui.T("保存"),IsDefault=true,Style=(Style)FindResource("Primary"),Margin=new Thickness(0,14,0,0)};
        var dialog=new Window{Owner=host,Title=title,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize,
            Background=(Brush)new BrushConverter().ConvertFromString("#142333")!,Width=418,SizeToContent=SizeToContent.Height,FontFamily=FontFamily,
            Content=new StackPanel{Margin=new Thickness(20),Children={entry,save}}};
        save.Click+=(_,_)=>dialog.DialogResult=true;
        dialog.Loaded+=(_,_)=>{entry.Focus();entry.SelectAll();};
        return dialog.ShowDialog()==true?entry.Text:null;
    }
    void NewRole(object sender,RoutedEventArgs e)=>Guard(()=>{if(Input(Ui.T("新角色别名 · 需手动切换"),18) is string name)Switch(name);});
    void AddNote(object sender,RoutedEventArgs e)=>Guard(()=>{
        if(book?.Enabled!=true){HintText(Ui.T("请先启用长期记忆。"));return;}
        if(Input(Ui.T("要记住什么？ · 最多 90 字"),90) is string note){book.Remember(note);RefreshMemory();HintText(Ui.T("已加密保存在本机。"));}
    });
    void DeleteNote(object sender,RoutedEventArgs e)=>Guard(()=>{
        if(Notes.SelectedIndex<0){HintText(Ui.T("请先选择一条记忆。"));return;}
        Stop();book!.Remove(Notes.SelectedIndex);RefreshMemory();ResetChat();HintText(Ui.T("固定记忆已删除，历史对话保留。"));
    });
    void Forget(object sender,RoutedEventArgs e)=>Guard(()=>{
        if(book==null)return;
        Stop();
        if(MessageBox.Show(host,Ui.T("清空「")+book.Current+Ui.T("」的固定记忆？历史对话会保留。"),Ui.T("确认清空"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        book.Clear();RefreshMemory();ResetChat();HintText(Ui.T("固定记忆已删除，历史对话保留。"));
    });
    internal void Stop()
    {
        VoiceStatus();
        generation++;monitor=null;ear.Stop();rack.Stop();
        if(sending)host.CancelChat();
        sending=improvising=voiceTurn=false;UpdateControls();HintText(Ui.T("麦克风已关闭。"));host.Caption("");
    }
    internal void ResetGame(bool stopConversation=true){camp.Reset();if(stopConversation&&Engaged)Stop();}
    void StopClick(object sender,RoutedEventArgs e){CancelDigest();Stop();}
    void PauseChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||PauseChoice.SelectedIndex<0||Engaged)return;
        Guard(()=>{
            var pace=(PauseMode)PauseChoice.SelectedIndex;
            rack.Change(rack.Settings with{Pace=pace});
            ear.Pace=pace;
        });
    }
    void InterruptChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||InterruptChoice.SelectedIndex<0)return;
        if(Engaged)Stop();
        host.SetInterruptMode(InterruptChoice.SelectedIndex);
    }
    void ContinueChanged(object sender,RoutedEventArgs e)=>Guard(()=>
    {
        Stop();
        rack.Change(rack.Settings with {Continue=ContinueTalk.IsChecked==true,Unlimited=Unlimited.IsChecked==true,
            AutoStopListening=AutoStopListening.IsChecked==true});
        SyncRounds();
        if(ContinueTalk.IsChecked==true)HintText(Ui.T("点说一句开始；回答后自动开麦，建议戴耳机。"));
    });
    void UpdateControls()
    {
        Mic.Content=Monitoring?Ui.T("停止回复"):ear.Capturing?Ui.T("说完了"):ear.Listening?Ui.T("取消听写"):sending?Ui.T("停止回复"):Ui.T("说一句");
        Send.IsEnabled=Inputs.IsEnabled=Probe.IsEnabled=RefreshInput.IsEnabled=Recognizer.IsEnabled=PauseChoice.IsEnabled=!Engaged;
        if(!ear.Capturing){Meter.Width=0;MeterText.Text=ear.Peak>0?Ui.T("上次峰值 ")+ear.Peak:Ui.T("未开麦");}
    }
    internal void Poll()
    {
        if((improvising&&!host.InGame&&!host.Resident)||(VoiceActive&&!CanContinueVoice)){Stop();return;}
        if(ear.Expired()){Stop();Report(Ui.T("听写超时，已关麦。"));return;}
        if(ear.Capturing&&!Monitoring&&(host.InGame||host.Resident))host.InputLevel(ear.Peak);
    }
    internal void Hotkey()
    {
        if(Engaged){Stop();return;}
        if(host.InGame&&rack.Settings.Shortcut)StartListening(rack.Settings.Turns);
    }
    void TalkClick(object sender,RoutedEventArgs e)
    {
        if(ear.Capturing&&!Monitoring)ear.Finish();else if(Engaged)Stop();else StartListening(rack.Settings.Turns);
    }
    void StartListening(int turns,bool followUp=false)
    {
        if(shutdown||!CanContinueVoice)return;
        if(ear.InputGain==0){Report(Ui.T("麦克风已静音，请调高麦克风增益。"));return;}
        if(host.RequestBusy&&turns>=0){Report(Ui.T("模型正在处理另一项请求。"));return;}
        if(Inputs.SelectedIndex<0){Report(Ui.T("所选麦克风已断开，请在陪伴面板中重选。"));return;}
        Stop();
        try{OpenInput(turns,followUp);}
        catch(Notice ex){Report(ex.Message);Line(Ui.T("提示"),ex.Message);}
    }
    Action<bool> OpenInput(int turns,bool followUp,PlaybackReference? playback=null)
    {
        var id=generation;
        bool keepWaiting=rack.Settings.KeepWaiting(turns);
        bool watching=playback!=null;
        // Pass ownership of the same live recording to the next turn. Never stop/reopen
        // the input device here: VAD has already buffered the first syllables.
        void TakeOver(bool interrupted)
        {
            if(!watching||monitor!=playback||id!=generation||!ear.Capturing)return;
            if(shutdown||!CanContinueVoice){Stop();return;}
            watching=false;monitor=null;id=++generation;
            sending=voiceTurn=improvising=false;
            ear.EndPlayback();
            if(interrupted)rack.Stop();
            camp.Quiet(Seconds);UpdateControls();
            Report(interrupted?Ui.T("已打断朗读，正在听你说…"):
                keepWaiting?Ui.T("持续监听中 · 静音时等待，按停止关麦。"):Ui.T("正在听  ·  停顿后发送，按停止取消。"));
        }
        ear.Listen((text,error)=>{
                if(id!=generation)return;
                if(watching){
                    // Loss of the capture device ends this generation. Never
                    // reopen a different default mic at playback completion.
                    Stop();
                    if(error!=null)Report(error);
                    return;
                }
                if(!CanContinueVoice){Stop();return;}
                UpdateControls();
                if(turns<0){
                    string msg=(text==null?error:Ui.T("听到：")+text+(error==null?"":Ui.T("（识别把握较低）")))??Ui.T("没有收到文字。");
                    Line(Ui.T("麦克风测试 · ")+ear.EngineName+Ui.T(" · 仅本机"),msg);
                    HintText(msg+" · "+Ui.Pick($"本地测试结束 · 峰值 {ear.Peak} · 未发送到模型",$"Local test · Peak {ear.Peak} · Nothing sent"));
                    return;
                }
                // A false speech start does not consume a turn. Real device/decoder errors still stop.
                if(keepWaiting&&ear.EmptyUtterance){StartListening(turns,followUp);return;}
                if(error!=null){
                    if(!string.IsNullOrWhiteSpace(text)){
                        if(Draft.Text.Length==0)Draft.Text=text;
                        else error=Ui.T("识别把握较低，未自动发送，原输入已保留。");
                        Line(Ui.T("待核对 · 未发送"),text);
                    }
                    Report(error);return;
                }
                _=Submit(text!,turns);
            },followUp,device:rack.Settings.InputName,keepWaiting:keepWaiting,playback:playback,interrupt:()=>TakeOver(true));
        monitor=playback;
        UpdateControls();
        if(watching)HintText(Ui.T("朗读中 · 麦克风已开，可直接说话打断。"));
        else{
            if(turns>0)rack.PrepareReply(Library?.Voice);
            MeterText.Text=Ui.T("等你说话");
            Report(turns<0?Ui.T("本地测麦中，请说「能听到我说话吗」，测试不会发送。"):
                keepWaiting?Ui.T("持续监听中 · 静音时等待，按停止关麦。"):Ui.T("正在听  ·  停顿后发送，按停止取消。"));
        }
        return TakeOver;
    }
    void InputKey(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter&&!e.IsRepeat){e.Handled=true;SendClick(sender,new());}
    }
    async void SendClick(object sender,RoutedEventArgs e)
    {
        var text=Draft.Text.Trim();
        if(text==""||Engaged)return;
        if(host.RequestBusy){HintText(Ui.T("请等待当前请求结束。"));return;}
        Draft.Text="";await Submit(text,0);
    }
    internal Task<string?> SpeakRoute(string text)=>SpeakWithInput(text,null,null,false,0);
    internal async Task<string?> PresentReply(string answer,bool speak,string? cue=null,bool privateCommand=false,int turns=0)
    {
        string caption=Speaker+"  ·  "+answer;
        Line(Speaker,answer);
        if(!speak||rack.Muted){host.Caption(caption);return null;}
        host.Caption(Ui.T("正在准备语音…"));
        return await SpeakWithInput(answer,caption,cue,privateCommand,turns);
    }
    async Task<string?> SpeakWithInput(string answer,string? caption,string? cue,bool privateCommand,int turns)
    {
        int id=generation;
        bool started=false;
        string? inputError=null;
        int next=turns==0?rack.Settings.Turns:VoiceSettings.Remaining(turns);
        bool CanArm()=>next>0&&!rack.Muted&&!shutdown&&id==generation&&!ear.Listening&&ear.InputGain>0&&Inputs.SelectedIndex>=0&&
            (!host.Verification||ear.TestInput!=null)&&host.AllowInterrupt(turns>0);
        PlaybackReference? reference=CanArm()?new():null;
        Action<bool>? takeOver=null;
        try{
            var error=await rack.Speak(answer,cue,localOnly:privateCommand,route:caption==null,
                voice:caption==null?null:Library?.Voice,reference:reference,onStarted:duration=>{
                    if(id!=generation||shutdown)return;
                    started=true;
                    if(reference!=null&&CanArm()){
                        try{takeOver=OpenInput(next,true,reference);}
                        catch(Notice ex){inputError=ex.Message;HintText(inputError);}
                    }
                    if(caption!=null)host.Caption(caption,duration);
                });
            if(id!=generation||shutdown)return null;
            if(!started&&error!=null&&caption!=null)host.Caption(caption);
            if(takeOver!=null&&monitor==reference&&error==null){
                // Give speech begun at the end of the reply time to cross the VAD threshold.
                await Task.Delay(turns==0?500:240);
                if(id==generation&&turns>1&&ContinueTalk.IsChecked==true)takeOver(false);
            }
            return error??inputError;
        }finally{
            if(reference!=null&&monitor==reference){
                monitor=null;ear.Stop();UpdateControls();HintText(Ui.T("麦克风已关闭。"));
            }
        }
    }
    async Task Submit(string raw,int turns)
    {
        if(shutdown||sending)return;
        string text=Dialogue.Short(Dialogue.Clean(raw),1200);
        if(text=="")return;
        int id=++generation;
        rack.Stop();camp.Quiet(Seconds);sending=true;voiceTurn=turns>0;UpdateControls();
        bool resume=false;
        try{
            TrimChat();currentLinks.Clear();
            Line(Ui.T("你")+(voiceTurn?Ui.T(" · 语音"):""),text);
            if(book==null&&Regex.IsMatch(text,"记住|忘记|清空记忆|查看记忆"))throw new Notice(Ui.T("记忆库不可用，未发送指令。"));
            var answer=book?.Command(text,host.FreshScene,host.General,Speaker,()=>Library?.Lines().Select(x=>x.Text)??[]);
            bool privateCommand=answer!=null;
            if(answer!=null){
                RefreshMemory();
                HintText(Ui.T("本机记忆指令  ·  未使用订阅"));
            }else{
                Report(Ui.T("星径正在想  ·  ")+Dialogue.Short(text,46));
                if(CanContinueVoice)rack.PrepareReply(Library?.Voice);
                var response=await host.Chat(text,book?.Context(text,host.General)??"");
                if(id!=generation)return;
                answer=Dialogue.Short(Dialogue.Clean(response.Text),1600);
                if(answer=="")throw new Notice(Ui.T("没有收到回复。"));
                HintText(Ui.T("已回复  ·  ")+(response.Tokens==null?host.Connection.Active:$"{response.Tokens} tokens"));
                RecordExchange(text,answer,voiceTurn);
            }
            var error=await PresentReply(answer,rack.Settings.ReadChat&&CanContinueVoice,privateCommand:privateCommand,turns:turns);
            if(id!=generation)return;
            if(error!=null){VoiceStatus(error,true);HintText(error);return;}
            resume=turns>1&&CanContinueVoice&&ear.InputGain>0&&ContinueTalk.IsChecked==true;
            if(resume)await Task.Delay(500);
        }catch(Exception ex){
            if(id==generation){string msg=ex is Notice?ex.Message:Ui.T("处理失败，请重试。");Report(msg);Line(Ui.T("提示"),msg);}
        }finally{
            if(id==generation){
                sending=voiceTurn=false;UpdateControls();camp.Quiet(Seconds);
                if(resume&&CanContinueVoice)StartListening(VoiceSettings.Remaining(turns),true);
            }
        }
    }
    bool TakeImprov()
    {
        try{
            const string name="companion-quota.json";
            improvCalls??=Data.Read<List<long>>(name)??[];
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if(!Campfire.AllowAI(improvCalls,now))return false;
            improvCalls.Add(now);Data.Save(name,improvCalls);return true;
        }catch{HintText(Ui.T("即兴次数记录不可用，继续使用本地对白。"));return false;}
    }
    internal async void Observe(Scene scene)
    {
        if(host.General||!rack.Settings.Proactive||!host.InGame)return;
        var r=camp.Observe(scene,Seconds,!Engaged&&!rack.Busy&&!host.RequestBusy);
        if(r==null)return;
        if(AutoTalk.IsChecked==true&&host.CanImprovise&&rack.Settings.Clips?.ContainsKey(r.Kind)!=true&&TakeImprov()){
            int id=++generation;
            sending=improvising=true;UpdateControls();
            try{
                string topic=Campfire.Events[r.Kind];
                string prompt="请作为队友主动搭话，刚发生的事件："+topic+"。结合状态或记忆，聊一句自然、轻松、有意思的话，不照搬历史，不报告数据，不超过45字。";
                rack.PrepareReply(Library?.Voice,cue:true);
                var reply=await host.Chat(prompt,book?.Context(topic)??"",automatic:true);
                if(id!=generation)return;
                if(!string.IsNullOrWhiteSpace(reply.Text))r=r with {Text=Dialogue.Short(Dialogue.Clean(reply.Text),90)};
                HintText(Ui.T("AI 即兴搭话")+(reply.Tokens==null?"":$" · {reply.Tokens} tokens"));
            }catch(Exception){if(id==generation){pausedImprov=true;AutoTalk.IsChecked=false;HintText(Ui.T("即兴搭话已暂停，继续使用本地对白。"));}}
            finally{if(id==generation){sending=improvising=false;UpdateControls();}}
            if(id!=generation||!host.CanFinishImprov||host.FreshScene?.Key!=scene.Key)return;
        }
        TrimChat();dialogue.LastEvent=r.Text;
        var error=await PresentReply(r.Text,rack.Settings.ReadChat,r.Kind);
        if(error!=null){VoiceStatus(error,true);HintText(error);}
    }
}
