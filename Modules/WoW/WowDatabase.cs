using System.Net.Http.Json;

namespace StarTrail;

// Only these typed, read-only requests can leave the app. No general MCP passthrough.
sealed record WowQuery(string Kind,string Query,int Level=0,string Tree="")
{
    public const string Search="search_wow",Talents="lookup_talents";
    static readonly string[] Kinds=["item","quest","recipe","npc","instance","map"];
    static readonly string[] Classes=["战士","圣骑士","猎人","潜行者","牧师","萨满祭司","法师","术士","德鲁伊"];
    const string Term=@"^[\p{L}\p{M}\d ·'’\-：]{1,32}$";
    public static readonly object[] Definitions=[
        new{type="function",name=Search,strict=true,description="查国服无限图鉴。只传公开的游戏名词（优先中文）或数字ID，不传整句、个人信息或聊天内容。唯一匹配自动取属性、等级和来源。",
            parameters=new{type="object",properties=new{kind=new{type="string",@enum=Kinds},query=new{type="string",description="如 旋风之斧 或 6975"}},
                required=new[]{"kind","query"},additionalProperties=false}},
        new{type="function",name=Talents,strict=true,description="查无限职业天赋、可用点数、层数与前置条件。只传中文职业、等级和可选系名。",
            parameters=new{type="object",properties=new{@class=new{type="string",@enum=Classes},level=new{type="integer",description="1–60；未知填 0"},
                tree=new{type="string",description="中文系名，如 武器；全部系用空字符串"}},
                required=new[]{"class","level","tree"},additionalProperties=false}}
    ];
    public static WowQuery Parse(string tool,string json)
    {
        try{
            var o=JsonSerializer.Deserialize<JsonElement>(json);
            if(o.ValueKind==JsonValueKind.Object){
                int count=o.EnumerateObject().Count();
                string q=o.Str("query"),k=o.Str("kind"),c=o.Str("class"),t=o.Str("tree");
                if(tool==Search&&count==2&&Kinds.Contains(k)&&Regex.IsMatch(q,Term)&&
                    !Regex.IsMatch(q,@"\d{8}")&&!Regex.IsMatch(q,@"(?i)^(sk-|token|bearer)"))return new(k,q);
                if(tool==Talents&&count==3&&Classes.Contains(c)&&o.TryGetProperty("tree",out var tree)&&tree.ValueKind==JsonValueKind.String&&
                    (t==""||Regex.IsMatch(t,@"^[\u4e00-\u9fff]{1,8}$"))&&o.TryGetProperty("level",out var level)&&
                    level.ValueKind==JsonValueKind.Number&&level.TryGetInt32(out int l)&&l is >=0 and <=60)return new("talents",c,l,t);
            }
        }catch(JsonException){}
        throw new Notice(Ui.T("资料查询参数无效，未发送。"));
    }
}

sealed record WowResult(string Text,string? Url=null);
static class WowDatabase
{
    const string Site="https://wuxianwow.com/";
    static async Task<JsonElement> Call(string name,object args,CancellationToken ct)
    {
        using var request=new HttpRequestMessage(HttpMethod.Post,Site+"mcp"){
            Content=JsonContent.Create(new{jsonrpc="2.0",id=1,method="tools/call",@params=new{name,arguments=args}})};
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        request.Headers.UserAgent.ParseAdd("StarTrail/1.6");
        using var response=await Data.Http.SendAsync(request,ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var envelope=JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsByteArrayAsync(ct));
        var result=envelope.GetProperty("result");
        if(result.TryGetProperty("isError",out var error)&&error.ValueKind==JsonValueKind.True)throw new InvalidDataException();
        return JsonSerializer.Deserialize<JsonElement>(result.GetProperty("content")[0].Str("text"));
    }
    static string Short(string s,int n)=>s.Length<=n?s:s[..n]+"…";
    static string Field(JsonElement o,string key)=>o.TryGetProperty(key,out var v)?v.ToString():"";
    static WowResult TalentTree(JsonElement data,WowQuery q)
    {
        var rules=data.GetProperty("rules");
        var sb=new StringBuilder(data.Str("class")).Append(" · ").AppendLine(rules.Str("text"));
        if(q.Level>0){
            if(rules.GetProperty("level").GetInt32()!=q.Level)throw new InvalidDataException();
            sb.AppendLine($"{q.Level}级，可用{Field(rules,"points")}点");
        }else sb.AppendLine("等级未知，先确认等级再分配点数。");
        sb.AppendLine("格式：天赋/满级点数@本系所需已投点数，括号中为前置；描述为满级效果。");
        int count=0;
        foreach(var tree in data.GetProperty("trees").EnumerateArray()){
            sb.AppendLine("【"+tree.Str("name")+"】");
            foreach(var t in tree.GetProperty("talents").EnumerateArray()){
                var gate=t.GetProperty("gate").GetInt32();
                if(q.Level>0&&gate>=rules.GetProperty("points").GetInt32())continue;
                sb.Append(t.Str("name")).Append('/').Append(Field(t,"max_rank")).Append('@').Append(gate);
                var pre=t.GetProperty("prereq").EnumerateArray().ToArray();
                if(pre.Length>0)sb.Append('(').AppendJoin(pre.Any(p=>Field(p,"any")=="True")?"或":"和",pre.Select(p=>p.Str("name")+Field(p,"rank"))).Append(')');
                var ranks=t.GetProperty("ranks");
                if(ranks.GetArrayLength()>0)sb.Append(' ').Append(Short(ranks[ranks.GetArrayLength()-1].Str("description"),q.Tree==""?40:100));
                sb.AppendLine();count++;
            }
        }
        if(count==0)sb.AppendLine("未查到当前等级可用的天赋，不要自行补充。");
        return new(Short(sb.ToString(),4200),Site+"talents/"+data.GetProperty("class_id").GetInt32());
    }
    internal static async Task<WowResult> Lookup(WowQuery q,CancellationToken ct,
        Func<string,object,CancellationToken,Task<JsonElement>>? rpc=null)
    {
        rpc??=Call;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var token=timeout.Token;
        const string miss="无限图鉴未找到明确记录，请确认中文名称、ID 或天赋系，勿编造。";
        try{
            if(q.Kind=="talents"){
                var args=new Dictionary<string,object>{{"class",q.Query}};
                if(q.Level!=0)args["level"]=q.Level;
                if(q.Tree!="")args["tree"]=q.Tree;
                var tree=await rpc("talents",args,token).ConfigureAwait(false);
                return tree.Str("outcome")=="ok"?TalentTree(tree,q):new(miss);
            }
            var list=await rpc("search",new{kind=q.Kind,query=q.Query,limit=5},token).ConfigureAwait(false);
            if(list.Str("outcome")!="ok")return new(miss);
            var found=list.GetProperty("results").EnumerateArray()
                .Where(x=>Regex.IsMatch(x.Str("id"),"^"+q.Kind+@":[0-9]{1,8}$")).Take(5).ToArray();
            if(found.Length==0)return new(miss);
            var exact=found.Where(x=>x.Str("title")==q.Query||x.Str("id")==q.Kind+":"+q.Query).ToArray();
            if(found.Length!=1&&exact.Length!=1)
                return new("多个匹配，请确认名称或按 ID 再查，勿混合属性：\n"+string.Join('\n',found.Select(x=>x.Str("id")+" "+Short(x.Str("title")+" "+x.Str("snippet"),96))),Site);
            string id=(exact.Length==1?exact[0]:found[0]).Str("id");
            var record=await rpc("fetch",new{id},token).ConfigureAwait(false);
            if(record.Str("outcome")!="ok"||record.Str("id")!=id||record.Str("text")=="")return new(miss);
            var detail=new StringBuilder(id+" "+record.Str("title")+"\n");
            if(record.TryGetProperty("metadata",out var meta)&&meta.ValueKind==JsonValueKind.Object)
                foreach(var key in new[]{"quality_name","slot","ilvl","req_level","source_note"})
                    if(Field(meta,key) is {Length:>0} value&&value!="0")detail.Append(key+"="+Short(value,160)+"; ");
            detail.AppendLine().AppendLine(Short(record.Str("text"),1450));
            if(record.TryGetProperty("notes",out var notes)&&notes.ValueKind==JsonValueKind.Array)
                foreach(var note in notes.EnumerateArray().Take(5))detail.AppendLine(note.Str("kind")+": "+Short(note.Str("text"),100));
            return new(detail.ToString(),Site+id.Replace(':','/'));
        }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}
        catch(Exception ex)when(ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or
            JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException){
            return new("无限图鉴暂不可用，未核实。请明确说明，不要推测属性、掉落或天赋点数。");
        }
    }
}
