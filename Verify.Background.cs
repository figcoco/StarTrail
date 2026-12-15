using System.Windows;
using System.Windows.Interop;

namespace StarTrail;

public partial class CompanionPanel
{
    // A one-turn local command exercises the real voice reply path without opening the mic.
    internal Task VerifyLocalTurn()=>Submit("你记得什么",1);
}

public partial class MainWindow
{
    internal async Task VerifyBackground(Action<bool,string> check)
    {
        if(!verification)throw new InvalidOperationException();
        var target=new Window{ShowActivated=false,ShowInTaskbar=false,WindowState=WindowState.Minimized};
        var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var voice=new VoiceRack(async (_,_,_,started,ct)=>{
            started(TimeSpan.FromSeconds(10));
            await finish.Task.WaitAsync(TimeSpan.FromSeconds(5),ct);
        });
        var speaker=voice.Builtin.FirstOrDefault();
        if(voice.Active==null)voice.Builtin.Add(new("fixture","Windows"));
        try{
            target.Show();
            var g=new GameWindow(new WindowInteropHelper(target).Handle,Environment.ProcessId,"WoW fixture");
            Games.ItemsSource=new[]{g};Games.SelectedIndex=0;
            companion!.Finish();
            companion=new CompanionPanel(this,voice);
            companion.Attach("test-background",new MemoryBook("background",Path.GetFullPath("obj/fixture-"+Guid.NewGuid())));
            following=showGuide=true;
            check(!IsActive&&!InGame&&!g.Visible,"minimized game and inactive StarTrail fixture");
            var reply=companion.VerifyLocalTurn();
            companion.Poll();
            await TickWow(g);
            check(hud.IsVisible&&hud.Topmost&&voice.Busy&&companion.VoiceActive,
                $"background guide and speech persist: hud={hud.IsVisible}, playing={voice.Busy}, turn={companion.VoiceActive}");
            check(scans==0&&capture==null&&!CanObserve(g)&&!CanImprovise,"no background capture, state reads or new banter");
            check(following,"minimizing a live game is not the same as closing it");
            lastGood=Now-60;
            ResetStaleFeed();
            check(voice.Busy&&companion.VoiceActive,"stale observation after a minute away does not stop the voice turn");
            bool handled=false;
            Message(0,0x312,2,0,ref handled);
            check(handled&&!hud.IsVisible&&!voice.Busy&&!companion.Engaged&&following,"manual hide stops voice but keeps tracking");
            finish.SetResult();
            await reply;
            Message(0,0x312,2,0,ref handled);
            companion.Hotkey();
            check(hud.IsVisible&&!companion.Engaged,"showing a resident HUD and pressing the mic shortcut outside the game do not open the mic");
            StayResident.IsChecked=false;
            ResidentClick(this,new());
            check(!Resident&&!hud.IsVisible,"foreground-only opt-out still hides a locked HUD");
            StayResident.IsChecked=true;
            if(speaker!=null){
                var sample=await VoiceRack.WindowsAudio(speaker,"等一下，能听到我说话吗",default);
                companion.Finish();
                var end=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var speaking=new VoiceRack(async (_,_,_,start,ct)=>{
                    start(TimeSpan.FromSeconds(10));await end.Task.WaitAsync(TimeSpan.FromSeconds(15),ct);
                });
                companion=new CompanionPanel(this,speaking);
                companion.Attach("barge",new MemoryBook("barge",Path.GetFullPath("obj/fixture-"+Guid.NewGuid())));
                await companion.VerifyInterrupt(check,sample,()=>end.TrySetResult());
            }
            target.Close();
            ShowHud();
            check(!Resident&&!hud.IsVisible,"closing the game ends residency");
        }finally{
            finish.TrySetResult();
            companion?.Finish();hud.Close();target.Close();Close();
        }
    }
}
