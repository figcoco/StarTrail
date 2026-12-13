using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace StarTrail;

record Provider(string Id,string Url,string Hint)
{
    public override string ToString()=>Id;
    internal static readonly Provider[] All=[
        new("ChatGPT","",""),
        new("OpenAI","https://api.openai.com/v1","gpt-4o-mini"),
        new("DeepSeek","https://api.deepseek.com","deepseek-chat"),
        new("Anthropic Claude","https://api.anthropic.com/v1",""),
        new("Google Gemini","https://generativelanguage.googleapis.com/v1beta/openai",""),
        new("OpenRouter","https://openrouter.ai/api/v1",""),
        new("Qwen · DashScope","https://dashscope.aliyuncs.com/compatible-mode/v1","qwen-plus"),
        new("Doubao · Ark","https://ark.cn-beijing.volces.com/api/v3",""),
        new("Kimi · Moonshot","https://api.moonshot.cn/v1",""),
        new("Zhipu GLM","https://open.bigmodel.cn/api/paas/v4",""),
        new("SiliconFlow","https://api.siliconflow.cn/v1",""),
        new("MiniMax","https://api.minimaxi.com/v1",""),
        new("Tencent Hunyuan","https://api.hunyuan.cloud.tencent.com/v1",""),
        new("Baidu Qianfan","https://qianfan.baidubce.com/v2",""),
        new("xAI Grok","https://api.x.ai/v1",""),
        new("Mistral","https://api.mistral.ai/v1","mistral-small-latest"),
        new("Groq","https://api.groq.com/openai/v1",""),
        new("Together","https://api.together.xyz/v1",""),
        new("Azure OpenAI","",""),
        new("Ollama","http://127.0.0.1:11434/v1",""),
        new("LM Studio","http://127.0.0.1:1234/v1",""),
        new("Custom · OpenAI compatible","","")
    ];
}
record Connections(string Active,Dictionary<string,ApiProfile> Profiles,string Search="Exa",string Tavily="",string Brave="")
{
    const string File="connections.dat";
    public static Connections Empty=>new("ChatGPT",new());
    public static Connections Load()=>Data.Read<Connections>(File,true)??Empty;
    public void Save()=>Data.Save(File,this,true);
    public ApiProfile? Selected=>Active=="ChatGPT"?null:Profiles.GetValueOrDefault(Active)??throw new Notice(Ui.T("请重新配置模型连接。"));
    public Connections WithProfile(Provider provider,ApiProfile? profile)
    {
        var saved=new Dictionary<string,ApiProfile>(Profiles);
        if(profile!=null)saved[provider.Id]=profile;
        return this with{Active=provider.Id,Profiles=saved};
    }
}
record ApiProfile(string BaseUrl,string Model,string Key,bool Vision)
{
    public override string ToString()=>Model;
    public static ApiProfile Validate(string url,string model,string entered,bool vision,ApiProfile? previous)
    {
        url=url.Trim().TrimEnd('/');
        if(url.EndsWith("/chat/completions",StringComparison.OrdinalIgnoreCase))url=url[..^17];
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||uri.UserInfo!=""||uri.Query!=""||uri.Fragment!=""||
           !(uri.Scheme=="https"||uri.Scheme=="http"&&uri.IsLoopback))
            throw new Notice(Ui.T("请输入 HTTPS 基础地址，仅本机允许 HTTP。"));
        model=model.Trim();
        if(model.Length is 0 or >160||model.Any(char.IsControl))throw new Notice(Ui.T("请填写服务商提供的模型 ID。"));
        string key=entered.Trim();
        if(key==""&&previous?.BaseUrl==url)key=previous.Key;
        if((key==""&&!uri.IsLoopback)||key.Length>4096||key.Any(c=>c<'!'||c>'~'))
            throw new Notice(Ui.T("请填写 API Key。更换地址时请重新输入。"));
        return new(url,model,key,vision);
    }
}

static class KeyClient
{
    // One-turn JSON tool protocol works even when a compatible endpoint has no function calling.
    internal static object ConvertInput(object payload)
    {
        var root=JsonSerializer.SerializeToElement(payload);
        var messages=new List<object>{new{role="system",content=root.Str("instructions")}};
        foreach(var msg in root.GetProperty("input").EnumerateArray()){
            string role=msg.Str("role");
            if(role is not ("user" or "assistant"))throw new InvalidDataException("Unexpected message");
            var c=msg.GetProperty("content");
            if(c.ValueKind==JsonValueKind.String){messages.Add(new{role,content=c.GetString()});continue;}
            if(c.GetArrayLength()==1&&c[0].Str("type")=="input_text"){
                messages.Add(new{role,content=c[0].Str("text")});continue;
            }
            var parts=new List<object>();
            foreach(var part in c.EnumerateArray()){
                if(part.Str("type")=="input_text")parts.Add(new{type="text",text=part.Str("text")});
                else if(part.Str("type")=="input_image"&&part.Str("image_url").StartsWith("data:image/jpeg;base64,",StringComparison.Ordinal))
                    parts.Add(new{type="image_url",image_url=new{url=part.Str("image_url")}});
                else throw new InvalidDataException("Unexpected input");
            }
            messages.Add(new{role,content=parts});
        }
        return new{model=root.Str("model"),messages,stream=false};
    }
    internal static ChatTurn Parse(JsonElement json)
    {
        if(!json.TryGetProperty("choices",out var list)||list.ValueKind!=JsonValueKind.Array||list.GetArrayLength()==0||
            !list[0].TryGetProperty("message",out var message)||message.Str("content")=="")
            throw new Notice(Ui.T("模型未返回有效内容。请核对模型 ID 与接口类型。"));
        var answer=message.Str("content");
        if(answer.Length>16000)throw new Notice(Ui.T("返回内容过长。"));
        int? count=json.TryGetProperty("usage",out var usage)&&usage.ValueKind==JsonValueKind.Object&&
            usage.TryGetProperty("total_tokens",out var n)&&n.ValueKind==JsonValueKind.Number&&n.TryGetInt32(out int t)?t:null;
        return new(answer,count,[]);
    }
    public static async Task<ChatTurn> Send(ApiProfile profile,object payload,CancellationToken ct)
    {
        if(payload is AgentPrompt)throw new ToolProtocolError();
        var p=ApiProfile.Validate(profile.BaseUrl,profile.Model,profile.Key,profile.Vision,null);
        using var req=new HttpRequestMessage(HttpMethod.Post,p.BaseUrl+"/chat/completions"){Content=JsonContent.Create(ConvertInput(payload))};
        if(p.Key!="")req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",p.Key);
        using var reply=await Data.Http.SendAsync(req,ct);
        if(!reply.IsSuccessStatusCode)throw new Notice($"HTTP {(int)reply.StatusCode} · "+Ui.T("请检查地址、模型权限、额度和密钥。"));
        try{return Parse(JsonSerializer.Deserialize<JsonElement>(await reply.Content.ReadAsByteArrayAsync(ct)));}
        catch(Exception e)when(e is JsonException or InvalidOperationException){throw new Notice(Ui.T("接口需支持 OpenAI Chat Completions。"));}
    }
}
