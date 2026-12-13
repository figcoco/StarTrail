using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Net;

namespace StarTrail;

record ReleasePackage(Version Version,string FileName,string Url,long Bytes,string Sha256,bool Portable);

// Never run an updater script from the network. A fixed public repository, a precise
// edition match, a required SHA-256 and a fresh sibling directory keep the old app intact.
static class Releases
{
    public const string Home="https://github.com/figcoco/StarTrail";
    const string Latest="https://api.github.com/repos/figcoco/StarTrail/releases/latest";
#if STARTRAIL_PORTABLE
    public static bool Portable=>true;
#else
    public static bool Portable=>false;
#endif
    public static Version Current=>new(typeof(Releases).Assembly.GetName().Version!.ToString(3));
    public static string Edition=>Portable?Ui.T("完整便携版"):Ui.T("轻量版");
    public static string Name(Version v,bool portable)=>$"StarTrail-{v}"+(portable?"-Portable":"")+"-win-x64.zip";
    public static ReleasePackage? Parse(JsonElement release,Version current,bool portable)
    {
        if(release.GetProperty("draft").GetBoolean()||release.GetProperty("prerelease").GetBoolean())return null;
        string tag=release.Str("tag_name");
        if(!Regex.IsMatch(tag,@"^v\d+\.\d+\.\d+$")||!Version.TryParse(tag[1..],out var version)||version<=current)return null;
        string name=Name(version,portable);
        var asset=release.GetProperty("assets").EnumerateArray().SingleOrDefault(a=>a.Str("name")==name);
        string url=Home+"/releases/download/"+tag+"/"+name,digest=asset.Str("digest");
        if(asset.Str("browser_download_url")!=url||asset.Str("state")!="uploaded"||
           !Regex.IsMatch(digest,@"^sha256:[a-fA-F0-9]{64}$")||!asset.GetProperty("size").TryGetInt64(out long size)||size is <=0 or >1600000000)
            throw new Notice(Ui.T("新版缺少匹配的安装包或校验值，请查看发布页。"));
        return new(version,name,url,size,digest[7..],portable);
    }
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(30),MaxResponseContentBufferSize=2*1024*1024,
        DefaultRequestHeaders={{"User-Agent","StarTrail-Update/"+Current}}};
    internal static async Task<ReleasePackage?> Check(CancellationToken ct)
    {
        using var res=await Client.GetAsync(Latest,ct).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
        return Parse(JsonSerializer.Deserialize<JsonElement>(await res.Content.ReadAsByteArrayAsync(ct)),Current,Portable);
    }
    static async Task<HttpResponseMessage> Download(string url,CancellationToken ct)
    {
        var target=new Uri(url);
        for(int i=0;i<4;i++){
            if(target.Scheme!="https"||target.UserInfo!=""||!target.IsDefaultPort||
                !(target.Host=="github.com"||target.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException("Unexpected download host");
            var response=await Client.GetAsync(target,HttpCompletionOption.ResponseHeadersRead,ct);
            if(response.StatusCode==HttpStatusCode.OK)return response;
            using(response){
                if((int)response.StatusCode is <300 or >=400||response.Headers.Location==null)throw new HttpRequestException();
                target=new Uri(target,response.Headers.Location);
            }
        }
        throw new HttpRequestException();
    }
    internal static async Task VerifyCopy(Stream input,Stream output,ReleasePackage pkg,IProgress<int> progress,CancellationToken ct)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block=new byte[128*1024];int n,reported=-1;long total=0;
        while((n=await input.ReadAsync(block,ct))>0){
            total+=n;if(total>pkg.Bytes)throw new InvalidDataException("Asset too large");
            hash.AppendData(block,0,n);
            await output.WriteAsync(block.AsMemory(0,n),ct);
            int percent=(int)(total*95/pkg.Bytes);
            if(percent!=reported){reported=percent;progress.Report(percent);}
        }
        if(total!=pkg.Bytes||!Convert.ToHexString(hash.GetHashAndReset()).Equals(pkg.Sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid asset digest");
    }
    internal static void Extract(ZipArchive zip,string stage,ReleasePackage pkg,CancellationToken ct)
    {
        string prefix=Path.GetFileNameWithoutExtension(pkg.FileName)+"/";
        string root=Path.GetFullPath(stage)+Path.DirectorySeparatorChar;
        long total=0;
        if(zip.Entries.Count>4000)throw new InvalidDataException();
        foreach(var entry in zip.Entries){
            ct.ThrowIfCancellationRequested();
            string name=entry.FullName.Replace('\\','/');
            if(!name.StartsWith(prefix,StringComparison.Ordinal)||name.Contains(':')||
                name.Split('/').Any(x=>x==".."||x.EndsWith('.')||x.EndsWith(' ')))throw new InvalidDataException();
            if(name.EndsWith('/'))continue;
            string file=Path.GetFullPath(Path.Combine(root,name[prefix.Length..]));
            if(!file.StartsWith(root,StringComparison.OrdinalIgnoreCase)||entry.Length>2000000000||
                (total+=entry.Length)>3500000000L)throw new InvalidDataException();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            entry.ExtractToFile(file,false);
        }
        bool Has(string path)=>File.Exists(Path.Combine(root,path));
        if(!Has("StarTrail.exe")||!Has("StarTrailState/StarTrailState.toc")||!Has("silero_vad.onnx")||
           (pkg.Portable?(!Has("ASR/model.int8.onnx")||!Has("Kokoro/model.int8.onnx")||!Has("MeloTTS/model.onnx")):
             (!Has("sherpa-onnx-c-api.dll")||Has("ASR/model.int8.onnx"))))throw new InvalidDataException("Wrong edition");
    }
    internal static void CheckVersion(string stage,ReleasePackage pkg)
    {
        var info=FileVersionInfo.GetVersionInfo(Path.Combine(stage,"StarTrail.exe"));
        if(new Version(info.FileMajorPart,info.FileMinorPart,info.FileBuildPart)!=pkg.Version)throw new InvalidDataException("Unexpected product version");
    }
    internal static async Task<string> Install(ReleasePackage pkg,IProgress<int> progress,CancellationToken ct)
    {
        if(pkg.Portable!=Portable||pkg.Version<=Current||pkg.FileName!=Name(pkg.Version,Portable))throw new InvalidOperationException();
        string parent=Directory.GetParent(Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory))?.FullName??Data.Folder;
        string id=Guid.NewGuid().ToString("N");
        string temp=Path.Combine(parent,".startrail-"+id);
        string dest=Path.Combine(parent,Path.GetFileNameWithoutExtension(pkg.FileName));
        if(Directory.Exists(dest)||File.Exists(dest))dest+="-"+id[..6];
        Directory.CreateDirectory(temp);
        try{
            string path=Path.Combine(temp,"package.zip");
            using(var response=await Download(pkg.Url,ct))
            await using(var input=await response.Content.ReadAsStreamAsync(ct))
            await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                await VerifyCopy(input,output,pkg,progress,ct);
            string stage=Path.Combine(temp,"app");
            using(var archive=ZipFile.OpenRead(path))Extract(archive,stage,pkg,ct);
            CheckVersion(stage,pkg);
            ct.ThrowIfCancellationRequested();
            Directory.Move(stage,dest);
            progress.Report(100);
            return Path.Combine(dest,"StarTrail.exe");
        }finally{try{Directory.Delete(temp,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
