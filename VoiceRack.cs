using NAudio.Vorbis;
using NAudio.Wave;
using System.Diagnostics;
using System.Net.Http.Json;
using WinSpeech=Windows.Media.SpeechSynthesis.SpeechSynthesizer;

namespace StarTrail;

record Timbre(string Name,string Type,string Path="",string Prompt="",string Language="zh",int Port=9880)
{
    public override string ToString()=>Type==Doubao.Type?Doubao.Label(this):Type+"  /  "+(Type is "MeloTTS" or "Kokoro"?Ui.T(Name):Name);
}
// Reference an installed speaker, not the voice pack's prompt, service configuration or keys.
// Engine + path is the speaker ID for packaged/cloud voices and the registration key for external packs.
record PersonaVoice(string Type,string Path,string Name)
{
    internal static PersonaVoice From(Timbre voice)=>new(voice.Type,voice.Path,voice.Name);
    internal bool Matches(Timbre voice)=>Type==voice.Type&&Path==voice.Path;
}
record VoiceSettings(Timbre? Selected=null,string Piper="",List<Timbre>? Extras=null,Dictionary<string,string>? Clips=null,
    bool ReadChat=true,bool Proactive=true,bool Shortcut=true,string InputName="",
    bool Continue=true,bool Improvise=true,bool PreferWindows=false,bool AllowState=true,bool AllowImage=true,bool CloudChatOnly=false,
    bool MeloDefaultApplied=false,bool AllowDatabase=true,
    int InputGain=100,int PlaybackVolume=100,bool AutoLevel=true,int RoundLimit=6,bool Unlimited=false,bool AllowWeb=true,bool AutoStopListening=true,
    PauseMode Pace=PauseMode.Natural)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Turns=>!Continue?1:Unlimited?int.MaxValue:Math.Clamp(RoundLimit,1,999);
    public bool KeepWaiting(int turns)=>turns>0&&Continue&&!AutoStopListening;
    public static int Remaining(int turns)=>turns==int.MaxValue?turns:Math.Max(0,turns-1);
}

// Scale this app's samples only. WaveOut device volume could affect other applications.
sealed class AppVolume(ISampleProvider source,Func<int> readVolume):ISampleProvider
{
    internal const int MaxPercent=300;
    public WaveFormat WaveFormat=>source.WaveFormat;
    public int Read(float[] buffer,int offset,int count)
    {
        int n=source.Read(buffer,offset,count);
        float scale=Math.Clamp(readVolume(),0,MaxPercent)/100f;
        if(scale==1)return n;
        if(scale<1){
            for(int i=offset;i<offset+n;i++)buffer[i]*=scale;
            return n;
        }
        // Linear boost for quiet speech. Bend peaks smoothly toward full scale
        // instead of hard-clipping loud syllables during conversion to 16-bit PCM.
        const float knee=.85f;
        float bend=(scale-1)/((1-knee)*(scale-knee));
        for(int i=offset;i<offset+n;i++){
            float sample=buffer[i]*scale;
            float excess=MathF.Abs(sample)-knee;
            if(excess>0)sample=MathF.CopySign(MathF.Min(1f,knee+excess/(1+bend*excess)),sample);
            buffer[i]=sample;
        }
        return n;
    }
}

sealed class VoiceRack
{
    const string FileName="voices.dat";
    const int MaxBytes=12*1024*1024;
    static readonly HttpClient Loopback=new(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(22),MaxResponseContentBufferSize=MaxBytes};
    volatile VoiceSettings settings=new();
    public VoiceSettings Settings {get=>settings;private set=>settings=value;}
    internal bool Muted=>Settings.PlaybackVolume<=0;
    internal void SetLevels(int input,int output,bool autoLevel)=>Settings=Settings with{
        InputGain=Math.Clamp(input,0,300),PlaybackVolume=Math.Clamp(output,0,AppVolume.MaxPercent),AutoLevel=autoLevel};
    public string? Warning {get;private set;}
    public bool Busy=>playing!=null;
    public readonly List<Timbre> Builtin=[];
    readonly Timbre[] offline=LocalTts.Packs.Where(pack=>pack.Installed).SelectMany(pack=>pack.Presets).ToArray();
    readonly bool testMode;
    internal delegate Task Renderer(Timbre voice,string engine,string text,Action<TimeSpan> started,CancellationToken ct);
    readonly Renderer? render;
    internal VoiceRack(Renderer renderer):this(true){render=renderer;}
    public IEnumerable<Timbre> Choices=>offline.Concat(!testMode&&Doubao.Configured?Doubao.All:[])
        .Concat(Builtin).Concat(Settings.Extras??[]);
    Timbre? Default=>offline.FirstOrDefault()??Builtin.FirstOrDefault();
    public Timbre? Active=>Settings.Selected??Default;
    CancellationTokenSource? playing;
    public VoiceRack(bool test)
    {
        testMode=test;
        try{
            foreach(var voice in WinSpeech.AllVoices.Where(v=>v.Language.StartsWith("zh",StringComparison.OrdinalIgnoreCase)).OrderByDescending(v=>v.Language=="zh-CN"))
                Builtin.Add(new(voice.DisplayName.Replace("Microsoft ",""),"Windows",voice.Id));
        }catch{}
        if(test)return;
        try{Settings=Data.Read<VoiceSettings>(FileName,true)??new();}
        catch{
            Settings=new(AllowImage:false,AllowState:false,AllowWeb:false,AllowDatabase:false,Shortcut:false,Continue:false,Improvise:false);
            Warning=Ui.T("语音设置读取失败，已暂停对话工具和连续收音。");
        }
        Settings=WithDefault(Settings,offline.Contains(LocalTts.Melo.Presets[0]));
        if(Settings.Selected!=null&&!Choices.Contains(Settings.Selected))Settings=Settings with {Selected=null};
    }
    // Switch existing installs once. Subsequent manual choices survive restart, including cloud voices.
    internal static VoiceSettings WithDefault(VoiceSettings settings,bool hasMelo)=>
        hasMelo&&!settings.MeloDefaultApplied?settings with{Selected=null,MeloDefaultApplied=true}:settings;
    internal Timbre? Resolve(PersonaVoice? voice)=>voice==null?Active:Choices.FirstOrDefault(voice.Matches);
    Timbre? ForPlayback(Timbre? resolved,bool localOnly,bool eventOrRoute)
    {
        // A missing explicit voice must never silently opt the persona into a paid global voice.
        if(resolved==null||resolved.Type==Doubao.Type&&(localOnly||Settings.CloudChatOnly&&eventOrRoute))return Default;
        return resolved;
    }
    internal void PrepareReply(PersonaVoice? voice=null,bool cue=false)
    {
        if(testMode||Muted||!Settings.ReadChat)return;
        LocalTts.For(ForPlayback(Resolve(voice),false,cue))?.Prepare();
    }
    public void Change(VoiceSettings settings){if(!testMode)Data.Save(FileName,settings,true);Settings=settings;}
    public void Stop(){var previous=playing;playing=null;previous?.Cancel();}
    public static string Local(string value,params string[] extensions)
    {
        if(!Path.IsPathFullyQualified(value)||value.StartsWith('\\')||value.StartsWith('/')||
           !extensions.Contains(Path.GetExtension(value),StringComparer.OrdinalIgnoreCase)||!File.Exists(value))
            throw new Notice(Ui.T("请选择本机存在的 ")+string.Join(" / ",extensions)+Ui.T(" 文件。"));
        return Path.GetFullPath(value);
    }
    public static WaveStream OpenClip(string path)
    {
        path=Local(path,".wav",".ogg",".mp3");
        if(new FileInfo(path).Length>MaxBytes)throw new Notice(Ui.T("提示音请选择 12 MB 以内的短音频。"));
        WaveStream clip=Path.GetExtension(path).ToLowerInvariant() switch{
            ".ogg"=>new VorbisWaveReader(path),
            ".mp3"=>new Mp3FileReaderBase(path,format=>new AcmMp3FrameDecompressor(format)),
            _=>new WaveFileReader(path)};
        if(clip.TotalTime.TotalSeconds is <=0 or >30){clip.Dispose();throw new Notice(Ui.T("提示音请控制在 30 秒内。"));}
        return clip;
    }
    public static Dictionary<string,string> ReadFolder(string folder)
    {
        var aliases=new Dictionary<string,string[]>{
            ["level"]=["levelup","ding","升级"],["revive"]=["resurrect","复活"],
            ["quest"]=["questcomplete","任务完成","任务可交"],["party"]=["group","组队"],
            ["zone"]=["area","换区"],["break"]=["rest","休息","休息提醒"]
        };
        var clips=new Dictionary<string,string>();
        foreach(var (kind,names) in aliases){
            string? file=names.Prepend(kind).SelectMany(name=>new[]{".wav",".mp3",".ogg"}.Select(ext=>Path.Combine(folder,name+ext))).FirstOrDefault(File.Exists);
            if(file==null)continue;
            using var verify=OpenClip(file);
            clips[kind]=file;
        }
        if(clips.Count==0)throw new Notice(Ui.T("找不到匹配的文件名。请按事件手动选音频，或查看 Voices.md。"));
        return clips;
    }
    public static async Task<byte[]> WindowsAudio(Timbre voice,string text,CancellationToken ct)
    {
        using var synth=new WinSpeech();
        synth.Voice=WinSpeech.AllVoices.First(v=>v.Id==voice.Path);
        using var result=await synth.SynthesizeTextToStreamAsync(text).AsTask(ct);
        using var source=result.AsStreamForRead();
        using var buffer=new MemoryStream();
        await source.CopyToAsync(buffer,ct);
        return buffer.ToArray();
    }
    public static object SovitsPayload(Timbre v,string text)=>new{text,text_lang="zh",ref_audio_path=v.Path,
        prompt_lang=v.Language,prompt_text=v.Prompt,media_type="wav",streaming_mode=false};
    internal static async Task<byte[]> Sovits(Timbre v,string text,CancellationToken ct)
    {
        Local(v.Path,".wav",".mp3",".flac");
        if(v.Port is <1 or >65535)throw new Notice(Ui.T("请检查本机语音端口。"));
        using var result=await Loopback.PostAsJsonAsync($"http://127.0.0.1:{v.Port}/tts",SovitsPayload(v,text),ct);
        if(!result.IsSuccessStatusCode)throw new Notice(Ui.T("本机 GPT-SoVITS 合成失败，请检查参考音频和语言。"));
        return await result.Content.ReadAsByteArrayAsync(ct);
    }
    public static string PiperModel(string model)
    {
        var full=Local(model,".onnx");
        if(!File.Exists(full+".json"))throw new Notice(Ui.T("请把同名 .onnx.json 配置放在模型旁边。"));
        return full;
    }
    public static ProcessStartInfo PiperStart(string engine,string model,string output)
    {
        if(!Path.GetFileName(engine).Equals("piper.exe",StringComparison.OrdinalIgnoreCase))
            throw new Notice(Ui.T("请在音色管理中单独选择可信的 piper.exe。"));
        var start=new ProcessStartInfo(Local(engine,".exe")){UseShellExecute=false,CreateNoWindow=true,
            WorkingDirectory=Path.GetDirectoryName(engine)!,RedirectStandardInput=true,StandardInputEncoding=new UTF8Encoding(false)};
        foreach(var arg in new[]{"-m",PiperModel(model),"-f",output})start.ArgumentList.Add(arg);
        start.Environment["OMP_NUM_THREADS"]="2";
        return start;
    }
    static async Task<byte[]> Piper(string engine,Timbre v,string text,CancellationToken ct)
    {
        string wav=Path.Combine(Path.GetTempPath(),"startrail-"+Guid.NewGuid().ToString("N")+".wav");
        using var process=new Process{StartInfo=PiperStart(engine,v.Path,wav)};
        process.Start();
        try{
            using var cancel=ct.Register(()=>{try{if(!process.HasExited)process.Kill(true);}catch{}});
            await process.StandardInput.WriteLineAsync(text.AsMemory(),ct);
            process.StandardInput.Close();
            await process.WaitForExitAsync(CancellationToken.None);
            ct.ThrowIfCancellationRequested();
            if(process.ExitCode!=0||!File.Exists(wav)||new FileInfo(wav).Length>MaxBytes)throw new Notice(Ui.T("请检查 Piper 引擎、模型和配置是否匹配。"));
            return await File.ReadAllBytesAsync(wav,ct);
        }finally{
            try{if(!process.HasExited)process.Kill(true);}catch{}
            try{File.Delete(wav);}catch{}
        }
    }
    async Task Play(WaveStream source,Action<TimeSpan> started,CancellationToken ct,PlaybackReference? reference)
    {
        ct.ThrowIfCancellationRequested();
        using var output=new WaveOutEvent{DesiredLatency=90};
        var finished=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped+=(_,e)=>{if(e.Exception==null)finished.TrySetResult();else finished.TrySetException(e.Exception);};
        var audio=new AppVolume(source.ToSampleProvider(),()=>Settings.PlaybackVolume);
        output.Init((reference?.Watch(audio)??audio).ToWaveProvider16());
        ct.ThrowIfCancellationRequested();
        output.Play();
        try{started(source.TotalTime);await finished.Task.WaitAsync(ct);}finally{output.Stop();}
    }
    internal static async Task<byte[]> Audio(Timbre v,string engine,string text,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // One utterance, one complete WAV. Never split at commas or restart the output device mid-answer.
        if(LocalTts.For(v) is {} local)return local.Synthesize(v,text,ct);
        return v.Type switch{
            Doubao.Type=>await Doubao.Speak(v,text,ct),
            "Piper"=>await Piper(engine,v,text,ct),
            "GPT-SoVITS"=>await Sovits(v,text,ct),
            "Windows"=>await WindowsAudio(v,text,ct),
            _=>throw new Notice(Ui.T("请重新选择音色。"))
        };
    }
    async Task Synthesize(Timbre v,string engine,string text,Action<TimeSpan> started,CancellationToken ct,PlaybackReference? reference)
    {
        if(render!=null){await render(v,engine,text,started,ct);return;}
        var bytes=await Audio(v,engine,text,ct);
        using var buf=new MemoryStream(bytes,false);
        using var wave=new WaveFileReader(buf);
        await Play(wave,started,ct,reference);
    }
    // Single output bus for coaching, dialogue and cues. Never play two voices at once.
    public async Task<string?> Speak(string text,string? cue=null,bool localOnly=false,bool preview=false,bool route=false,
        Action<TimeSpan>? onStarted=null,PersonaVoice? voice=null,PlaybackReference? reference=null)
    {
        Stop();
        if(Muted)return preview?Ui.T("星径已静音，请调高播放音量。"):null;
        var resolved=Resolve(voice);
        if(preview&&cue==null&&resolved==null)return Ui.T("声线不可用，请重新选择。");
        using var session=playing=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct=session.Token;
        var selected=ForPlayback(resolved,localOnly,route||cue!=null);
        var engine=Settings.Piper;
        var clip=cue!=null?Settings.Clips?.GetValueOrDefault(cue):null;
        if(preview&&cue==null&&selected!=null&&LocalTts.For(selected)!=null){
            string path=Path.Combine(AppContext.BaseDirectory,"Samples",selected.Name.Split(' ')[0]+".wav");
            if(File.Exists(path))clip=path;
        }
        text=Dialogue.Clean(text);
        if(text.Length>360){
            int stop=text.LastIndexOfAny(['。','！','？','.','!','?'],359,300);
            text=stop>0?text[..(stop+1)]:Dialogue.Short(text,360);
        }
        string? error=null;
        // Signal the caller on its own UI context, not on the worker or an audio callback thread.
        var start=new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Started(TimeSpan duration)=>start.TrySetResult(duration);
        async Task Output(Func<Task> work)
        {
            var playback=Task.Run(work,ct);
            try{
                if(onStarted==null)return;
                await Task.WhenAny(start.Task,playback);
                if(start.Task.IsCompletedSuccessfully&&playing==session&&!ct.IsCancellationRequested)
                    onStarted(start.Task.Result);
            }finally{await playback;}
        }
        try{
            if(clip!=null){
                try{
                    await Output(async ()=>{using var stream=OpenClip(clip);await Play(stream,Started,ct,reference);});
                    return null;
                }catch(Exception)when(!ct.IsCancellationRequested&&!start.Task.IsCompleted){
                    if(preview)return Ui.T("提示音试听失败，请检查文件和输出设备。");
                    error=Ui.T("提示音读取失败，已切回合成语音。");
                }
            }
            ct.ThrowIfCancellationRequested();
            if(selected==null)return Ui.T("请在 Windows 添加中文语音或选择其他音色。");
            try{await Output(()=>Synthesize(selected,engine,text,Started,ct,reference));}
            // A preview tests one exact speaker. Never make another voice sound like a successful test.
            catch(Exception ex)when(!preview&&!ct.IsCancellationRequested&&!start.Task.IsCompleted&&selected.Type!="Windows"){
                var fallback=LocalTts.For(selected)!=null?Builtin.FirstOrDefault():Default;
                if(fallback==null)throw;
                error=(ex is Notice?ex.Message:selected.Type+Ui.T(" 未就绪。"))+Ui.T(" 本次使用 ")+fallback.Name+"。";
                await Output(()=>Synthesize(fallback,"",text,Started,ct,reference));
            }
            return error;
        }catch(Exception ex){
            if(ct.IsCancellationRequested)return preview?Ui.T("试听已取消。"):playing==session&&onStarted!=null?Ui.T("语音生成或播放超时。"):null;
            return ex is Notice?ex.Message:Ui.T("播放失败，请检查输出设备和语音包。");
        }finally{if(playing==session)playing=null;}
    }
}
