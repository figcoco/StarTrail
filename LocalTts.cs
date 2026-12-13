using System.Security.Cryptography;
using NAudio.Wave;
using SherpaOnnx;

namespace StarTrail;

// Share one lazy CPU session across packs: switching engines releases the previous model.
sealed class LocalTts
{
    const string Type="Kokoro",MeloType="MeloTTS";
    internal static readonly LocalTts Kokoro=new(Type,24000,[
        new("晚晴 · 女声",Type,"3"),new("小满 · 女声",Type,"7"),new("知夏 · 女声",Type,"12"),
        new("拾月 · 女声",Type,"24"),new("远山 · 男声",Type,"58"),new("阿川 · 男声",Type,"67")
    ],new(){
        ["model.int8.onnx"]="05D793700B0B507F760C183C0E39BDD6A97B43D32FDC7BF7B54A5179F1B11222",
        ["voices.bin"]="E64A5A581D8C2A350D848F51C3121657CD83AA07ED6109172177345874A7244C",
        ["tokens.txt"]="931AB2DF2400CD65D580A22402024C2347CED8AE9EA300E545144B1AACC48E14",
        ["lexicon-zh.txt"]="FEA060803DB3E59193987F1A3436F56917BDA09F3B3595B6588E46AE60CEBF93",
        ["lexicon-us-en.txt"]="7DAAAB53A181BE9885B853A8582BF1838186317E5DADACBCEF9C426D6FA0DA14",
        ["number-zh.fst"]="743F402181FCFEBF76CC2F0546B71FA26476E626FBE4E460FB7B4C3A7A8BD5BD",
        ["date-zh.fst"]="EB8AA079AE3CB81D8F4404992F39D61A0CB990947512B5B8D1E54D1F6980E718",
        ["phone-zh.fst"]="1AC2B6FA56B1442320C4DE7DB08353BAB8963A2B57F365EEBCDD3A2D3562F8D7"
    });
    // Prefer the faster FP32 CPU export; keep supporting a copied 1.5 INT8 pack.
    static readonly bool FullMelo=File.Exists(Path.Combine(AppContext.BaseDirectory,MeloType,"model.onnx"));
    static readonly string MeloFile=FullMelo?"model.onnx":"model.int8.onnx";
    internal static readonly LocalTts Melo=new(MeloType,44100,[new("晴音 · 女声",MeloType,"0")],new(){
        [MeloFile]=FullMelo?"BF30582EB1B012250A35B1A4A80E7DFBCF8485E7BB9DE0D95EFBBEEF0E4AD86D":
            "F085F5079E05F039B800AEB542F5253C26A303211B0C6465D0D9387977855A63",
        ["tokens.txt"]="D18664A7E12BD7EA1022DDAF951E534E136815016C5A809D6B64156BFFB4369D",
        ["lexicon.txt"]="7236884B02435AC5D10CF69B4BE40A61B45AA676B5300F0E412F185748FEE528",
        ["number.fst"]="743F402181FCFEBF76CC2F0546B71FA26476E626FBE4E460FB7B4C3A7A8BD5BD",
        ["date.fst"]="EB8AA079AE3CB81D8F4404992F39D61A0CB990947512B5B8D1E54D1F6980E718",
        ["phone.fst"]="1AC2B6FA56B1442320C4DE7DB08353BAB8963A2B57F365EEBCDD3A2D3562F8D7"
    });
    internal static readonly LocalTts[] Packs=[Melo,Kokoro];
    internal static LocalTts? For(Timbre? voice)=>voice==null?null:Packs.FirstOrDefault(pack=>pack.Presets.Contains(voice));
    internal readonly int Rate;
    internal readonly Timbre[] Presets;
    readonly Dictionary<string,string> parts;
    readonly string folder,engine;
    static readonly object gate=new();
    static OfflineTts? model;
    static LocalTts? current;
    static long lastUse;
    const int IdleMs=120000;
    static readonly System.Threading.Timer release=new(_=>{
        lock(gate){
            if(Environment.TickCount64-lastUse<IdleMs)return;
            model?.Dispose();model=null;current=null;
        }
    });
    LocalTts(string name,int rate,Timbre[] voices,Dictionary<string,string> files)
    {
        folder=Path.Combine(AppContext.BaseDirectory,name);
        engine=name;Rate=rate;Presets=voices;parts=files;
    }
    string Part(string name)=>Path.Combine(folder,name);
    internal bool Installed=>parts.Keys.All(name=>File.Exists(Part(name)));
    // The supplied lexicon defaults isolated 地 to de. Preserve the on-screen spelling.
    internal static string Spoken(string text)=>Regex.Replace(text,@"(营|基|领|墓|湿|高|林|荒|雪|圣|盆|谷|草|目的|所在)地","$1第")
        .Replace("地精","第精").Replace("地牢","第牢").Replace("地狱","第狱").Replace("地形","第形")
        .Replace("地区","第区").Replace("地图","第图").Replace("地点","第点").Replace("地标","第标");
    OfflineTts Load()
    {
        if(folder.Contains(','))throw new Notice(Ui.T("请将星径移到路径不含英文逗号的目录。"));
        foreach(var (name,hash) in parts){
            using var stream=File.OpenRead(Part(name));
            if(Convert.ToHexString(SHA256.HashData(stream))!=hash)throw new Notice(Ui.Pick($"本机音色包校验失败，请重新解压 {engine} 目录。",$"Voice files invalid. Extract {engine} again."));
        }
        var cfg=new OfflineTtsConfig();
        cfg.Model.Provider="cpu";
        cfg.Model.NumThreads=this==Melo&&FullMelo?Math.Clamp(Environment.ProcessorCount/6,2,4):2;
        cfg.Model.Debug=0;
        if(this==Melo){
            cfg.Model.Vits.Model=Part(MeloFile);
            cfg.Model.Vits.Tokens=Part("tokens.txt");
            cfg.Model.Vits.Lexicon=Part("lexicon.txt");
            cfg.RuleFsts=string.Join(",",Part("phone.fst"),Part("date.fst"),Part("number.fst"));
        }else{
            cfg.Model.Kokoro.Model=Part("model.int8.onnx");
            cfg.Model.Kokoro.Voices=Part("voices.bin");
            cfg.Model.Kokoro.Tokens=Part("tokens.txt");
            cfg.Model.Kokoro.Lexicon=Part("lexicon-us-en.txt")+","+Part("lexicon-zh.txt");
            cfg.RuleFsts=string.Join(",",Part("phone-zh.fst"),Part("date-zh.fst"),Part("number-zh.fst"));
        }
        cfg.MaxNumSentences=this==Melo?6:1;
        return new OfflineTts(cfg);
    }
    void Activate()
    {
        if(current==this)return;
        model?.Dispose();model=null;current=null;
        model=Load();current=this;
    }
    static void Touch()
    {
        lastUse=Environment.TickCount64;
        release.Change(IdleMs,Timeout.Infinite);
    }
    // Overlap cold start with the user's utterance / model request. Never queue behind another voice.
    internal void Prepare()
    {
        _=Task.Run(()=>{
            if(!Monitor.TryEnter(gate))return;
            try{Activate();Touch();}
            catch(Exception){ /* Synthesize retries and reports the failure through the normal audio path. */ }
            finally{Monitor.Exit(gate);}
        });
    }
    internal byte[] Synthesize(Timbre voice,string text,CancellationToken ct)
    {
        if(!Presets.Contains(voice))throw new Notice(Ui.T("请重新选择本机音色。"));
        lock(gate){
            ct.ThrowIfCancellationRequested();
            Activate();
            try{
                ct.ThrowIfCancellationRequested();
                var audio=model!.GenerateWithCallback(this==Kokoro?Spoken(text):text,1.0f,int.Parse(voice.Path),(_,_)=>ct.IsCancellationRequested?0:1);
                ct.ThrowIfCancellationRequested();
                var samples=audio.Samples;
                if(samples.Length<500||audio.SampleRate!=Rate)throw new Notice(Ui.Pick($"本机音色没有生成有效声音（{audio.SampleRate} Hz）。",$"Invalid audio ({audio.SampleRate} Hz)."));
                using var buffer=new MemoryStream();
                using(var writer=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(buffer),new WaveFormat(audio.SampleRate,16,1)))
                    writer.WriteSamples(samples,0,samples.Length);
                return buffer.ToArray();
            }finally{
                Touch();
            }
        }
    }
}
