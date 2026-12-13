using System.Speech.Recognition;
using System.Windows.Threading;
using NAudio.Wave;

namespace StarTrail;

// Dictation is created on demand. Single utterance only, no global Windows recognizer.
sealed class LocalEar
{
    readonly Dispatcher dispatcher=Dispatcher.CurrentDispatcher;
    SpeechRecognitionEngine? engine;
    readonly MandarinAsr? neural;
    CancellationTokenSource? decoding;
    public bool Installed=>neural!=null;
    public bool Enhanced {get;set;}
    public int InputGain {get;set;}=100;
    public bool AutoLevel {get;set;}=true;
    public string EngineName=>Enhanced&&Installed?"SenseVoice":"Windows";
    public LocalEar(string? modelPath=null)
    {
        string path=modelPath??MandarinAsr.Bundled;
        if(MandarinAsr.Present(path))neural=new(path);
        Enhanced=Installed;
    }
    long deadline;
    WaveInEvent? input;
    MicBuffer? liveBuffer;
    MemoryStream? voice;
    Action? finish;
    public Action<int>? LevelChanged;
    public Action? Decoding;
    public bool EmptyUtterance {get;private set;}
    public bool Capturing=>input!=null;
    public bool Listening=>engine!=null||decoding!=null||Capturing;
    public int Peak { get; private set; }
    internal static RecognizerInfo? MandarinRecognizer=>SpeechRecognitionEngine.InstalledRecognizers()
        .FirstOrDefault(r=>r.Culture.Name.Equals("zh-CN",StringComparison.OrdinalIgnoreCase));
    public static SpeechRecognitionEngine Create()
    {
        var info=MandarinRecognizer;
        if(info==null)throw new Notice(Ui.T("缺少 Windows 简体中文语音识别，请安装语言选项里的「语音」或使用文字。"));
        var e=new SpeechRecognitionEngine(info);
        try{
            e.InitialSilenceTimeout=TimeSpan.FromSeconds(7);
            e.BabbleTimeout=TimeSpan.FromSeconds(6);
            e.EndSilenceTimeout=TimeSpan.FromMilliseconds(730);
            e.EndSilenceTimeoutAmbiguous=TimeSpan.FromMilliseconds(1100);
            e.LoadGrammar(new DictationGrammar());
            var words=new[]{
                "你好","你好星径","能听到我说话吗","能听见我说话吗","可以听见我吗","听得到吗","能听到吗",
                "我现在多少级了","现在多少级","我多少级了","我现在在哪","下一步去哪","下一步去哪里","下一步做什么",
                "接下来去哪里升级比较快","去哪升级","我该做哪个任务","我现在有什么任务","附近有哪些任务",
                "你记得什么","查看记忆","记住当前进度","上次玩到哪了","我上次玩到哪了","今天我们去哪里升级"
            };
            try{
                var common=new GrammarBuilder{Culture=info.Culture};
                common.Append(new Choices(words.Concat(words.Select(w=>"星径"+w)).Append("星径").ToArray()));
                e.LoadGrammar(new Grammar(common){Name="星径常用语"});
            }catch(ArgumentException){} // Retain dictation if an older speech pack rejects a phrase.
            return e;
        }catch{e.Dispose();throw;}
    }
    internal static string Normalize(string input)
    {
        var text=Dialogue.Clean(input);
        // Only the app name in direct address, not similar words in the middle of a sentence.
        text=Regex.Replace(text,@"^(你好[，, ]*)?星(?:镜|境|警|竞|静|景|经)(?=$|[，,？。！! ]|我|你|帮|请|现在|能|记住|下一步|今天)","$1星径");
        // Restrict homophone correction to explicit leveling questions, not ordinary small talk.
        return Regex.Replace(text,@"(去哪[儿里]|在哪[儿里]|怎么|如何|快速|组队|打怪|做任务|双人|单人)\s*(?:生机|升机|声机|上级)(?=[呢啊呀好快吗？。，！?!, ]|$)","$1升级");
    }
    public void Listen(Action<string?,string?> complete,bool followUp=false,Stream? synthetic=null,string device="",bool keepWaiting=false)
    {
        Stop();Peak=0;EmptyUtterance=false;
        if(synthetic!=null){Recognize(synthetic,followUp,complete);return;}
        if(InputGain<=0)throw new Notice(Ui.T("麦克风已静音，请调高麦克风增益。"));
        try{
            var mic=input=new WaveInEvent{DeviceNumber=MicDevice.Resolve(device),WaveFormat=new WaveFormat(16000,16,1),
                BufferMilliseconds=50,NumberOfBuffers=4};
            var samples=liveBuffer=new MicBuffer(keepWaiting);
            finish=()=>{
                if(input!=mic)return;
                ReleaseMic();
                if(samples.Problem is {} problem){complete(null,problem);return;}
                try{
                    voice=samples.Wave(AutoLevel);
                    Decoding?.Invoke();
                    Recognize(voice,followUp,complete);
                }catch(Exception ex){Stop();complete(null,ex is Notice?ex.Message:Ui.T("听写失败，请检查中文语音组件。"));}
            };
            mic.DataAvailable+=(_,e)=>{
                var pcm=e.Buffer.AsSpan(0,e.BytesRecorded).ToArray();
                dispatcher.BeginInvoke(()=>{
                    if(input!=mic)return;
                    samples.Push(pcm,InputGain);
                    // Only healthy, idle callbacks renew the watchdog. A stalled device still times out.
                    if(keepWaiting&&pcm.Length>0&&!samples.Started)deadline=Environment.TickCount64+16000;
                    Peak=samples.Highest;
                    LevelChanged?.Invoke(samples.Level);
                    if(samples.Finished)finish?.Invoke();
                });
            };
            mic.RecordingStopped+=(_,e)=>dispatcher.BeginInvoke(()=>{
                if(input!=mic)return;
                Stop();
                complete(null,Ui.T("输入中断，请检查麦克风连接并刷新设备。"));
            });
            deadline=Environment.TickCount64+16000;
            mic.StartRecording();
        }catch(Exception ex){
            Stop();
            throw new Notice(ex switch{
                Notice=>ex.Message,
                UnauthorizedAccessException=>Ui.T("麦克风权限已关闭，请允许桌面应用访问。"),
                NAudio.MmException mm=>Ui.T("麦克风启动失败（")+mm.Result+Ui.T("），请换输入设备并检查权限。"),
                _=>Ui.T("麦克风不可用，请检查权限和设备。")
            });
        }
    }
    public void Finish()=>finish?.Invoke();
    async Task RecognizeChinese(Stream audio,Action<string?,string?> complete)
    {
        using var request=decoding=new CancellationTokenSource();
        deadline=Environment.TickCount64+20000;
        string? text=null,warning=null;
        bool empty=false;
        try{
            var samples=MandarinAsr.Samples(audio);
            text=Normalize(await neural!.DecodeAsync(samples,request.Token));
            if(!Regex.IsMatch(text,@"[\p{L}\p{N}]")){warning=Ui.T("听到了声音，但没有识别出清楚的语句，请再说一次。");text=null;empty=true;}
        }catch(OperationCanceledException){return;}
        catch(Exception ex){
            warning=ex is Notice?ex.Message:Ui.T("中文引擎加载失败，请确认已完整解压，或选用 Windows 听写。");
        }
        if(decoding!=request||request.IsCancellationRequested)return;
        decoding=null;
        voice?.Dispose();voice=null;
        EmptyUtterance=empty;
        complete(text,warning);
    }
    void Recognize(Stream audio,bool followUp,Action<string?,string?> complete)
    {
        if(Enhanced&&neural!=null){_=RecognizeChinese(audio,complete);return;}
        try{
            var e=engine=Create();
            e.RecognizeCompleted+=(_,result)=>{
                dispatcher.BeginInvoke(()=>{
                    if(engine!=e)return;
                    string? text=null,error=Ui.T("收到声音，但没认出文字。请靠近麦克风再说一遍。");
                    try{
                        if(result.Error!=null)error=Ui.T("听写引擎错误，检查简体中文语音组件。");
                        else if(!result.Cancelled&&result.Result is {} match){
                            text=Normalize(match.Text);
                            if(text!="")error=match.Confidence>=(followUp?.40f:.28f)?null:Ui.T("听到了，但把握不大。已放到输入框，核对后再发送。");
                        }
                    }catch{}
                    Stop();
                    EmptyUtterance=result.Error==null&&!result.Cancelled&&string.IsNullOrWhiteSpace(text);
                    complete(text,error);
                });
            };
            e.SetInputToWaveStream(audio);
            deadline=Environment.TickCount64+15500;
            e.RecognizeAsync(RecognizeMode.Single);
        }catch(Exception ex){
            Stop();
            throw new Notice(ex is Notice?ex.Message:Ui.T("语音识别引擎未就绪，请检查简体中文桌面语音组件。"));
        }
    }
    public bool Expired()=>Listening&&Environment.TickCount64>=deadline;
    void ReleaseMic()
    {
        liveBuffer?.Dispose();liveBuffer=null;
        var m=input;input=null;finish=null;
        if(m==null)return;
        try{m.StopRecording();}catch{}
        try{m.Dispose();}catch{}
    }
    public void Stop()
    {
        ReleaseMic();
        var pending=decoding;decoding=null;pending?.Cancel();
        var e=engine;engine=null;
        try{e?.RecognizeAsyncCancel();}catch{}
        try{e?.Dispose();}catch{}
        voice?.Dispose();voice=null;
    }
}
