global using System.IO;
global using System.Net.Http;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Web;

namespace StarTrail;

sealed class Notice(string message) : Exception(message);

static class Data
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarTrail");
    public static T? Read<T>(string name, bool secret=false)
    {
        string path = Path.Combine(Folder, name);
        if (!File.Exists(path)) return default;
        byte[] data = File.ReadAllBytes(path);
        return JsonSerializer.Deserialize<T>(secret ? ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser) : data);
    }
    public static void Save<T>(string name, T data, bool secret=false)
    {
        Directory.CreateDirectory(Folder);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        string path = Path.Combine(Folder, name), tmp = path + ".tmp";
        File.WriteAllBytes(tmp, secret ? ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser) : bytes);
        File.Move(tmp,path,true);
    }
    public static string Str(this JsonElement j,string field) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty(field,out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : "";
    public static void Browse(string url) => Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    public static readonly HttpClient Http = new(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression=DecompressionMethods.All
    }) { Timeout=TimeSpan.FromSeconds(75), MaxResponseContentBufferSize=2*1024*1024 };
}

record Profile(string Id, string Subject="", string Email="", string Access="", string Refresh="",
    long Expires=0, string Scopes="");
record Accounts(string Host, int Index, List<Profile> Profiles);

// Public-client OAuth with PKCE. The only credentials used are granted to this installation.
sealed class Subscription
{
    internal const string Auth = "https://auth.openai.com";
    internal const string Resource = "https://api.openai.com/v1";
    const string Dynamic="dynamic_agent_client", Store="profiles.dat", Permission="chatgpt.tokens.use.direct";
    public Accounts Accounts {get;private set;}
    public Profile? Active => Accounts.Profiles.ElementAtOrDefault(Accounts.Index);
    public bool Connected => Active?.Access.Length>0 && Active.Scopes.Split(' ').Contains(Permission);
    public Subscription()
    {
        Accounts = Data.Read<Accounts>(Store,true) ?? new("urn:uuid:"+Guid.NewGuid(),-1,[]);
    }
    void Save() => Data.Save(Store,Accounts,true);
    public void Select(int index) {
        var next=Accounts with {Index=index};
        Data.Save(Store,next,true);
        Accounts=next;
    }
    static string B64(byte[] value) => Convert.ToBase64String(value).TrimEnd('=').Replace('+','-').Replace('/','_');
    static byte[] Decode(string value) => Convert.FromBase64String(value.Replace('-','+').Replace('_','/').PadRight((value.Length+3)/4*4,'='));
    static string Random() => B64(RandomNumberGenerator.GetBytes(32));
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    internal static (string Sub,string Email) Validate(string jwt, JsonElement keys, string client, string nonce)
    {
        var bad=new Notice(Ui.T("登录身份校验失败，请重新连接。"));
        string[] parts=jwt.Split('.');
        if(parts.Length!=3) throw bad;
        var header=JsonSerializer.Deserialize<JsonElement>(Decode(parts[0]));
        if(header.Str("alg")!="RS256" || header.Str("kid")=="") throw bad;
        var k=keys.GetProperty("keys").EnumerateArray().FirstOrDefault(x=>x.Str("kid")==header.Str("kid") && x.Str("kty")=="RSA");
        if(k.ValueKind==JsonValueKind.Undefined) throw bad;
        using var rsa=RSA.Create();
        rsa.ImportParameters(new RSAParameters {Modulus=Decode(k.Str("n")),Exponent=Decode(k.Str("e"))});
        if(!rsa.VerifyData(Encoding.ASCII.GetBytes(parts[0]+"."+parts[1]), Decode(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) throw bad;
        var j=JsonSerializer.Deserialize<JsonElement>(Decode(parts[1]));
        var aud=j.GetProperty("aud");
        bool ok=aud.ValueKind==JsonValueKind.Array ? aud.EnumerateArray().Any(x=>x.GetString()==client) : aud.GetString()==client;
        if(!ok || (j.Str("azp")!="" && j.Str("azp")!=client) || j.Str("iss")!=Auth || j.Str("nonce")!=nonce ||
            j.GetProperty("exp").GetInt64()<=Now || j.Str("sub")=="" ||
            (j.TryGetProperty("nbf",out var nbf) && nbf.GetInt64()>Now+30)) throw bad;
        return (j.Str("sub"),j.Str("email"));
    }
    static async Task<JsonElement> Exchange(Dictionary<string,string> form,CancellationToken ct)
    {
        form["resource"]=Resource;
        using var response=await Data.Http.PostAsync(Auth+"/api/accounts/oauth/token",new FormUrlEncodedContent(form),ct);
        if(!response.IsSuccessStatusCode) throw new Notice(Ui.Pick($"登录凭证未生效（{(int)response.StatusCode}），请重新登录并勾选共享订阅。",$"Credentials rejected ({(int)response.StatusCode}). Sign in and enable plan sharing."));
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
    }
    void Accept(int index, Profile profile, JsonElement grant)
    {
        string scopes=grant.Str("scope");
        if(scopes=="" && profile.Access!="") scopes=profile.Scopes;
        if(!scopes.Split(' ').Contains(Permission)) throw new Notice(Ui.T("当前账号未授予订阅用量权限，请在浏览器中允许使用 ChatGPT 套餐。"));
        if(grant.Str("access_token")=="" || grant.Str("refresh_token")=="" || !grant.Str("token_type").Equals("Bearer",StringComparison.OrdinalIgnoreCase))
            throw new Notice(Ui.T("登录响应不完整，请重新连接。"));
        Accounts.Profiles[index]=profile with {Access=grant.Str("access_token"), Refresh=grant.Str("refresh_token"),
            Expires=Now+grant.GetProperty("expires_in").GetInt32(), Scopes=scopes};
        Select(index);
    }

    internal static async Task<(string Code,string Id)> WaitForBrowser(TcpListener server, string uri,string state,string expected,CancellationToken ct)
    {
        while(true)
        {
            using var socket=await server.AcceptTcpClientAsync(ct);
            using var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(2));
            try {
                var stream=socket.GetStream();
                using var reader=new StreamReader(stream,Encoding.ASCII,false,2048,true);
                string? line=await reader.ReadLineAsync(deadline.Token);
                if(line==null || line.Length>16384 || !line.StartsWith("GET /auth/callback?", StringComparison.Ordinal)) continue;
                var path=line.Split(' ')[1];
                string? host=null;
                for(int i=0;i<80;i++) {
                    string? h=await reader.ReadLineAsync(deadline.Token);
                    if(string.IsNullOrEmpty(h)) break;
                    if(h.StartsWith("Host:",StringComparison.OrdinalIgnoreCase)) host=h[5..].Trim();
                }
                if(host!=new Uri(uri).Authority) continue;
                var fields=HttpUtility.ParseQueryString(path[path.IndexOf('?')..]);
                if(fields["state"]!=state) continue;
                bool denied=fields["error"]!=null;
                string id=fields["client_id"]??expected;
                bool valid=!denied && id!=Dynamic && id.Length>0 && (expected==Dynamic || expected==id) && !string.IsNullOrEmpty(fields["code"]);
                string body=valid?Ui.T("星径已收到登录回调。请返回应用查看连接结果。"):Ui.T("未完成连接，请回到星径重试。");
                byte[] message=Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"+body);
                await stream.WriteAsync(message,deadline.Token);
                if(!valid) throw new Notice(denied?Ui.T("已取消订阅授权。"):Ui.T("登录回调无效，请重新连接。"));
                return (fields["code"]!,id);
            } catch(OperationCanceledException) when(!ct.IsCancellationRequested) {} catch(IOException) {}
        }
    }
    public async Task Login(CancellationToken ct)
    {
        Save();
        var original=Active;
        string client=original?.Id??Dynamic;
        string state=Random(),nonce=Random(),verifier=Random();
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        string uri=$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/auth/callback";
        var args=new Dictionary<string,string> {
            ["client_id"]=client, ["ext_agent_host_id"]=Accounts.Host, ["response_type"]="code",["redirect_uri"]=uri,
            ["scope"]="openid profile email offline_access resource.invoke chatgpt.tokens.use.direct",["resource"]=Resource,
            ["state"]=state,["nonce"]=nonce,["code_challenge_method"]="S256",
            ["code_challenge"]=B64(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
        };
        if(original==null) args["agent_name_hint"]="StarTrail";
        else if(original.Email!="") args["login_hint"]=original.Email;
        Data.Browse(Auth+"/api/accounts/authorize?"+string.Join("&",args.Select(x=>x.Key+"="+Uri.EscapeDataString(x.Value))));
        var (code,id)=await WaitForBrowser(listener,uri,state,client,ct);
        listener.Stop();
        int i=Accounts.Profiles.FindIndex(p=>p.Id==id);
        if(i<0) { i=Accounts.Profiles.Count; Accounts.Profiles.Add(new(id)); Save(); }
        var info=await Exchange(new(){["grant_type"]="authorization_code",["client_id"]=id,["code"]=code,["code_verifier"]=verifier,["redirect_uri"]=uri},ct);
        var keys=JsonSerializer.Deserialize<JsonElement>(await Data.Http.GetByteArrayAsync(Auth+"/.well-known/jwks.json",ct));
        var (sub,email)=Validate(info.Str("id_token"),keys,id,nonce);
        var p=Accounts.Profiles[i];
        if(p.Subject!="" && p.Subject!=sub) throw new Notice(Ui.T("登录账号与原连接不一致，请选择新增连接。"));
        Accept(i,new Profile(id,sub,email),info);
    }
    readonly SemaphoreSlim refreshGate=new(1,1);
    public async Task<string> Token(CancellationToken ct)
    {
        if(!Connected) throw new Notice(Ui.T("请先用 ChatGPT 登录并允许使用订阅。"));
        var p=Active!;
        if(p.Expires>Now+90)return p.Access;
        await refreshGate.WaitAsync(ct);
        try{
            if(Active?.Subject!=p.Subject||!Connected)throw new OperationCanceledException();
            if(Active!.Expires>Now+90)return Active.Access;
            var current=Active;
            var token=await Exchange(new(){["grant_type"]="refresh_token",["client_id"]=current.Id,["refresh_token"]=current.Refresh},ct);
            if(!ReferenceEquals(current,Active))throw new OperationCanceledException();
            Accept(Accounts.Index,current,token);
            ct.ThrowIfCancellationRequested();
            return Active!.Access;
        }finally{refreshGate.Release();}
    }
    public async Task Logout(CancellationToken ct)
    {
        var p=Active;
        if(p==null) return;
        bool done=false;
        try {
            for(int i=0;i<2;i++) {
                try {
                    using var result=await Data.Http.PostAsync(Auth+"/api/accounts/oauth/revoke",
                        new FormUrlEncodedContent(new Dictionary<string,string>{{"client_id",p.Id},{"token",p.Refresh},{"token_type_hint","refresh_token"}}),ct);
                    if(result.StatusCode==HttpStatusCode.OK){done=true;break;}
                } catch(HttpRequestException) {}
                if(i==0) await Task.Delay(700,ct);
            }
        } finally {
            Accounts.Profiles[Accounts.Index]=new(p.Id,p.Subject,p.Email);
            Save();
        }
        if(!done) throw new Notice(Ui.T("已清除本机凭证，远端撤销未确认。可在 ChatGPT 设置里断开。"));
    }
}
