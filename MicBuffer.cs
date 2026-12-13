using NAudio.Wave;
using SherpaOnnx;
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

// 16 kHz mono, 50 ms per block. Keep at most one short turn in memory.
sealed class MicBuffer:IDisposable
{
    const int Rate=16000;
    const string ExpectedVadHash="9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6";
    readonly VoiceActivityDetector? vad;
    bool heard,endpoint;
    int firstVoice;
    public bool SpeechGate=>vad!=null;
    readonly bool keepWaiting;
    public MicBuffer(bool keepWaiting=false)
    {
        this.keepWaiting=keepWaiting;
        string file=Path.Combine(AppContext.BaseDirectory,"silero_vad.onnx");
        if(!File.Exists(file))return;
        try{
            using var f=File.OpenRead(file);
            if(Convert.ToHexString(SHA256.HashData(f))!=ExpectedVadHash)return;
            var cfg=new VadModelConfig{SampleRate=Rate,NumThreads=1,Provider="cpu",Debug=0};
            cfg.SileroVad.Model=file;
            cfg.SileroVad.WindowSize=512;
            cfg.SileroVad.Threshold=.43f;
            cfg.SileroVad.MinSpeechDuration=.12f;
            cfg.SileroVad.MinSilenceDuration=1.1f;
            cfg.SileroVad.MaxSpeechDuration=15;
            vad=new VoiceActivityDetector(cfg,18);
        }catch(Exception ex)when(ex is DllNotFoundException or EntryPointNotFoundException or IOException or BadImageFormatException){}
    }
    public void Dispose()=>vad?.Dispose();
    readonly float[] frame=new float[Rate/20];
    readonly short[] samples=new short[Rate*15];
    int count,active,quiet,peak;
    double noise=25;
    public int Level {get;private set;}
    public int Highest {get;private set;}
    public bool Started=>SpeechGate?heard:active>=Rate/8;
    public bool Finished=>count>=samples.Length||(!Started&&!keepWaiting&&count>=Rate*7)||(Started&&(SpeechGate?endpoint:quiet>=Rate*11/10));
    public string? Problem=>count==0?Ui.T("没有收到音频数据，请换一个输入设备。"):
        peak<=4?Ui.T("麦克风没有信号，请检查硬件静音键或切换设备。"):
        !Started?Ui.T("收到了背景音，但没检测到清晰人声。请靠近麦克风或切换设备。"):null;
    public void Push(ReadOnlySpan<byte> pcm,int inputGain=100)
    {
        // Roll only the idle pre-roll. Keep the VAD and noise estimate warm across wraps.
        if(keepWaiting&&!Started&&count>=Rate*2){
            const int preRoll=Rate*3/4;
            Array.Copy(samples,count-preRoll,samples,0,preRoll);
            count=preRoll;quiet=Math.Min(quiet,preRoll);peak=0;
            for(int i=0;i<count;i++)peak=Math.Max(peak,Math.Abs((int)samples[i]));
        }
        var source=MemoryMarshal.Cast<byte,short>(pcm);
        int size=Math.Min(samples.Length-count,source.Length);
        if(size<=0)return;
        inputGain=Math.Clamp(inputGain,0,300);
        var adjusted=samples.AsSpan(count,size);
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
            for(int i=0;i<size;i++)wave[i]=adjusted[i]/32768f;
            vad.AcceptWaveform(wave);
            endpoint=!vad.IsEmpty();
            if(!heard&&(endpoint||vad.IsSpeechDetected())){
                heard=true;
                firstVoice=Math.Max(0,count-Rate*3/4);
            }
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
        int end=SpeechGate?(endpoint?Math.Max(firstVoice,count-Rate/2):count):Math.Min(count,count-quiet+Rate/2);
        int length=end-firstVoice;
        double gain=autoLevel?Math.Clamp(20000d/Math.Max(peak,1),1,12):1;
        using(var w=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(buf),new WaveFormat(Rate,16,1))){
            for(int i=firstVoice;i<end;i++)samples[i]=(short)Math.Clamp(samples[i]*gain,-32768,32767);
            w.WriteSamples(samples,firstVoice,length);
        }
        buf.Position=0;
        return buf;
    }
}
