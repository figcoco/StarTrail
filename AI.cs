using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace StarTrail;

sealed class AutoLimit
{
    readonly List<long> calls;
    string last="";
    public AutoLimit(List<long> history) => calls=history;
    public int Count(long now) {calls.RemoveAll(t=>t<=now-3600);return calls.Count;}
    public bool Ready(long now,string signature) => Count(now)<6 && (calls.Count==0 || now-calls.Max()>=180) && signature!=last;
    public void Take(long now,string signature) {last=signature;calls.Add(now);}
    public void ClearEvent()=>last="";
}

record Model(string Id,string Title,bool Vision)
{
    public override string ToString()=>Title;
}
record Answer(Advice Advice,int? Tokens);
sealed partial class Advisor(Subscription account)
{
    internal ApiProfile? External {get;set;}
    static HttpRequestMessage Request(HttpMethod method,string path,string token){
        var req=new HttpRequestMessage(method,Subscription.Resource+path);
        req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
        return req;
    }
    public static List<Model> Catalog(JsonElement root)
    {
        var models=new List<Model>();
        if(!root.TryGetProperty("models",out var array) || array.ValueKind!=JsonValueKind.Array) return models;
        foreach(var m in array.EnumerateArray()) {
            string id=m.Str("slug"),name=m.Str("display_name");
            if(id=="" || m.Str("visibility")!="list")continue;
            bool image=!m.TryGetProperty("input_modalities",out var mods) || mods.ValueKind!=JsonValueKind.Array ||
                mods.EnumerateArray().Any(x=>x.GetString()=="image");
            models.Add(new(id,(name==""?id:name)+(image?"":Ui.T(" · 仅文字")),image));
        }
        return models;
    }
    public async Task<List<Model>> Models(CancellationToken ct)
    {
        using var req=Request(HttpMethod.Get,"/models",await account.Token(ct));
        using var response=await Data.Http.SendAsync(req,ct);
        Check(response);
        var list=Catalog(JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct)));
        if(list.Count==0) throw new Notice(Ui.T("该连接未返回可用的订阅模型，请检查订阅共享设置。"));
        return list;
    }
    static void Check(HttpResponseMessage response)
    {
        if(response.IsSuccessStatusCode)return;
        throw new Notice((int)response.StatusCode switch {
            401=>Ui.T("连接已过期，请重新登录 ChatGPT。"),
            403=>Ui.T("没有此模型的订阅权限，请核对账号共享或更换模型。"),
            429=>Ui.T("请求受限，请稍后再试并检查「订阅用量」。"),
            400=>Ui.T("模型不接受本次输入，请换用支持图片的模型或改用文字重排。"),
            _=>Ui.Pick($"订阅服务返回 {(int)response.StatusCode}，请稍后再试。",$"Plan service returned {(int)response.StatusCode}. Retry later.")
        });
    }
    internal async Task<(string Text,int? Tokens)> Send(object payload,CancellationToken ct)
    {
        var turn=await SendTurn(payload,ct);
        return turn.Answer();
    }
    internal async Task<ChatTurn> SendTurn(object payload,CancellationToken ct)
    {
        if(External is {} profile)return await KeyClient.Send(profile,payload,ct);
        using var request=Request(HttpMethod.Post,"/responses",await account.Token(ct));
        request.Content=JsonContent.Create(payload);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        using var response=await Data.Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
        if(payload is AgentPrompt && (int)response.StatusCode is 400 or 422)
            throw new ToolProtocolError();
        Check(response);
        using var stream=await response.Content.ReadAsStreamAsync(ct);
        return await ReadTurn(stream,ct);
    }
    internal static async Task<Answer> Consume(Stream stream,Scene? scene,CancellationToken ct)
    {
        var reply=await ReadText(stream,ct);
        return new(Parse(reply.Text,scene),reply.Tokens);
    }
    internal static async Task<(string Text,int? Tokens)> ReadText(Stream stream,CancellationToken ct)
        =>(await ReadTurn(stream,ct)).Answer();
    internal static async Task<ChatTurn> ReadTurn(Stream stream,CancellationToken ct)
    {
        using var reader=new StreamReader(stream);
        var answer=new StringBuilder();
        var done=new SortedDictionary<int,JsonElement>();
        while(await reader.ReadLineAsync(ct) is string line)
        {
            if(!line.StartsWith("data:")) continue;
            var data=line[5..].Trim();
            if(data=="[DONE]")break;
            var e=JsonSerializer.Deserialize<JsonElement>(data);
            switch(e.Str("type"))
            {
                case "response.output_item.done":
                    if(e.TryGetProperty("item",out var itemDone)){
                        if(done.Count>=40)throw new Notice(Ui.T("模型返回了过多响应项。"));
                        int index=e.TryGetProperty("output_index",out var oi)&&oi.TryGetInt32(out int ix)?ix:done.Count;
                        done[index]=itemDone;
                    }
                    break;
                case "response.output_text.delta":
                    answer.Append(e.GetProperty("delta").GetString());
                    if(answer.Length>12000) throw new Notice(Ui.T("返回过长，已保留本地路线。"));
                    break;
                case "response.completed":
                    var r=e.GetProperty("response");
                    int? tokens=r.TryGetProperty("usage",out var u) && u.ValueKind==JsonValueKind.Object &&
                        u.TryGetProperty("total_tokens",out var total) && total.TryGetInt32(out int n)?n:null;
                    var items=r.TryGetProperty("output",out var all)&&all.ValueKind==JsonValueKind.Array&&all.GetArrayLength()>0
                        ?all.EnumerateArray().ToArray():done.Values.ToArray();
                    if(answer.Length==0)
                        foreach(var item in items)
                            if(item.Str("type")=="message")foreach(var c in item.GetProperty("content").EnumerateArray())
                                if(c.Str("type")=="output_text")answer.Append(c.Str("text"));
                    if(answer.Length>12000||items.Length>40)throw new Notice(Ui.T("返回内容过长。"));
                    return new ChatTurn(answer.ToString().Trim(),tokens,items);
                case "error": case "response.failed": case "response.incomplete":
                    if(data.Contains("subscription_sharing_usage_") || data.Contains("rate_limit"))
                        throw new Notice(Ui.T("已触及共享额度或速率限制，请查看「订阅用量」。"));
                    throw new Notice(Ui.T("模型未完成回答，请确认所选模型支持当前输入。"));
            }
        }
        throw new Notice(Ui.T("模型连接提前中断，已保留原路线。"));
    }
}
