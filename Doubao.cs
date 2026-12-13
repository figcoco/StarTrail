using NAudio.Wave;
using System.Net.Http.Headers;

namespace StarTrail;

static class Doubao
{
    const string Endpoint="https://openspeech.bytedance.com/api/v3/tts/unidirectional";
    const string Endpoint3="https://voice.cn-beijing.volces.com/api/v3/text-to-speech/";
    const string Closed="TTS_STREAM_FINAL_REASON_CLOSED";
    const int Rate=24000, MaxBytes=Rate*2*90;
    const string FileName="doubao.dat";
    internal const string Type="豆包";
    internal static readonly Timbre[] Presets=[
        new("Vivi 2.0",Type,"zh_female_vv_uranus_bigtts"),
        new("团子",Type,"zh_female_tuanzi_uranus_bigtts"),
        new("邻家女孩",Type,"zh_female_linjianvhai_uranus_bigtts"),
        new("清新女声",Type,"zh_female_qingxinnvsheng_uranus_bigtts"),
        new("深夜播客",Type,"zh_male_shenyeboke_uranus_bigtts"),
        new("磁性解说男声",Type,"zh_male_cixingjieshuonan_uranus_bigtts")
    ];
    // Keep the 2.0 records unchanged: older installations persist the entire Timbre.
    internal static readonly Timbre[] Presets3=[
        new("团子",Type,"multi_female_tuanzi_v3_uranus_bigtts"),
        new("知性女声",Type,"multi_female_zhixingnv_v3_uranus_bigtts"),
        new("暖阳女声",Type,"multi_female_kefunvsheng_v3_uranus_bigtts"),
        new("活力小满",Type,"multi_female_huoliyingxiao_nv_v3_uranus_bigtts"),
        new("深夜播客",Type,"multi_male_shenyeboke_v3_uranus_bigtts"),
        new("小天",Type,"multi_male_taocheng_v3_uranus_bigtts"),
        new("云舟",Type,"multi_male_m191_v3_uranus_bigtts"),
        new("擎苍",Type,"multi_male_qingcang_v3_uranus_bigtts")
    ];
    internal static readonly Timbre[] All=[..Presets,..Presets3];
    internal static bool IsV3(Timbre? voice)=>voice!=null&&Presets3.Contains(voice);
    internal static string Label(Timbre v)=>Ui.T(Type)+$" {(IsV3(v)?"3.0":"2.0")}  /  "+(v.Name=="Vivi 2.0"?"Vivi":Ui.T(v.Name));
    // No shared subscription, cookies, redirection or custom host.
    static readonly HttpClient Client=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false});
    internal static bool Configured=>File.Exists(Path.Combine(Data.Folder,FileName));
    static string Validate(string key)
    {
        if(key.Length is <8 or >512||key.Any(c=>c<'!'||c>'~'))throw new Notice(Ui.T("请填写火山引擎语音服务的 API Key，不带空格或换行。"));
        return key;
    }
    internal static void Save(string key)=>Data.Save(FileName,Validate(key.Trim()),true);
    internal static void Forget()=>File.Delete(Path.Combine(Data.Folder,FileName));
    internal static HttpRequestMessage Request(Timbre v,string text,string key)
    {
        if(!All.Contains(v))throw new Notice(Ui.T("请选择已支持的豆包音色。"));
        bool v3=IsV3(v);
        var request=new HttpRequestMessage(HttpMethod.Post,v3?Endpoint3+Uri.EscapeDataString(v.Path)+"/streaming":Endpoint);
        request.Headers.Add("X-Api-Key",Validate(key));
        if(!v3)request.Headers.Add("X-Api-Resource-Id","seed-tts-2.0");
        request.Headers.Add(v3?"X-Request-Id":"X-Api-Request-Id",Guid.NewGuid().ToString());
        // Match the documented fixed-length JSON POST even when the response is chunked.
        var format=new{format="pcm",sample_rate=Rate};
        object body=v3?new{text,model_id="doubao-seed-tts-3.0",enable_subtitle=false,output_format=format}:
            new{req_params=new{text,speaker=v.Path,audio_params=format}};
        request.Content=new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body));
        request.Content.Headers.ContentType=new MediaTypeHeaderValue("application/json");
        return request;
    }
    static string Explain(int code,string detail,bool v3=false)
    {
        string version=v3?"3.0":"2.0";
        // Never print the response body: some gateways include client or account data.
        bool Has(params string[] clues)=>clues.Any(x=>detail.Contains(x,StringComparison.OrdinalIgnoreCase));
        if(code==401||Has("invalid_api_key","invalid api key","invalid token","invalid access token","invalid x-api-key","api key is invalid","api key not found","invalid_api_token","鉴权失败"))
            return Ui.T("请更换豆包语音控制台的 API Key，不是方舟 Key。");
        if(Has("voice_access_denied","voice_not_found","invalid_voice_id","speaker permission","speaker not granted","speaker not found","invalid speaker","音色无权限","音色不存在"))
            return Ui.Pick($"请核对所选音色的使用权限，或换另一款 {version} 音色。",$"Check access or switch to another {version} voice.");
        if(Has("not granted","resource not found","model_access_denied","resource_id is mismatched","未开通","未授权"))
            return Ui.Pick($"请在密钥所属项目的「开通管理」检查语音合成 {version} 权限。",$"Check the project’s speech synthesis {version} permissions.");
        if(Has("arrears","insufficient balance","欠费","余额不足"))
            return Ui.T("请检查火山引擎的服务状态与余额。");
        if(code==429||Has("quota","rate limit","限流","并发"))
            return Ui.T("请核对语音合成用量和并发限制，稍后再试。");
        if(code==403&&Has("<html","<!doctype"))return Ui.T("收到网页拦截提示，请检查网络或代理。");
        if(code==403)return Ui.Pick($"请核对语音 API Key 及所属项目的语音合成 {version} 权限。",$"Check the API key and project’s synthesis {version} permissions.");
        if(code is >=500 and <=599)return Ui.T("服务暂时异常，请稍后重试。");
        return Ui.Pick($"请检查语音合成 {version} 服务和音色权限。",$"Check speech synthesis {version} and voice permissions.");
    }
    static async Task<Notice> HttpError(HttpResponseMessage response,CancellationToken ct,bool v3)
    {
        int status=(int)response.StatusCode;
        string detail="";
        try{
            using var stream=await response.Content.ReadAsStreamAsync(ct);
            using var reader=new StreamReader(stream);
            var buffer=new char[4096];
            detail=new string(buffer,0,await reader.ReadBlockAsync(buffer.AsMemory(),ct));
        }catch(Exception e)when(!ct.IsCancellationRequested&&e is IOException or HttpRequestException){}
        return new Notice(Ui.Pick($"豆包 HTTP {status}：{Explain(status,detail,v3)}",$"Doubao HTTP {status}: {Explain(status,detail,v3)}"));
    }
    internal static async Task<byte[]> Receive(HttpResponseMessage response,CancellationToken ct,bool v3=false)
    {
        try{
            if(!response.IsSuccessStatusCode)throw await HttpError(response,ct,v3);
            using var stream=await response.Content.ReadAsStreamAsync(ct);
            return await Decode(stream,ct,v3);
        }catch(Notice ex){
            string? id=response.Headers.TryGetValues("X-Tt-Logid",out var ids)?ids.FirstOrDefault():null;
            if(id!=null&&Regex.IsMatch(id,@"^20\d{12}[A-Za-z0-9]{8,50}$"))
                throw new Notice(ex.Message+Ui.T("  诊断 ID：")+id);
            throw;
        }catch(Exception ex)when(ex is JsonException or FormatException){
            throw new Notice(Ui.T("豆包语音返回的音频格式异常，请检查网络。"));
        }
    }
    internal static async Task<byte[]> Decode(Stream input,CancellationToken ct,bool v3=false)
    {
        using var reader=new StreamReader(input);
        using var buffer=new MemoryStream();
        bool done=false,ready=false;
        int total=0;
        using(var writer=new WaveFileWriter(new NAudio.Utils.IgnoreDisposeStream(buffer),new WaveFormat(Rate,16,1))){
            while(await reader.ReadLineAsync(ct) is string line){
                if((total+=line.Length)>MaxBytes*2)throw new Notice(Ui.T("豆包返回的音频过长。"));
                var raw=line.Trim();
                if(raw.StartsWith("data:"))raw=raw[5..].Trim();
                if(raw.Length==0)continue;
                var part=JsonSerializer.Deserialize<JsonElement>(raw);
                string audio;
                if(v3){
                    // 3.0 JSONL is event-based, not 2.0's numeric codes. Never play an interrupted session.
                    string kind=part.Str("event");
                    if(kind=="error"){
                        string code=part.TryGetProperty("error",out var error)?error.Str("code"):"";
                        throw new Notice(Ui.T("豆包 3.0：")+Explain(0,code,true));
                    }
                    if(kind=="ready"&&!ready){ready=true;continue;}
                    if(!ready)throw new Notice(Ui.T("豆包 3.0 未返回就绪事件。"));
                    if(kind=="final"){
                        done=part.Str("reason")==Closed&&part.TryGetProperty("is_final",out var final)&&final.ValueKind==JsonValueKind.True;
                        break;
                    }
                    if(kind!="audio"||(audio=part.Str("audio"))=="")throw new Notice(Ui.T("豆包 3.0 返回了意外的事件或空音频。"));
                }else{
                    if(part.ValueKind!=JsonValueKind.Object||!part.TryGetProperty("code",out var code)||code.ValueKind!=JsonValueKind.Number||!code.TryGetInt32(out var n))throw new Notice(Ui.T("豆包返回格式有误。"));
                    if(n==20000000){done=true;break;}
                    if(n!=0)throw new Notice($"豆包 {n}：{Explain(n,part.Str("message"))}");
                    audio=part.Str("data");
                    if(audio=="")continue;
                }
                byte[] pcm=Convert.FromBase64String(audio);
                if(writer.Length+pcm.Length>MaxBytes)throw new Notice(Ui.T("豆包返回的音频过长。"));
                writer.Write(pcm,0,pcm.Length);
            }
            if(!done||writer.Length==0||writer.Length%2!=0)throw new Notice(Ui.T("豆包音频未完整返回。"));
        }
        return buffer.ToArray();
    }
    internal static async Task<byte[]> Speak(Timbre v,string text,CancellationToken ct)
    {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(16));
        var token=timeout.Token;
        token.ThrowIfCancellationRequested();
        string key;
        try{key=Data.Read<string>(FileName,true)??throw new Notice(Ui.T("请先配置豆包语音。"));}
        catch(Exception ex)when(ex is System.Security.Cryptography.CryptographicException or JsonException or IOException or UnauthorizedAccessException){
            throw new Notice(Ui.T("本机读取豆包密钥失败，请在当前 Windows 账户重新配置。"));
        }
        using var request=Request(v,text,key);
        try{
            using var response=await Client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
            return await Receive(response,token,IsV3(v));
        }catch(OperationCanceledException)when(!ct.IsCancellationRequested){
            throw new Notice(Ui.T("豆包语音连接超时，请检查网络后重试。"));
        }catch(Exception ex)when(ex is HttpRequestException or IOException){
            throw new Notice(Ui.T("豆包语音连接失败，请检查网络或代理。"));
        }
    }
}
