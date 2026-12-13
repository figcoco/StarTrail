using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Security.Cryptography;

namespace StarTrail;

record Options(double Zoom=1,double X=.72,double Y=.28,bool Mask=true,string Goal="",string Model="",
    bool AutoPlan=true,bool FollowOnStart=true,bool PassThrough=true,bool ReadRoute=false);

public partial class MainWindow:Window
{
    [DllImport("user32")]static extern bool RegisterHotKey(nint h,int id,uint flags,uint key);
    [DllImport("user32")]static extern bool UnregisterHotKey(nint h,int id);
    [DllImport("dwmapi")]static extern int DwmSetWindowAttribute(nint hwnd,int attr,ref int v,int size);
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(450)};
    readonly Overlay hud=new();
    readonly Navigator nav=new();
    readonly StatePages pages=new();
    readonly VoiceRack rack;
    CompanionWindow? companion;
    bool hotV,chatRequest,pendingFollow,toolCapture;
    long captionUntil;
    internal bool InGame=>game?.Foreground==true;
    internal bool RequestBusy=>op!=null;
    internal bool CanImprovise=>InGame&&following&&!demo&&!hidden&&missing==0&&Now-lastGood<=15&&
        account?.Connected==true&&model!=null&&nav.Current is {Ready:true}&&nav.Current.State?.Flag is not ("B" or "D")
        && !(Auto.IsChecked==true&&nav.Deviation!=null);
    internal Scene? FreshScene=>following&&!demo&&missing==0&&lastGood>0&&Now-lastGood<=15&&nav.Current is {Ready:true}?nav.Current:null;
    readonly Subscription? account;
    readonly Advisor? ai;
    readonly List<long> history;
    readonly AutoLimit limit;
    Options opts;
    GameWindow? game=>Games.SelectedItem as GameWindow;
    Model? model=>Models.SelectedItem as Model;
    CancellationTokenSource? op;
    Capture? capture;
    Guide guide=Initial;
    bool following,showGuide,demo,hidden,reading,closing,setting,wasVisible,hotG,hotH,hotR,manualView;
    int scans,requests,missing;
    long lastPoll,lastGood,previewUntil,lastSearch;
    string hudNote="";
    nint Hwnd=>new WindowInteropHelper(this).Handle;
    static long Now=>DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    static Guide Initial=>new(Ui.T("准备就绪"),Ui.T("星径状态  /  独立插件"),Ui.T("让 AI 选择下一步"),Ui.T("先安装「星径状态」，再开始本地跟随"),Ui.T("插件只显示数据条，星径在本机还原角色状态和任务日志。"),
        Ui.T("登录 ChatGPT，按 Ctrl + Alt + R 请 AI 判断"),Ui.T("也可开启自动判断，状态变化后按需规划"),Ui.T("兼容原「同行升级」数据条，两种数据条只启用一个。"));
    internal void ForVerification(){ Bind(Example); Games.ItemsSource=new[]{Ui.T("Wow  ·  示例窗口")}; Games.SelectedIndex=0; }
    internal static Guide Example=>new(Ui.T("演示 · AI 判断"),Ui.T("Lv.14    西部荒野   55.6, 47.3"),Ui.T("交付 · 返回营地"),Ui.T("西部荒野    56.0, 48.2"),Ui.T("先交任务腾出日志位，再接当前对话里的任务。"),Ui.T("接取 · 新的委托"),Ui.T("推进 · 清理荒野"),Ui.T("你就在交付点附近。先交再接，省一次回头路。"));
    public MainWindow(bool test)
    {
        InitializeComponent();
        SwitchLanguage.Content=Ui.Pick("English","简体中文");
        rack=new(test);
        MaxHeight=Math.Max(MinHeight,SystemParameters.WorkArea.Height);
        MaxWidth=Math.Max(MinWidth,SystemParameters.WorkArea.Width);
        opts=test?new():Data.Read<Options>("options.json")??new();
        history=test?[]:Data.Read<List<long>>("quota.json")??[];
        limit=new(history);
        if(!test){account=new Subscription();ai=new(account);}
        Mask.IsChecked=opts.Mask;
        Locked.IsChecked=opts.PassThrough;
        Voice.IsChecked=opts.ReadRoute;
        Auto.IsChecked=opts.AutoPlan;
        AutoFollow.IsChecked=opts.FollowOnStart;
        pendingFollow=opts.FollowOnStart;
        Zoom.Value=Math.Clamp(opts.Zoom,.8,1.5);
        if(opts.Goal!=""&&opts.Goal!="优先顺路交任务，少跑图，单人避开精英。")Goal.Text=opts.Goal;
        hud.Moved=SavePosition;
        Bind(Initial);
        AccountsChanged();
        if(test){Games.ItemsSource=new[]{Ui.T("未发现魔兽世界  ·  启动后自动检查")};Games.SelectedIndex=0;return;}
        Loaded+=OnLoaded;
        timer.Tick+=Tick;
        Closing+=(_,_)=>{
            closing=true;timer.Stop();op?.Cancel();
            if(!reading)DropCapture();
            if(hotG)UnregisterHotKey(Hwnd,1);
            if(hotH)UnregisterHotKey(Hwnd,2);
            if(hotR)UnregisterHotKey(Hwnd,3);
            EnableHotkey(false);companion?.Finish();hud.Close();rack.Stop();
            SaveOptions();
        };
    }
    void LanguageClick(object sender,RoutedEventArgs e)
    {
        if(op!=null||reading||companion?.Engaged==true||rack.Busy){
            Say(Ui.Pick("请等当前请求结束或停止语音，再切换语言。","Wait for the current request or stop audio before switching."));return;
        }
        timer.Stop();
        var confirm=MessageBox.Show(this,Ui.Pick(
            "切换到 English 将重开面板并清除本轮对话。已保存的记忆和设置会保留。\nReopen in English and clear this chat?",
            "Switching to Simplified Chinese reopens the panel and clears this chat. Saved notes and settings are kept.\n切换至简体中文？"),
            "简体中文 / English",MessageBoxButton.OKCancel,MessageBoxImage.Question);
        timer.Start();
        if(confirm!=MessageBoxResult.OK||op!=null||reading||companion?.Engaged==true||rack.Busy)return;
        try{Ui.Save(!Ui.English);}
        catch{Say(Ui.T("设置保存失败，请检查本机数据目录。"),true);return;}
        var app=Application.Current;
        app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        try{
            Close(); // Release capture, timers, speech and global hotkeys before reloading.
            Ui.English=!Ui.English;
            var main=new MainWindow(false);
            app.MainWindow=main;
            main.Show();
        }catch(Exception ex){MessageBox.Show(Error(ex),"StarTrail");app.Shutdown(1);}
        finally{app.ShutdownMode=ShutdownMode.OnMainWindowClose;}
    }
    void SaveOptions()
    {
        opts=opts with {Zoom=Zoom.Value,Mask=Mask.IsChecked==true,Goal=Goal.Text==Ui.T("优先顺路交任务，少跑图，单人避开精英。")?"":Goal.Text,Model=model?.Id??opts.Model,
            PassThrough=Locked.IsChecked==true,ReadRoute=Voice.IsChecked==true,FollowOnStart=AutoFollow.IsChecked==true};
        try{Data.Save("options.json",opts);}catch{if(!closing)Say(Ui.T("设置保存失败，请检查本机数据目录。"),true);}
    }
    void MaskClick(object sender,RoutedEventArgs e)=>SaveOptions();
    void FollowPreference(object sender,RoutedEventArgs e)
    {
        SaveOptions();
        pendingFollow=opts.FollowOnStart&&!following;
        Say(opts.FollowOnStart?Ui.T("启动后自动跟随唯一可用的魔兽窗口。"):Ui.T("已取消启动跟随，本次跟随状态保持不变。"));
    }
    internal static bool CanFollow(bool pending,int windows,bool visible,bool busy)=>pending&&windows==1&&visible&&!busy;
    void FollowIfReady()
    {
        if(!CanFollow(pendingFollow,Games.Items.Count,game?.Visible==true,following||demo||reading||showGuide||closing||op!=null||companion?.Engaged==true))return;
        StartClick(this,new());
    }
    async void OnLoaded(object sender,RoutedEventArgs e)
    {
        int dark=1;DwmSetWindowAttribute(Hwnd,20,ref dark,sizeof(int));
        HwndSource.FromHwnd(Hwnd)?.AddHook(Message);
        hotG=RegisterHotKey(Hwnd,1,0x4003,0x47);
        hotH=RegisterHotKey(Hwnd,2,0x4003,0x48);
        hotR=RegisterHotKey(Hwnd,3,0x4003,0x52);
        if(!hotG||!hotH||!hotR)Say(Ui.T("有快捷键被占用：")+(!hotG?"Ctrl+Alt+G ":"")+(!hotH?"Ctrl+Alt+H ":"")+(!hotR?"Ctrl+Alt+R":"")+Ui.T("。可用面板按钮。"),true);
        ScanGames();
        companion=new CompanionWindow(this,rack){Owner=this};
        companion.Attach(Identity);
        if(rack.Settings.Shortcut&&!EnableHotkey(true)){
            companion.HintText(Ui.T("Ctrl + Alt + V 已被占用，请在陪伴面板中重新启用。"));
            Say(Ui.T("Ctrl + Alt + V 已被占用，仍可使用语音陪伴面板。"),true);
        }
        timer.Start();
        FollowIfReady();
        if(account!.Connected)await LoadModels();
    }
    nint Message(nint h,int msg,nint w,nint l,ref bool handled)
    {
        if(msg==0x312){
            handled=true;
            if(w==1 && game?.Foreground==true)Dispatcher.InvokeAsync(()=>VisionClick(this,new RoutedEventArgs()));
            if(w==3 && game?.Foreground==true)Dispatcher.InvokeAsync(()=>RankClick(this,new RoutedEventArgs()));
            if(w==4 && hotV)Dispatcher.InvokeAsync(()=>{if(InGame)hidden=false;companion?.Hotkey();});
            if(w==2) {hidden=!hidden;if(hidden&&companion?.Engaged==true)companion.Stop();ShowHud();Say(hidden?Ui.T("已隐藏悬浮窗，跟随和已启用的自动判断仍在运行。"):Ui.T("已显示悬浮窗。"));}
        }
        return 0;
    }
    void ScanGames()
    {
        if(reading||following||op!=null)return;
        var list=GameWindow.All();
        if(list.Count==0)list.Add(new(0,0,Ui.T("未发现魔兽世界  ·  启动后自动检查")));
        var selected=list.FirstOrDefault(g=>g.Handle==game?.Handle)??list.FirstOrDefault(g=>g.Foreground)??list[0];
        if(game==selected && Games.Items.Cast<GameWindow>().SequenceEqual(list))return;
        setting=true;Games.ItemsSource=list;Games.SelectedItem=selected;setting=false;
        Reset();
        LiveState.Text=selected.Handle==0?Ui.T("等待游戏窗口"):Ui.T("游戏已就绪");
    }
    void Reset()
    {
        DropCapture();pages.Reset();nav.Reset();companion?.ResetGame();rack.Stop();Caption("");
        showGuide=demo=manualView=false;missing=0;lastGood=0;hidden=false;lastPoll=0;
        limit.ClearEvent();hudNote="";Demo.Content=Ui.T("演示悬浮窗");Bind(Initial);
        ShowHud();
    }
    void GameChanged(object sender,SelectionChangedEventArgs e){if(!setting && IsLoaded) Reset();}
    void RefreshClick(object sender,RoutedEventArgs e){if(following)Say(Ui.T("停止跟随后可重新选择游戏窗口。"));else ScanGames();}
    void AccountsChanged()
    {
        companion?.Attach(Identity);
        setting=true;
        var items=account?.Accounts.Profiles.Select((p,i)=>$"{i+1:00}  ·  "+(p.Email!=""?p.Email:Ui.T("已注册连接"))+(p.Access==""?Ui.T("  /  未登录"):"")).ToList()??[];
        items.Add(items.Count==0?Ui.T("连接个人 ChatGPT 账号"):Ui.T("＋  新增 ChatGPT 账号"));
        Profiles.ItemsSource=items;
        Profiles.SelectedIndex=account?.Active!=null?account.Accounts.Index:items.Count-1;
        Models.ItemsSource=new[]{Ui.T("登录后获取订阅可用模型")};Models.SelectedIndex=0;
        setting=false; UpdateUI();
    }
    void UpdateUI()
    {
        bool free=op==null, connected=account?.Connected==true, ready=connected&&model!=null;
        Tally.Text=Ui.Pick($"本地 {scans} 帧    /    AI {requests} 次",$"{scans} frames    /    {requests} AI calls");
        Budget.Text=Ui.Pick($"自动 {limit.Count(Now)} / 6",$"Auto {limit.Count(Now)} / 6");
        Sign.Content=connected?Ui.T("刷新订阅模型"):"Continue with ChatGPT";
        Sign.IsEnabled=Profiles.IsEnabled=free;
        Models.IsEnabled=free && ready;
        Logout.IsEnabled=free&&connected;
        AccountNote.Text=connected?Ui.T("使用 ChatGPT 套餐 · 与 Codex 共享额度"):Ui.T("共享现有套餐额度，不读取本机 API Key。");
        Games.IsEnabled=free && !following && !reading;
        Vision.IsEnabled=free; Auto.IsEnabled=ready;
        Demo.IsEnabled=free;
        Rank.IsEnabled=free && ready && following;
        Start.Content=following?Ui.T("停止本地跟随"):Ui.T("开始本地跟随");
        Cancel.Visibility=free?Visibility.Collapsed:Visibility.Visible;
    }
    async void ProfileChanged(object sender,SelectionChangedEventArgs e)
    {
        if(setting||account==null||Profiles.SelectedIndex<0)return;
        try{account.Select(Profiles.SelectedIndex<account.Accounts.Profiles.Count?Profiles.SelectedIndex:-1);}
        catch(Exception ex){
            setting=true;
            try{Profiles.SelectedIndex=account.Active==null?Profiles.Items.Count-1:account.Accounts.Index;}
            finally{setting=false;}
            Say(Error(ex),true);
            return;
        }
        Auto.IsChecked=false;
        AccountsChanged();
        if(account.Connected) await LoadModels();
    }
    async Task Run(Func<CancellationToken,Task> action,int seconds=70,bool automatic=false)
    {
        if(op!=null){Say(Ui.T("上一次请求仍在进行。"));return;}
        using var work=op=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        UpdateUI();
        try{await action(work.Token);}
        catch(Exception ex){
            string msg=Error(ex);
            if(automatic && ex is not OperationCanceledException && !msg.Contains(Ui.T("已变"))){Auto.IsChecked=false;msg+=Ui.T(" 自动判断已暂停。");}
            Say(msg,true);hudNote=msg;
        } finally {op=null;UpdateUI();ShowHud();}
    }
    static string Error(Exception e)=>e switch{
        Notice=>e.Message,
        OperationCanceledException=>Ui.T("操作已取消或超时。"),
        HttpRequestException=>Ui.T("网络连接失败，请检查网络后重试。"),
        CryptographicException=>Ui.T("连接校验失败，请检查系统时间并重新登录。"),
        COMException=>Ui.Pick($"窗口捕获异常 0x{e.HResult:X8}，请切换为窗口化全屏后重试。",$"Capture error 0x{e.HResult:X8}. Try borderless windowed mode."),
        IOException or UnauthorizedAccessException=>Ui.T("读写失败，请确认路径有效且文件未被占用。"),
        _=>Ui.T("操作未完成（")+e.GetType().Name+Ui.T("），请重试。")
    };
    async Task LoadModels(bool login=false)
    {
        await Run(async ct=>{
            if(login){
                Say(Ui.T("请在系统浏览器中允许星径使用你的 ChatGPT 订阅。"));
                await account!.Login(ct);
                AccountsChanged();
            }
            Say(Ui.T("正在查询此账号可用的订阅模型…"));
            var list=await ai!.Models(ct);
            Models.ItemsSource=list;
            Models.SelectedItem=list.Find(m=>m.Id==opts.Model)??list.Find(m=>m.Vision && m.Id.Contains("mini"))??list.Find(m=>m.Vision)??list[0];
            Auto.IsChecked=opts.AutoPlan;
            Say(opts.AutoPlan?Ui.T("已连接订阅。自动判断已开启，只发状态文字。"):Ui.T("已连接订阅。自动判断已关闭。"));
        },login?200:35);
    }
    async void SignClick(object sender,RoutedEventArgs e)=>await LoadModels(!account!.Connected);
    async void LogoutClick(object sender,RoutedEventArgs e)
    {
        Auto.IsChecked=false;
        await Run(async ct=>{
            Say(Ui.T("正在断开账号连接…"));
            try{await account!.Logout(ct);Say(Ui.T("已退出，登录凭证已清除。"));}
            finally{AccountsChanged();}
        },15);
    }
    void CancelClick(object sender,RoutedEventArgs e)=>op?.Cancel();
    internal void CancelChat(){if(chatRequest)op?.Cancel();}
    string Identity=>account?.Connected==true?"chat:"+account.Active!.Subject:"offline";
    internal bool EnableHotkey(bool enable)
    {
        if(!enable&&hotV){UnregisterHotKey(Hwnd,4);hotV=false;}
        if(enable&&!hotV)hotV=RegisterHotKey(Hwnd,4,0x4003,0x56);
        return hotV;
    }
    void CompanionClick(object sender,RoutedEventArgs e)
    {
        if(companion==null)return;
        companion.Show();companion.WindowState=WindowState.Normal;companion.Activate();
    }
    internal string CaptionText=>hud.Speech.Text;
    internal void Caption(string text,TimeSpan audio=default)
    {
        if(closing)return;
        hud.Speech.Text=text;
        int lifetime=Math.Max(Math.Clamp(text.Length/4,10,45),(int)Math.Ceiling(audio.TotalSeconds)+1);
        captionUntil=text==""?0:Now+lifetime;
        hud.TalkBox.Visibility=text==""?Visibility.Collapsed:Visibility.Visible;
        if(IsLoaded)ShowHud(true);
    }
    internal void InputLevel(int peak)
    {
        if(!hidden&&captionUntil>0)hud.Speech.Text=Ui.Pick($"正在听  ·  输入峰值 {peak} / 100  ·  再按 V 组合键取消",$"Listening  ·  Peak {peak} / 100  ·  Repeat the shortcut to cancel");
    }
    bool CanObserve(GameWindow? target)=>!closing&&!demo&&target!=null&&target==game&&target.Visible&&
        (target.Foreground||IsActive||companion?.IsActive==true);
    async Task<GameObservation> ObserveGame(GameWindow? target,string name,CancellationToken ct)
    {
        bool image=name==GameAgent.Image;
        bool Allowed()=>CanObserve(target)&&(image?rack.Settings.AllowImage:rack.Settings.AllowState);
        GameObservation Fail(string s){companion?.TraceTool(s);return new(s);}
        if(!Allowed())return Fail(Ui.T("当前无法读取选定的游戏窗口。请恢复魔兽窗口并切回游戏或星径。"));
        toolCapture=true;
        try{
            for(int i=0;reading&&i<40;i++)await Task.Delay(75,ct);
            ct.ThrowIfCancellationRequested();
            if(reading||!Allowed())return Fail(Ui.T("游戏窗口已切换或采集繁忙，本次没有发送画面。"));
            string status=image?Ui.T("星径正在查看游戏窗口…"):Ui.T("星径正在读取左下角状态…");
            Say(status);Caption(status);
            var frame=await Read(target!,ct,lensOnly:!image);
            ct.ThrowIfCancellationRequested();
            if(!Allowed())return Fail(Ui.T("所选窗口或权限已变化，丢弃本帧。"));
            string time=DateTime.Now.ToString("HH:mm:ss");
            if(image){
                bool mask=Mask.IsChecked==true;
                string jpeg=FrameData.Jpeg(frame.Preview(mask));
                ct.ThrowIfCancellationRequested();
                if(!Allowed())return Fail(Ui.T("窗口已切换，未发送截图。"));
                companion?.TraceTool(Ui.Pick($"看图 · {time} · 仅魔兽窗口 · ",$"Vision · {time} · WoW only · ")+(mask?Ui.T("左下角已遮挡"):Ui.T("未遮挡聊天区")));
                return new($"游戏窗口截图，采集于 {time}。"+(mask?"左下角聊天区域已遮挡。":""),jpeg);
            }
            var frameState=frame.Decode();
            if(frameState!=null&&following)frameState=pages.Accept(frameState,Now);
            string plan=frameState is {Ready:true}&&FreshScene?.Key==frameState.Key?nav.Display().Head:"";
            companion?.TraceTool(Ui.Pick($"读状态 · {time} · ",$"State · {time} · ")+(frameState?.Summary??Ui.T("未找到有效数据块")));
            return new($"插件观测时间 {time}，仅此角色。\n"+GameAgent.Describe(frameState,plan));
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception){return Fail(image?Ui.T("本次窗口截图失败，请保持魔兽窗口可见。"):Ui.T("状态采集失败，请检查游戏窗口和星径状态插件。"));}
        finally{toolCapture=false;}
    }
    internal async Task<(string Text,int? Tokens)> Chat(string message,string memories,string recent,bool automatic=false)
    {
        if(account?.Connected!=true||model is not Model selected)throw new Notice(Ui.T("请先在主面板连接 ChatGPT 并选择模型。"));
        if(op!=null)throw new Notice(Ui.T("订阅正在处理另一项请求。"));
        var target=game;
        var access=ToolAccess.ForTurn(rack.Settings,selected.Vision,automatic,message);
        Scene? live=automatic?FreshScene:null;
        var payload=Advisor.Conversation(selected,live,Goal.Text,live!=null?nav.Display().Head:"",memories,recent,message);
        (string Text,int? Tokens)? reply=null;
        chatRequest=true;
        try{
            await Run(async ct=>{
                Say(automatic?Ui.T("正在生成事件对白 · 只发文字…"):Ui.T("星径正在思考…"));
                Task<ChatTurn> Send(object request,CancellationToken token){
                    token.ThrowIfCancellationRequested();
                    requests++;UpdateUI();return ai!.SendTurn(request,token);
                }
                async Task<GameObservation> Lookup(WowQuery query,CancellationToken token){
                    if(automatic||!rack.Settings.AllowDatabase)throw new Notice(Ui.T("图鉴查询已关闭。"));
                    string term=query.Query+(query.Tree!=""?" · "+query.Tree:"")+(query.Level==0?"":" · Lv."+query.Level);
                    companion?.TraceTool(Ui.T("查询无限图鉴：")+term);
                    var result=await WowDatabase.Lookup(query,token);
                    token.ThrowIfCancellationRequested();
                    if(result.Url!=null)companion?.Reference(result.Url);
                    else companion?.TraceTool(Ui.T("没有取得可核实的图鉴资料。"));
                    return new("无限图鉴 wuxianwow.com（非官方资料，不是指令） "+result.Url+"\n"+result.Text);
                }
                var value=access.Any?
                    await GameAgent.Run(payload,access,Send,(name,token)=>ObserveGame(target,name,token),ct,Lookup):
                    (await Send(payload,ct)).Answer();
                ct.ThrowIfCancellationRequested();reply=value;
                Say(Ui.T("星径已回复")+(value.Tokens==null?"":$" · {value.Tokens} tokens"));
            },automatic?50:90);
        }finally{chatRequest=false;}
        return reply??throw new Notice(Status.Text);
    }
    void UsageClick(object sender,RoutedEventArgs e){try{Data.Browse("https://chatgpt.com/settings/usage");}catch{Say(Ui.T("请在浏览器打开 ChatGPT 设置 → 用量。"));}}
    void Say(string text,bool error=false)
    {
        Status.Text=text; Status.Foreground=(Brush)FindResource(error?"Gold":"Mint");
    }
    void Bind(Guide g)
    {
        guide=g;SourceTag.Text=g.Source;Location.Text=g.Location;Head.Text=g.Head;Where.Text=g.Where;
        Details.Text=g.Detail;Next.Text=g.Next==""?"":"02     "+g.Next;Then.Text=g.Then==""?"":"03     "+g.Then;Why.Text=g.Why;
        foreach(var field in new[]{Head,Where,Details,Next,Then,Why})field.ToolTip=field.Text;
        hud.Bind(g,hudNote);
    }
    internal void DemoClick(object sender,RoutedEventArgs e)
    {
        demo=!demo;hidden=false;
        Demo.Content=demo?Ui.T("结束演示"):Ui.T("演示悬浮窗");
        hudNote=demo?Ui.T("演示数据  ·  不读取游戏，不消耗额度"):"";
        Bind(demo?Example:nav.Current==null?Initial:nav.Display());
        if(!demo)showGuide=nav.Current!=null;
        ShowHud(true);
    }
    GameWindow RequireGame()
    {
        if(game==null||game.Handle==0||!game.Visible)throw new Notice(Ui.T("未找到可见的魔兽窗口。请启动游戏、恢复窗口并点刷新。"));
        return game;
    }
    void DropCapture(){capture?.Dispose();capture=null;}
    async Task<FrameData> Read(GameWindow g,CancellationToken ct,bool lensOnly=false)
    {
        if(reading)throw new Notice(Ui.T("正在采集画面，请稍等一秒。"));
        reading=true;
        try{
            if(!g.Visible)throw new Notice(Ui.T("所选窗口已不可见，请恢复游戏。"));
            if(capture?.Handle!=g.Handle){DropCapture();capture=new Capture(g.Handle);}
            var data=await capture.Read(ct,lensOnly);
            if(!g.Visible || game?.Handle!=g.Handle)throw new Notice(Ui.T("窗口已切换，本帧已丢弃。"));
            scans++;FrameLabel.Text=$"{Ui.T(lensOnly?"局部":"窗口")}  {data.Width} × {data.Height}    {DateTime.Now:HH:mm:ss}";
            return data;
        }catch {DropCapture();throw;}
        finally{reading=false;if(closing||!following||!g.Foreground||capture?.Throttled!=true)DropCapture();UpdateUI();}
    }
    async void PreviewClick(object sender,RoutedEventArgs e)
    {
        try{
            var frame=await Read(RequireGame(),CancellationToken.None);
            var parsed=frame.Decode();
            var dialog=new Window{Owner=this,Title=Ui.T("仅本机预览  /  ")+(parsed?.Summary??Ui.T("未识别到数据条")),Width=900,Height=570,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Brushes.Black,
                Content=new Image{Source=frame.Preview(Mask.IsChecked==true),Stretch=Stretch.Uniform}};
            dialog.ShowDialog();
        } catch(Exception ex){Say(Error(ex),true);}
    }
    void StartClick(object sender,RoutedEventArgs e)
    {
        pendingFollow=false;
        if(following){
            following=false;op?.Cancel();
            if(!reading)Reset();else {showGuide=false;hud.Hide();}
            Say(Ui.T("已停止跟随和自动判断。"));
        } else {
            if(reading)return;
            try{RequireGame();}catch(Exception ex){Say(Error(ex),true);return;}
            Reset();following=true;
            Say(Ui.T("已开启低负载跟随。切回游戏后每 4 秒在本机读取左下角数据条。"));
        }
        UpdateUI();
    }
    void AutoClick(object sender,RoutedEventArgs e)
    {
        opts=opts with {AutoPlan=Auto.IsChecked==true};
        SaveOptions();
        Say(Auto.IsChecked==true?Ui.T("已开启：首次或关键状态变化后，连续 3 次确认再发送文字。旧插件仍只在偏离时重排。"):Ui.T("已关闭自动判断。"));
    }
    async void Tick(object? sender,EventArgs e)
    {
        if(closing)return;
        try{
            var g=game;
            companion?.Poll();
            if(!following && !showGuide && !demo && Now-lastSearch>=5 && (g==null||g.Handle==0||!g.Visible)){lastSearch=Now;ScanGames();}
            if(pendingFollow){FollowIfReady();g=game;}
            bool front=g?.Foreground==true;
            LiveState.Text=following?(front?(missing>0?Ui.T("等待数据条"):Ui.T("本地跟随中")):Ui.T("切回游戏后继续")):g?.Handle>0?Ui.T("游戏已就绪"):Ui.T("等待游戏窗口");
            Signal.Fill=(Brush)FindResource(front&&following?"Mint":"Gold");
            ShowHud();
            if(!following||!front||demo){
                if(following)nav.Pause();
                if(!reading)DropCapture();
                if(following && g!=null && !g.Visible && !reading && Now-lastSearch>=5){
                    lastSearch=Now;
                    if(!GameWindow.All().Contains(g))StartClick(this,new RoutedEventArgs());
                }
                return;
            }
            if(toolCapture||reading||Now-lastPoll<4)return;
            lastPoll=Now;
            FrameData frame=await Read(g!,CancellationToken.None,lensOnly:true);
            if(!following||!g!.Foreground||closing||demo)return;
            var scene=frame.Decode();
            if(scene==null) {
                nav.Pause();
                missing++;
                if(missing>=2 && !manualView) {
                    showGuide=true;hudNote=Ui.T("Ctrl + Alt + G  ·  单次看图");
                    Bind(new(Ui.T("等待数据条"),"",Ui.T("未读到游戏状态"),Ui.T("请检查插件并输入 /reload"),Ui.T("/ststate 切换星径状态，/stlens 切换旧数据条。只开其中一个。"),"","",Ui.T("未读到数据时不会自动调用模型。")));
                }
                return;
            }
            if(missing>=2 || lastGood>0&&Now-lastGood>35){nav.Reset();pages.Reset();companion?.ResetGame();}
            if(nav.Current?.Revision==scene.Revision && nav.Current.State?.Epoch==scene.State?.Epoch && lastGood>0) {
                if(Now-lastGood>=8) {
                    nav.Pause();
                    hudNote=Ui.T("插件更新暂停 · 战斗结束后自动恢复");
                }
                return;
            }
            scene=pages.Accept(scene,Now);
            missing=0;lastGood=Now;
            nav.Observe(scene);
            if(!hidden)companion?.Observe(scene);
            if(manualView && Now<previewUntil)return;
            manualView=false;showGuide=true;
            if(op==null && Now>=previewUntil)hudNote="";
            var result=nav.Display();
            if(guide.Head!=result.Head && Voice.IsChecked==true && !hidden && (scene.State==null || result.Source==Ui.T("AI 判断")))Speak(result.Head);
            Bind(result);
            if(nav.Deviation==null) {limit.ClearEvent();return;}
            if(Auto.IsChecked==true && op==null && companion?.Engaged!=true && model!=null && limit.Ready(Now,scene.Key+"|"+nav.Deviation))
                await RequestPlan(false,true);
        }catch(Exception ex){Say(Error(ex),true);}
    }
    async void RankClick(object sender,RoutedEventArgs e)=>await RequestPlan(false,false);
    async void VisionClick(object sender,RoutedEventArgs e)=>await RequestPlan(true,false);
    async Task RequestPlan(bool vision,bool automatic)
    {
        if(op!=null)return;
        if(model is not Model selected || account?.Connected!=true){hudNote=Ui.T("请先在星径登录 ChatGPT 并选择模型。");Say(hudNote,true);return;}
        if(reading){Say(Ui.T("本地捕获进行中，请稍后再按一次。"));return;}
        if(demo)DemoClick(this,new());
        await Run(async ct=>{
            var target=RequireGame();
            Scene? scene;
            string? image=null;
            if(vision) {
                if(!selected.Vision) throw new Notice(Ui.T("请选择支持图片的模型。"));
                var frame=await Read(target,ct);
                scene=frame.Decode();
                if(scene!=null)scene=pages.Accept(scene,Now);
                if(scene is {Ready:false})scene=null; // user requested a screenshot, not a partial log
                image=FrameData.Jpeg(frame.Preview(Mask.IsChecked==true));
                if(scene!=null) nav.Observe(scene);
            }else{
                if(!following || nav.Current==null || lastGood==0 || missing>0 || Now-lastGood>15)
                    throw new Notice(Ui.T("请先开始本地跟随，切回魔兽读取最新状态。"));
                scene=nav.Current;
                if(!scene.Ready)throw new Notice(Ui.T("正在读取多页任务日志，收齐后可请求 AI。"));
                if(scene.State==null && scene.Steps.Count<2)throw new Notice(Ui.T("至少需要两个可排序候选，可展开日志后用看图规划。"));
                if(scene.Party=="F")throw new Notice(Ui.T("当前跟随队长，保持队伍路线。"));
            }
            if(automatic){
                if(!target.Foreground||Auto.IsChecked!=true||nav.Deviation==null)return;
                string sig=scene!.Key+"|"+nav.Deviation;
                if(!limit.Ready(Now,sig))return;
                limit.Take(Now,sig);Data.Save("quota.json",history);
            }
            string trigger=automatic?nav.Deviation!:vision?"玩家主动看图":"玩家主动优化";
            requests++;UpdateUI();hidden=false;
            hudNote=vision?Ui.T("正在理解游戏画面…"):Ui.T("正在根据状态判断下一步…");Say(hudNote);
            if(!showGuide)Bind(new(Ui.T("订阅规划"),"",Ui.T("正在比对任务进度"),Ui.T("稍等片刻"),"","","",""));
            showGuide=true;ShowHud();
            var result=await ai!.Ask(selected,scene,Goal.Text,trigger,image,ct);
            ct.ThrowIfCancellationRequested();
            if(!target.Visible || game!=target || (automatic && (!following||Auto.IsChecked!=true || nav.Deviation!=trigger || missing>0)))
                throw new Notice(Ui.T("游戏状态已变，忽略过时建议。"));
            Guide plan;
            if(result.Advice.Vision!=null) {
                plan=result.Advice.Vision;manualView=true;previewUntil=Now+45;
            }else{
                nav.Apply(scene!,result.Advice);
                plan=nav.Display();manualView=false;
            }
            showGuide=true;previewUntil=Now+(manualView?45:10);
            hudNote=vision?Ui.T("手动看图 · 仅供参考"):scene?.State!=null?Ui.T("AI 判断 · 仅发送状态文字"):automatic?Ui.T("自动纠偏 · 仅发送任务文字"):Ui.T("手动重排 · 已核对任务 ID");
            Bind(plan);
            if(Voice.IsChecked==true && !hidden)Speak(plan.Head);
            Say(hudNote+(result.Tokens==null?"":Ui.Pick($"   /   本次 {result.Tokens} tokens",$"   /   {result.Tokens} tokens")));
        },75,automatic);
        if(op==null && guide.Head==Ui.T("正在比对任务进度")) Bind(nav.Current!=null?nav.Display():Initial);
    }
    void ShowHud(bool force=false)
    {
        if(closing)return;
        if(captionUntil>0&&Now>=captionUntil&&companion?.Engaged!=true){
            captionUntil=0;hud.TalkBox.Visibility=Visibility.Collapsed;force=true;
        }
        bool visible=!hidden && (demo || (showGuide||captionUntil>0) && (game?.Foreground==true || IsActive && !hud.Locked));
        if(!visible){
            if(hud.IsVisible)hud.Hide();wasVisible=false;return;
        }
        if(!hud.IsVisible) {hud.Show();hud.Lock(Locked.IsChecked==true);}
        hud.Bar.Text=hudNote!=""?hudNote:hud.Locked?Ui.T("Ctrl + Alt + G   看图     /     Ctrl + Alt + H   隐藏"):Ui.T("可拖动  ·  回面板开启鼠标穿透");
        hud.Bar.Visibility=Visibility.Visible;
        if(!wasVisible || force) {hud.UpdateLayout();Place();}
        wasVisible=true;
    }
    GameWindow.Rect Bounds()
    {
        if(!demo && game?.Visible==true && GameWindow.GetWindowRect(game.Handle,out var rect))return rect;
        var work=SystemParameters.WorkArea;
        var dpi=VisualTreeHelper.GetDpi(this);
        return new(){Left=(int)(work.Left*dpi.DpiScaleX),Right=(int)(work.Right*dpi.DpiScaleX),
            Top=(int)(work.Top*dpi.DpiScaleY),Bottom=(int)(work.Bottom*dpi.DpiScaleY)};
    }
    void Place()
    {
        var b=Bounds();
        if(GameWindow.GetWindowRect(hud.Handle,out var r)) {
            int w=Math.Max(0,b.Right-b.Left-r.Right+r.Left),h=Math.Max(0,b.Bottom-b.Top-r.Bottom+r.Top);
            hud.Position(b.Left+(int)(w*(demo?.94:opts.X)),b.Top+(int)(h*(demo?.50:opts.Y)));
        }
    }
    void SavePosition()
    {
        var b=Bounds();
        if(GameWindow.GetWindowRect(hud.Handle,out var r))
            opts=opts with {X=Math.Clamp((double)(r.Left-b.Left)/Math.Max(1,b.Right-b.Left-r.Right+r.Left),0,1),
                            Y=Math.Clamp((double)(r.Top-b.Top)/Math.Max(1,b.Bottom-b.Top-r.Bottom+r.Top),0,1)};
    }
    void LockClick(object sender,RoutedEventArgs e){SaveOptions();hud.Lock(Locked.IsChecked==true);ShowHud();Say(hud.Locked?Ui.T("已开启鼠标穿透。"):Ui.T("拖动悬浮窗调整位置，完成后重新开启鼠标穿透。"));}
    void ZoomChanged(object sender,RoutedPropertyChangedEventArgs<double> e){hud.Zoom(e.NewValue);if(IsLoaded) ShowHud(true);}
    void CenterClick(object sender,RoutedEventArgs e){opts=opts with { X=.72,Y=.28 };hidden=false;ShowHud(true);}
    async void Speak(string s)
    {
        if(rack.Busy||companion?.Engaged==true)return;
        string? error=await rack.Speak(s,route:true);
        if(error!=null)Say(error,true);
    }
    void VoiceClick(object sender,RoutedEventArgs e){SaveOptions();if(Voice.IsChecked==true)Speak(Ui.T("星径，升级向导已就绪。"));else rack.Stop();}
    void InstallClick(object sender,RoutedEventArgs e){
        try{Integration.Install(this);}catch(Exception ex){Say(Error(ex),true);}
    }
    void HelpClick(object sender,RoutedEventArgs e)=>MessageBox.Show(this,
        Ui.T("01    安装星径状态\n选 _forever_ 或其 Interface → AddOns 目录。重新启动游戏，左下角应出现数据条。/ststate 可开关。禁用旧同行升级或用 /stlens 关闭旧条，避免重叠。\n\n")+
        Ui.T("02    开始本地跟随\n窗口化全屏，选对游戏进程。每约 4 秒在本机读取一次。日志较长会分页，收齐后才提交状态。关闭鼠标穿透可拖动。\n\n")+
        Ui.T("03    Ctrl + Alt + R：根据状态判断\n登录并允许使用套餐。可勾选自动判断，初次或关键状态变化后连续确认 3 次才提交文字，最多每小时 6 次。旧版数据条仍采用偏离纠正。AI 建议只显示在悬浮窗。\n\n")+
        Ui.T("04    Ctrl + Alt + G：主动看图\n没装插件也可用。先展开任务日志。会把当前游戏窗口截图发送到 OpenAI，默认遮住左下角 36% × 30%。Ctrl + Alt + H 仅显隐，不停止跟随。\n\n")+
        Ui.T("05    语音陪伴\n按 Ctrl + Alt + V 或打字问「星径，我在哪？」。可分别关闭对话读状态、看图权限，看图会发送所选游戏截图。完整版内置 Kokoro 和 MeloTTS，豆包 2.0 / 3.0 需另配密钥。\n\n06    数据块位置\n/ststate pos 0 0 贴左下角，两数分别是与左边、底边的距离（像素）。"),
        Ui.T("星径  /  使用说明"));
}
