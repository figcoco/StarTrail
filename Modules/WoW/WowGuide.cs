using System.Windows;
using System.Windows.Media;

namespace StarTrail;

public partial class MainWindow
{
    void FollowPreference(object sender,RoutedEventArgs e)
    {
        SaveOptions();
        pendingFollow=!General&&opts.FollowOnStart&&!following;
        Say(opts.FollowOnStart?Ui.T("启动后自动跟随唯一可用的魔兽窗口。"):Ui.T("已取消启动跟随，本次跟随状态保持不变。"));
    }
    internal static bool CanFollow(bool pending,int windows,bool visible,bool busy)=>pending&&windows==1&&visible&&!busy;
    void FollowIfReady()
    {
        if(General||!CanFollow(pendingFollow,Games.Items.Count,game?.Visible==true,following||demo||reading||showGuide||closing||op!=null||companion?.Engaged==true))return;
        StartClick(this,new());
    }
    void StartClick(object sender,RoutedEventArgs e)
    {
        if(General)return;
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
    async Task TickWow(GameWindow? g)
    {
        if(!following && !showGuide && !demo && Now-lastSearch>=5 && g?.Alive!=true){lastSearch=Now;ScanGames();}
        if(pendingFollow){FollowIfReady();g=game;}
        bool front=g?.Foreground==true;
        LiveState.Text=following?(front?(missing>0?Ui.T("等待数据条"):Ui.T("本地跟随中")):Ui.T("切回游戏后继续")):g?.Handle>0?Ui.T("游戏已就绪"):Ui.T("等待游戏窗口");
        Signal.Fill=(Brush)FindResource(front&&following?"Mint":"Gold");
        ShowHud();
        if(!following||!front||demo){
            if(following)nav.Pause();
            if(!reading)DropCapture();
            if(following && g!=null && !g.Alive && !reading && Now-lastSearch>=5){
                lastSearch=Now;
                StartClick(this,new RoutedEventArgs());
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
        ResetStaleFeed();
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
    }
    void ResetStaleFeed()
    {
        if(missing<2 && (lastGood==0||Now-lastGood<=35))return;
        // Discard stale game state on return, not the live voice conversation.
        nav.Reset();pages.Reset();companion?.ResetGame(stopConversation:false);
    }
    async void RankClick(object sender,RoutedEventArgs e)=>await RequestPlan(false,false);
    async Task RequestPlan(bool vision,bool automatic)
    {
        if(General||op!=null)return;
        if(model is not Model selected || !Connected){hudNote=Ui.T("请在设置中连接模型。");Say(hudNote,true);return;}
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
                image=FrameData.Jpeg(GameImage(frame));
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
            requests++;UpdateUI();if(!automatic)hidden=false;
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
    void VoiceClick(object sender,RoutedEventArgs e){SaveOptions();if(Voice.IsChecked==true)Speak(Ui.T("星径，升级向导已就绪。"),preview:true);else rack.Stop();}
    void InstallClick(object sender,RoutedEventArgs e){
        try{Integration.Install(this);}catch(Exception ex){Say(Error(ex),true);}
    }
}
