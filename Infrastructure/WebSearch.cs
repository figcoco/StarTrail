using System.Net.Http.Json;

namespace StarTrail;

record SearchHit(string Title,string Url,string Snippet);
static class WebSearch
{
    public const string Tool="web_search";
    internal const string Policy="""
        web_search 可查公开资料，不限于游戏。用户明确要求联网时就查；闲聊中遇到时效性强或把握不足的事实也可主动核实。纯陪聊、倾诉或只想听看法时直接聊。
        按当前话题提炼简短的公开关键词，非游戏话题不要附加游戏名、版本或角色信息。优先官方或权威来源。不得传私密资料、聊天原文、记忆或截图。
        """;
    public static readonly object Definition=new{type="function",name=Tool,strict=true,
        description="检索各类公开资料，不限于游戏。只传简短关键词，不传聊天原文、账号、密钥、个人信息或截图。",
        parameters=new{type="object",properties=new{query=new{type="string"}},required=new[]{"query"},additionalProperties=false}};
    internal static string ParseQuery(string args)
    {
        try{
            var obj=JsonSerializer.Deserialize<JsonElement>(args);
            string q=obj.Str("query");
            if(!string.IsNullOrWhiteSpace(q)&&q.Length<=96&&obj.EnumerateObject().Count()==1&&!q.Any(char.IsControl)&&
               !Regex.IsMatch(q,@"(?i)(https?://|@|sk-|ghp_|bearer |api[_ -]?key|password|密码|密钥|\d{9,})"))return q;
        }catch(JsonException){}
        throw new Notice(Ui.T("请使用 96 个字符以内的公开关键词，避免网址、账号或密钥。"));
    }
    internal static bool Link(string url)=>url.Length<1200&&Uri.TryCreate(url,UriKind.Absolute,out var uri)&&
        uri.Scheme=="https"&&uri.UserInfo==""&&!uri.IsLoopback&&uri.HostNameType==UriHostNameType.Dns;
    internal static IReadOnlyList<SearchHit> Parse(string provider,string data)
    {
        List<SearchHit> hits=[];
        void Add(string title,string url,string body){
            url=url.Trim();
            if(hits.Count==4||!Link(url)||hits.Any(x=>x.Url==url))return;
            hits.Add(new(Dialogue.Short(Dialogue.Clean(title),90),url,Dialogue.Short(Dialogue.Clean(body),420)));
        }
        if(provider=="Exa"){
            // Exa MCP returns a JSON-RPC envelope in a server-sent event or plain JSON.
            foreach(string payload in data.TrimStart().StartsWith('{')?[data]:data.Split('\n').Where(s=>s.StartsWith("data:")).Select(s=>s[5..].Trim())){
                if(!payload.StartsWith('{'))continue;
                var rpc=JsonSerializer.Deserialize<JsonElement>(payload);
                if(!rpc.TryGetProperty("result",out var result)||!result.TryGetProperty("content",out var parts))continue;
                foreach(var part in parts.EnumerateArray()){
                    foreach(string item in Regex.Split(part.Str("text").Replace("\r",""),@"(?m)^Title: ")){
                        var match=Regex.Match(item,@"^([^\n]+)\nURL:\s*(https://[^\s]+)\s*([\s\S]*)$");
                        if(match.Success)Add(match.Groups[1].Value,match.Groups[2].Value,match.Groups[3].Value);
                    }
                }
            }
        }else{
            var root=JsonSerializer.Deserialize<JsonElement>(data);
            if(provider=="Brave")root=root.GetProperty("web");
            foreach(var hit in root.GetProperty("results").EnumerateArray())
                Add(hit.Str("title"),hit.Str("url"),hit.Str(provider=="Brave"?"description":"content"));
        }
        return hits;
    }
    internal static async Task<IReadOnlyList<SearchHit>> Find(Connections c,string q,CancellationToken ct)
    {
        using var timer=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(TimeSpan.FromSeconds(20));
        using var req=c.Search switch{
            "Exa"=>new HttpRequestMessage(HttpMethod.Post,"https://mcp.exa.ai/mcp?tools=web_search_exa"){
                Content=JsonContent.Create(new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name="web_search_exa",arguments=new{query=q,numResults=4}}})},
            "Tavily" when c.Tavily!=""=>new HttpRequestMessage(HttpMethod.Post,"https://api.tavily.com/search"){
                Content=JsonContent.Create(new{query=q,max_results=4,search_depth="basic"})},
            "Brave" when c.Brave!=""=>new HttpRequestMessage(HttpMethod.Get,"https://api.search.brave.com/res/v1/web/search?count=4&q="+Uri.EscapeDataString(q)),
            _=>throw new Notice(Ui.T("请在工具与搜索中设置搜索密钥。"))
        };
        if(c.Search=="Exa"){
            req.Headers.Accept.ParseAdd("application/json, text/event-stream");
            req.Headers.Add("MCP-Protocol-Version","2025-03-26");
        }
        if(c.Search=="Tavily")req.Headers.Authorization=new("Bearer",c.Tavily);
        if(c.Search=="Brave")req.Headers.Add("X-Subscription-Token",c.Brave);
        using var response=await Data.Http.SendAsync(req,timer.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(c.Search,await response.Content.ReadAsStringAsync(timer.Token).ConfigureAwait(false));
    }
}
