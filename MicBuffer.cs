using NAudio.Wave;
using SherpaOnnx;
using System.Numerics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;

namespace StarTrail;

record MicDevice(int Number,string Label)
{
    public override string ToString()=>Label;
    public static List<MicDevice> Available()
    {
        var list=new List<MicDevice>{new(-1,Ui.T("Windows 默认输入"))};
        try{
            for(int i=0;i<WaveInEvent.DeviceCount;i++)
                list.Add(new(i,WaveInEvent.GetCapabilities(i).ProductName));
        }catch{}
        return list;
    }
    public static int Resolve(string selected)
    {
        if(selected=="")return -1;
        return Available().FirstOrDefault(d=>d.Number>=0&&d.Label==selected)?.Number
               ??throw new Notice(Ui.T("所选麦克风已断开，请刷新或选择默认输入。"));
    }
}

enum PauseMode { Natural, Patient, Quick }

// Local timing hints, not an extra model call. SenseVoice often returns
// unpunctuated Mandarin; a filler or an unfinished clause buys thinking time.
static class TurnTiming
{
    internal const int VadMs=1100;
    internal static int WaitMs(PauseMode mode,string? draft=null)
    {
        if(mode==PauseMode.Patient)return 4000;
        if(mode==PauseMode.Quick)return VadMs;
        if(string.IsNullOrWhiteSpace(draft))return 2400;
        string text=Regex.Replace(draft,@"[\s\p{P}]+","");
        if(Regex.IsMatch(text,@"(嗯+|呃+|那个|就是|然后|还有|或者|如果|因为|所以|而且|但是|比如|比如说|我想|我想说|我想问|问一下|我觉得|你觉得|帮我|我现在|怎么|怎么说|让我想想|等我想想|等一下|那个什么|的话|能不能|可不可以|这个|那个任务)$"))
            return 3600;
        if(Regex.IsMatch(text,@"(吗|么|呢|吧|哪儿|哪里|多少级|怎么办|怎么走|怎么做|对不对|好不好|行不行|谢谢|再见|知道了|明白了)$")||
            draft.TrimEnd().EndsWith('？')||draft.TrimEnd().EndsWith('?'))return 1400;
        return text.Length<=4?3200:2400;
    }
}

// 16 kHz mono, 50 ms per block. Keep at most one short turn in memory.
sealed class MicBuffer:IDisposable
{
    const int Rate=16000;
    const string ExpectedVadHash="9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6";
    VoiceActivityDetector? vad;
    bool heard;
    readonly PauseMode pace;
    int pauseAt=-1,waitMs,onsetUntil;
    internal bool Paused=>pauseAt>=0;
    internal void SetDraft(string? draft)=>waitMs=TurnTiming.WaitMs(pace,draft);
    int firstVoice;
    public bool SpeechGate=>vad!=null;
    readonly bool keepWaiting;
    PlaybackReference? playback,tail;
    int idleStart,tailLeft;
    public bool Monitoring=>playback!=null;
    public void EndPlayback()
    {
        if(!Monitoring)return;
        tail=playback;tailLeft=Rate*3/4;
        playback=null;idleStart=count;
        // On a normal hand-off discard any rejected playback candidates. Keep the
        // same mic and pre-roll, but use normal sensitivity for the next quiet turn.
        if(!heard){
            vad?.Dispose();
            vad=CreateDetector(false);
            pauseAt=-1;
        }
    }
    public MicBuffer(bool keepWaiting=false,PlaybackReference? playback=null,PauseMode pace=PauseMode.Natural)
    {
        this.keepWaiting=keepWaiting;
        this.pace=pace;SetDraft(null);
        this.playback=playback;
        vad=CreateDetector(Monitoring);
    }
    static VoiceActivityDetector? CreateDetector(bool interrupt)
    {
        string file=Path.Combine(AppContext.BaseDirectory,"silero_vad.onnx");
        if(!File.Exists(file))return null;
        try{
            using var f=File.OpenRead(file);
            if(Convert.ToHexString(SHA256.HashData(f))!=ExpectedVadHash)return null;
            var cfg=new VadModelConfig{SampleRate=Rate,NumThreads=1,Provider="cpu",Debug=0};
            cfg.SileroVad.Model=file;
            cfg.SileroVad.WindowSize=512;
            cfg.SileroVad.Threshold=interrupt ? .58f : .43f;
            cfg.SileroVad.MinSpeechDuration=.12f;
            cfg.SileroVad.MinSilenceDuration=TurnTiming.VadMs/1000f;
            cfg.SileroVad.MaxSpeechDuration=15;
            return new VoiceActivityDetector(cfg,18);
        }catch(Exception ex)when(ex is DllNotFoundException or EntryPointNotFoundException or IOException or BadImageFormatException){return null;}
    }
    public void Dispose()=>vad?.Dispose();
    readonly float[] frame=new float[Rate/20];
    readonly short[] samples=new short[Rate*15];
    int count,active,quiet,peak;
    uint sustainedFrames,voicedFrames;
    double noise=25;
    public int Level {get;private set;}
    public int Highest {get;private set;}
    public bool Started=>SpeechGate?heard:active>=Rate/8;
    bool PauseExpired{
        get{
            if(!SpeechGate)return quiet>=waitMs*(Rate/1000);
            if(!Paused)return false;
            int due=pauseAt+(waitMs-TurnTiming.VadMs)*(Rate/1000);
            // Give a fresh syllable crossing the deadline time to reach VAD.
            // Constant noise can extend the wait by at most 250 ms.
            return count>=due&&(count>=onsetUntil||count>=due+Rate/4);
        }
    }
    public bool Finished=>count>=samples.Length||(!Started&&!keepWaiting&&!Monitoring&&count-idleStart>=Rate*7)||
        (Started&&PauseExpired);
    public string? Problem=>count==0?Ui.T("没有收到音频数据，请换一个输入设备。"):
        peak<=4?Ui.T("麦克风没有信号，请检查硬件静音键或切换设备。"):
        !Started?Ui.T("收到了背景音，但没检测到清晰人声。请靠近麦克风或切换设备。"):null;
    // A key down/up can dominate a 50 ms RMS reading. Require sound in at
    // least three 10 ms slices, above the noise floor and 10% of mean power.
    static bool Sustained(ReadOnlySpan<short> pcm,double power)
    {
        const int slice=Rate/100;
        double minimum=slice*Math.Max(200d*200,.1*power/pcm.Length);
        int present=0;
        for(int i=0;i+slice<=pcm.Length;i+=slice){
            double energy=0;
            foreach(int v in pcm.Slice(i,slice))energy+=(double)v*v;
            if(energy>=minimum&&++present==3)return true;
        }
        return false;
    }

    // Look for several cycles of a voiced sound (roughly 70–400 Hz). Use
    // symmetric normalization so a loud attack and quiet tail correlate poorly.
    static bool Voiced(ReadOnlySpan<short> pcm)
    {
        for(int lag=Rate/400;lag<=Rate/70;lag+=2){
            double dot=0,power=0;
            for(int i=lag;i<pcm.Length;i+=4){
                double a=pcm[i],b=pcm[i-lag];
                dot+=a*b;power+=a*a+b*b;
            }
            if(2*dot>.55*power)return true;
        }
        return false;
    }

    public void Push(ReadOnlySpan<byte> pcm,int inputGain=100)
    {
        // Roll only the idle pre-roll. Keep the VAD and noise estimate warm across wraps.
        if((keepWaiting||Monitoring)&&!Started&&count>=Rate*2){
            int preRoll=Monitoring?Rate:Rate*3/4;
            Array.Copy(samples,count-preRoll,samples,0,preRoll);
            count=preRoll;quiet=Math.Min(quiet,preRoll);peak=0;
            for(int i=0;i<count;i++)peak=Math.Max(peak,Math.Abs((int)samples[i]));
        }
        var source=MemoryMarshal.Cast<byte,short>(pcm);
        int size=Math.Min(samples.Length-count,source.Length);
        if(size<=0)return;
        inputGain=Math.Clamp(inputGain,0,300);
        var adjusted=samples.AsSpan(count,size);
        // Buffered speaker output and room reflections can outlive Play().
        if((playback??tail)?.IsEcho(pcm)==true)inputGain=0;
        if(tail!=null&&(tailLeft-=size)<=0)tail=null;
        double sum=0;
        for(int i=0;i<size;i++){
            int v=Math.Clamp(source[i]*inputGain/100,short.MinValue,short.MaxValue);
            adjusted[i]=(short)v;
            peak=Math.Max(peak,Math.Abs(v));
            sum+=(double)v*v;
        }
        count+=size;
        double rms=Math.Sqrt(sum/size);
        Level=(int)Math.Clamp(100+20*Math.Log10(Math.Max(rms,1)/32768d)*1.55,0,100);
        Highest=Math.Max(Level,Highest);
        if(vad!=null){
            var wave=size==frame.Length?frame:new float[size];
            // Filter only the interruption detector, not the recorded pre-roll.
            bool ignore=Monitoring&&(Level<30||!Sustained(adjusted,sum));
            if(ignore)Array.Clear(wave);
            else for(int i=0;i<size;i++)wave[i]=adjusted[i]/32768f;
            vad.AcceptWaveform(wave);
            bool endpoint=!vad.IsEmpty();
            if(endpoint)vad.Clear();
            if(Monitoring&&!heard){
                if(endpoint){
                    sustainedFrames=voicedFrames=0;
                    return;
                }
                // VAD stays active through pauses. Require six sustained frames
                // and three voiced frames in 600 ms.
                const uint mask=(1u<<12)-1;
                bool strong=!ignore&&Level>=40;
                bool voiced=strong&&Voiced(adjusted);
                sustainedFrames=((sustainedFrames<<1)|(strong?1u:0u))&mask;
                voicedFrames=((voicedFrames<<1)|(voiced?1u:0u))&mask;
                if(!strong||BitOperations.PopCount(sustainedFrames)<6||BitOperations.PopCount(voicedFrames)<3)return;
            }
            if(!heard&&(endpoint||vad.IsSpeechDetected())){
                heard=true;
                firstVoice=Math.Max(0,count-(Monitoring?Rate:Rate*3/4));
            }
            if(heard&&endpoint){pauseAt=count;onsetUntil=0;}
            else if(Paused&&vad.IsSpeechDetected()){
                // Join the two clauses. Keep some room on both sides of the
                // gap, including the onset the detector needed to confirm speech.
                int left=Math.Max(firstVoice,pauseAt-Rate*9/10),right=count-Rate*2/5;
                if(right>left){
                    Array.Copy(samples,right,samples,left,count-right);
                    count-=right-left;
                }
                pauseAt=-1;SetDraft(null);
            }
            else if(Paused&&Level>=28)onsetUntil=count+Rate/4;
            return;
        }
        if(rms>=Math.Max(65,noise*2.5)){
            active+=size;quiet=0;
        }else{
            quiet+=size;
            if(!Started&&quiet>Rate/4)active=0;
        }
        // Follow background slowly so the first syllable is not discarded.
        if(!Started||rms<noise*2)noise=Math.Clamp(.96*noise+.04*rms,12,650);
    }
    public MemoryStream Wave(bool autoLevel=true)
    {
        var buf=new MemoryStream();
        int end=SpeechGate?(Paused?Math.Max(firstVoice,pauseAt-Rate/2):count):Math.Min(count,count-quiet+Rate/2);
        int length=end-firstVoice;
        double gain=autoLevel?Math.Clamp(20000d/Math.Max(peak,1),1,12):1;
        using(var w=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(buf),new WaveFormat(Rate,16,1))){
            // An interim transcript must not apply gain to the live samples twice.
            var snapshot=samples.AsSpan(firstVoice,length).ToArray();
            for(int i=0;i<length;i++)snapshot[i]=(short)Math.Clamp(snapshot[i]*gain,-32768,32767);
            w.WriteSamples(snapshot,0,length);
        }
        buf.Position=0;
        return buf;
    }
}
