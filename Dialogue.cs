using System.Security.Cryptography;

namespace StarTrail;

sealed class Dialogue
{
    readonly Queue<Exchange> recent=new();
    public Exchange[] Snapshot()=>recent.ToArray();
    public string LastEvent {get;set;}="";
    public static string Short(string s,int max)
    {
        if(s.Length<=max)return s;
        int n=max-1;
        if(n>0&&char.IsHighSurrogate(s[n-1]))n--;
        return s[..n]+"…";
    }
    public static string Clean(string s)=>Regex.Replace(s,@"[\s\p{Cc}]+"," ").Trim();
    public void Add(Exchange exchange)
    {
        LastEvent="";
        recent.Enqueue(exchange);
        while(recent.Count>100)recent.Dequeue();
    }
    public void Clear(){recent.Clear();LastEvent="";}
}

record Journal(bool Enabled,string Current,Dictionary<string,List<string>> Books);

// One encrypted file per account or API endpoint. Character names are entered by hand, never read from chat.
sealed class MemoryBook
{
    readonly string file;
    internal string Root=>Path.GetDirectoryName(file)!;
    internal string AccountKey=>Path.GetFileNameWithoutExtension(file);
    // Persist even an empty notebook when a thread uses its localized default name.
    internal void EnsureStored(){if(!File.Exists(file))Commit(data);}
    internal void Erase()=>File.Delete(file);
    Journal data;
    public bool Enabled=>data.Enabled;
    public string Current=>data.Current;
    public string[] Names=>data.Books.Keys.ToArray();
    public IReadOnlyList<string> Notes=>data.Books[Current];
    public MemoryBook(string identity,string? testRoot=null,bool enabled=true)
    {
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        file=Path.Combine(testRoot??Data.Folder,"memory-"+key+".dat");
        data=Data.Read<Journal>(file,true)??new(enabled,Ui.T("默认角色"),new(){[Ui.T("默认角色")]=[]});
    }
    void Commit(Journal next){Data.Save(file,next,true);data=next;}
    public void Enable(bool enabled)=>Commit(data with {Enabled=enabled});
    public void Select(string name)
    {
        name=Dialogue.Clean(name);
        if(name.Length is 0 or >18)throw new Notice(Ui.T("角色别名限 1 至 18 个字。"));
        var books=new Dictionary<string,List<string>>(data.Books);
        if(books.Count>=30&&!books.ContainsKey(name))throw new Notice(Ui.T("已有 30 个角色，请选择现有角色。"));
        books.TryAdd(name,[]);
        Commit(data with {Books=books,Current=name});
    }
    void Replace(List<string> notes)
    {
        var books=new Dictionary<string,List<string>>(data.Books){[Current]=notes};
        Commit(data with {Books=books});
    }
    public void Clear()=>Replace([]);
    public void Remove(int index){var a=Notes.ToList();a.RemoveAt(index);Replace(a);}
    public void Remember(string text)
    {
        if(!Enabled)throw new Notice(Ui.T("请先开启长期记忆。"));
        text=Dialogue.Clean(text);
        if(text.Length is 0 or >90)throw new Notice(Ui.T("每条记忆限 1 至 90 个字。"));
        var a=Notes.Where(n=>n!=text).ToList();
        if(a.Count>=30)throw new Notice(Ui.T("这个角色已有 30 条记忆，先删掉一条吧。"));
        a.Insert(0,text);Replace(a);
    }
    const string prefix="上次进度：";
    public string Context(string query,bool general=false)
    {
        if(!Enabled || Notes.Count==0)return "";
        // Rank matching Chinese bigrams, then retain insertion order (newest first).
        var keys=Enumerable.Range(0,Math.Max(0,query.Length-1)).Select(i=>query.Substring(i,2)).Distinct().ToArray();
        return string.Join("；",Notes.Where(n=>!general||!n.StartsWith(prefix,StringComparison.Ordinal)).OrderByDescending(n=>keys.Count(k=>n.Contains(k,StringComparison.OrdinalIgnoreCase))).Take(5));
    }
    public string? Command(string raw,Scene? current=null,bool general=false,string? speaker=null,Func<IEnumerable<string>>? learned=null)
    {
        // A user-defined name may itself be a command prefix. Match the full text first.
        var answer=LocalCommand(raw,current,general,learned);
        if(answer!=null||string.IsNullOrEmpty(speaker)||raw.Length<=speaker.Length||
            !raw.StartsWith(speaker,StringComparison.OrdinalIgnoreCase))return answer;
        return LocalCommand(raw[speaker.Length..].TrimStart(' ','，',',','：',':'),current,general,learned);
    }
    string? LocalCommand(string raw,Scene? current,bool general,Func<IEnumerable<string>>? learned)
    {
        raw=Regex.Replace(raw,@"^(?:你好[，, ]*)?星径[，,：: ]*","");
        string s=Regex.Replace(raw,@"\s+","").TrimEnd('。','？','！','?','!');
        if(s is "清空记忆" or "清除记忆" or "忘记全部" or "忘记所有")
            return Ui.T("请在陪伴面板里点清空，确认后才会删除。");
        if(s is "你记得什么" or "查看记忆" or "我的记忆"){
            var pins=Enabled?Notes.Take(2):[];
            var available=pins.Concat(learned?.Invoke()??[]).Distinct().Take(5).ToArray();
            if(available.Length!=0)return Ui.T("我记得：")+Dialogue.Short(string.Join("；",available),300);
            return !Enabled?Ui.T("长期记忆已关闭。"):Ui.T("这个角色还没有记忆。");
        }
        if(general&&s is "上次进度" or "我上次玩到哪了" or "上次玩到哪了" or "上次玩到哪里了" or
            "记住当前进度" or "记住这次进度" or "记住进度" or "记住游戏进度")
            return Ui.T("通用模式请手动描述进度，例如「记住我已到第二章」。");
        if(s is "上次进度" or "我上次玩到哪了" or "上次玩到哪了" or "上次玩到哪里了")
            return !Enabled?Ui.T("长期记忆已关闭。"):Notes.FirstOrDefault(n=>n.StartsWith(prefix))??Ui.T("还没保存过进度。跟随时说「记住当前进度」试试。");
        if(s is "记住当前进度" or "记住这次进度" or "记住进度" or "记住游戏进度"){
            if(!Enabled)return Ui.T("先在面板中启用长期记忆吧。");
            if(current is not {Ready:true})return Ui.T("等跟随读到完整的游戏状态，再让我记进度吧。");
            var a=Notes.Where(n=>!n.StartsWith(prefix)).ToList();
            if(a.Count>=30)return Ui.T("记忆满了，先删掉一条吧。");
            string note=$"{prefix}{DateTime.Now:MM月dd日}，{current.Level}级{current.State?.Class}，{current.Zone}。";
            var q=current.Steps.FirstOrDefault(t=>t.Phase is "T" or "W");
            if(q!=null)note+=Ui.T("日志里有：")+q.Title+" "+q.Detail;
            a.Insert(0,Dialogue.Short(note,90));Replace(a);return Ui.T("记下了，下次可以问我「上次玩到哪了」。");
        }
        var m=Regex.Match(raw,@"^\s*(?:请|帮我)?\s*(记住|忘记)[\s，,:：]*(.*)$");
        if(!m.Success)return null;
        if(!Enabled)return Ui.T("请先在语音陪伴面板里开启长期记忆。");
        var value=m.Groups[2].Value.Trim().TrimEnd('。','！','!','.');
        if(value=="")return Ui.T("请说出要记住或忘记的具体内容。");
        if(m.Groups[1].Value=="记住"){Remember(value);return Ui.T("好，这条我记下了。");}
        var matches=Notes.Select((n,i)=>(n,i)).Where(x=>x.n.Contains(value,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length!=1)return Ui.T("没有唯一匹配的记忆，请在面板中选择要删除的那条。");
        Remove(matches[0].i);return Ui.T("已经忘记了。");
    }
}
