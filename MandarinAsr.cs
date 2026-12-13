using NAudio.Wave;
using SherpaOnnx;
using System.Security.Cryptography;

namespace StarTrail;

// Standalone speech-to-text. No network path, and no microphone is held by the recognizer.
sealed class MandarinAsr
{
    const string Model="model.int8.onnx",Tokens="tokens.txt";
    const string ModelHash="C71F0CE00BEC95B07744E116345E33D8CBBE08CEF896382CF907BF4B51A2CD51";
    const string TokensHash="F449EB28DC567533D7FA59BE34E2ABCA8784F771850C78A47FB731A31429A1DC";
    internal static readonly string Bundled=Path.Combine(AppContext.BaseDirectory,"ASR");
    internal static bool Present(string path)=>File.Exists(Path.Combine(path,Model))&&File.Exists(Path.Combine(path,Tokens));
    readonly object gate=new();
    readonly string path;
    readonly System.Threading.Timer release;
    long touched;
    OfflineRecognizer? recognizer;
    public MandarinAsr(string folder)
    {
        path=Path.GetFullPath(folder);
        release=new System.Threading.Timer(_=>Expire(),null,Timeout.Infinite,Timeout.Infinite);
    }
    const int IdleMs=120000;
    void Expire()
    {
        lock(gate){
            if(Environment.TickCount64-touched<IdleMs)return;
            recognizer?.Dispose();recognizer=null;
        }
    }
    string CheckedFile(string file,string hash)
    {
        var full=Path.Combine(path,file);
        using var stream=File.OpenRead(full);
        if(Convert.ToHexString(SHA256.HashData(stream))!=hash)throw new Notice(Ui.T("中文识别包校验失败，请重新解压完整包的 ASR 文件夹。"));
        return full;
    }
    OfflineRecognizer Load()
    {
        var config=new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate=16000;
        config.FeatConfig.FeatureDim=80;
        config.ModelConfig.SenseVoice.Model=CheckedFile(Model,ModelHash);
        config.ModelConfig.SenseVoice.Language="zh";
        config.ModelConfig.SenseVoice.UseInverseTextNormalization=0;
        config.ModelConfig.Tokens=CheckedFile(Tokens,TokensHash);
        config.ModelConfig.NumThreads=2;
        config.ModelConfig.Provider="cpu";
        config.ModelConfig.Debug=0;
        config.DecodingMethod="greedy_search";
        return new OfflineRecognizer(config);
    }
    public static float[] Samples(Stream wave)
    {
        using var reader=new WaveFileReader(wave);
        if(reader.WaveFormat.Channels!=1||reader.WaveFormat.SampleRate!=16000||reader.SampleCount>16000*16)
            throw new Notice(Ui.T("听写需要 16 kHz 单声道短音频。"));
        var samples=new float[(int)reader.SampleCount];
        var floats=reader.ToSampleProvider();
        int offset=0,read;
        while(offset<samples.Length&&(read=floats.Read(samples,offset,samples.Length-offset))>0)offset+=read;
        return samples;
    }
    public Task<string> DecodeAsync(float[] samples,CancellationToken token)=>Task.Run(()=>{
        lock(gate){
            token.ThrowIfCancellationRequested();
            recognizer??=Load();
            try{
                token.ThrowIfCancellationRequested();
                using var stream=recognizer.CreateStream();
                stream.AcceptWaveform(16000,samples);
                recognizer.Decode(stream);
                token.ThrowIfCancellationRequested();
                return Dialogue.Clean(Regex.Replace(stream.Result.Text,@"<\|[^|]*\|>",""));
            }finally{
                touched=Environment.TickCount64;
                release.Change(IdleMs,Timeout.Infinite);
                Array.Clear(samples);
            }
        }
    },token);
}
