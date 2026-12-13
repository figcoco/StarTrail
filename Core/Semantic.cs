using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.Security.Cryptography;

namespace StarTrail;

// One lazy CPU session shared by profiles. Cache vectors by digest, never plaintext.
// Only installed files verified against the release hashes may be loaded.
static class Semantic
{
    static readonly string root=Path.Combine(AppContext.BaseDirectory,"Embedding");
    static string Model=>Path.Combine(root,"model_quantized.onnx");
    static string Vocab=>Path.Combine(root,"vocab.txt");
    static readonly object gate=new();
    static readonly Dictionary<string,float[]> cache=[];
    static InferenceSession? session;
    static Dictionary<string,int>? words;
    static volatile bool failed;
    static readonly System.Threading.Timer idle=new(_=>{
        lock(gate){
            if(Environment.TickCount64-last<110000)return;
            session?.Dispose();session=null;words=null;cache.Clear();
        }
    });
    static long last;
    public static bool Installed=>!failed&&File.Exists(Model)&&File.Exists(Vocab);
    static void Check(string path,string hash)
    {
        using var file=File.OpenRead(path);
        if(Convert.ToHexString(SHA256.HashData(file))!=hash)throw new InvalidDataException();
    }
    static void Load()
    {
        if(session!=null)return;
        Check(Model,"15B717C382BCB518BA457B93EA6850EDE7F4F1CD8937454AA06972366CD19BCC");
        Check(Vocab,"45BBAC6B341C319ADC98A532532882E91A9CEFC0329AA57BAC9AE761C27B291C");
        var vocab=new Dictionary<string,int>(StringComparer.Ordinal);
        int i=0;
        foreach(var token in File.ReadLines(Vocab))vocab.TryAdd(token,i++);
        words=vocab;
        using var options=new SessionOptions{IntraOpNumThreads=1,InterOpNumThreads=1,
            ExecutionMode=ExecutionMode.ORT_SEQUENTIAL,EnableCpuMemArena=false};
        session=new InferenceSession(Model,options);
    }
    // BERT cased WordPiece, Chinese characters and punctuation split individually.
    static long[] Tokens(string text)
    {
        var ids=new List<long>(96){101};
        foreach(Match match in Regex.Matches(text,@"[\u3400-\u9fff\uf900-\ufaff]|[a-zA-Z0-9]+|[^\s]")){
            string word=match.Value;
            int checkpoint=ids.Count;
            for(int i=0;i<word.Length;){
                int end=Math.Min(word.Length,i+32),id=100;
                while(end>i&&!words!.TryGetValue((i==0?"":"##")+word[i..end],out id))end--;
                if(end==i){
                    ids.RemoveRange(checkpoint,ids.Count-checkpoint);ids.Add(100);break;
                }
                ids.Add(id);i=end;
                if(ids.Count>=95)break;
            }
            if(ids.Count>=95)break;
        }
        ids.Add(102);return ids.ToArray();
    }
    static float[] Encode(string text)
    {
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        if(cache.TryGetValue(key,out var vector))return vector;
        var ids=Tokens(text);
        var inputs=new List<NamedOnnxValue>();
        foreach(var name in session!.InputMetadata.Keys){
            long[] data=name switch{
                "input_ids"=>ids,"attention_mask"=>Enumerable.Repeat(1L,ids.Length).ToArray(),
                "token_type_ids"=>new long[ids.Length],_=>throw new InvalidDataException()};
            inputs.Add(NamedOnnxValue.CreateFromTensor(name,new DenseTensor<long>(data,new[]{1,ids.Length})));
        }
        using var result=session.Run(inputs);
        var hidden=result.First(r=>r.Name=="last_hidden_state").AsTensor<float>();
        vector=new float[hidden.Dimensions[2]];
        double norm=0;
        for(int i=0;i<vector.Length;i++){float v=hidden[0,0,i];vector[i]=v;norm+=v*v;}
        norm=Math.Sqrt(norm);
        if(norm==0||!double.IsFinite(norm))throw new InvalidDataException();
        for(int i=0;i<vector.Length;i++)vector[i]/=(float)norm;
        if(cache.Count>=256)cache.Remove(cache.Keys.First());
        cache[key]=vector;return vector;
    }
    internal static Dictionary<string,float> Score(string query,IEnumerable<string> candidates,CancellationToken ct)
    {
        var scores=new Dictionary<string,float>();
        if(!Installed)return scores;
        lock(gate){
            if(failed)return scores;
            try{
                ct.ThrowIfCancellationRequested();
                Load();
                var q=Encode(query);
                // Make forward progress across many chats while bounding cold inference per request.
                int fresh=0;
                foreach(string note in candidates.Distinct()){
                    ct.ThrowIfCancellationRequested();
                    string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(note)));
                    if(!cache.TryGetValue(key,out var vec)){
                        if(fresh>=12)continue;
                        vec=Encode(note);fresh++;
                    }
                    float score=0;
                    for(int j=0;j<q.Length;j++)score+=q[j]*vec[j];
                    scores[note]=score;
                }
            }catch(OperationCanceledException){throw;}
            catch{failed=true;scores.Clear();}
            finally{last=Environment.TickCount64;idle.Change(120000,Timeout.Infinite);}
        }
        return scores;
    }
}
