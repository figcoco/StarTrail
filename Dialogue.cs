using System.Security.Cryptography;

namespace StarTrail;

sealed class Dialogue
{
    readonly Queue<string> recent=new();
    public string Recent=>string.Join('\n',recent);
    public static string Short(string s,int max)
    {
        if(s.Length<=max)return s;
        int n=max-1;
        if(n>0&&char.IsHighSurrogate(s[n-1]))n--;
        return s[..n]+"…";
    }
    public static string Clean(string s)=>Regex.Replace(s,@"[\s\p{Cc}]+"," ").Trim();
    public void Add(string role,string text)
    {
        recent.Enqueue(role+"："+Short(Clean(text),110));
        while(recent.Count>6)recent.Dequeue();
    }
    public void Clear()=>recent.Clear();
}

record Journal(bool Enabled,string Current,Dictionary<string,List<string>> Books);

// One encrypted file per ChatGPT identity. Character names are entered by hand, never read from chat.
sealed class MemoryBook
{
    readonly string file;
    Journal data;
    public bool Enabled=>data.Enabled;
    public string Current=>data.Current;
    public string[] Names=>data.Books.Keys.ToArray();
    public IReadOnlyList<string> Notes=>data.Books[Current];
    public MemoryBook(string identity,string? testRoot=null)
    {
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        file=Path.Combine(testRoot??Data.Folder,"memory-"+key+".dat");
        data=Data.Read<Journal>(file,true)??new(true,Ui.T("默认角色"),new(){[Ui.T("默认角色")]=[]});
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
    public string Context(string query)
    {
        if(!Enabled || Notes.Count==0)return "";
        // Rank matching Chinese bigrams, then retain insertion order (newest first).
        var keys=Enumerable.Range(0,Math.Max(0,query.Length-1)).Select(i=>query.Substring(i,2)).Distinct().ToArray();
        return string.Join("；",Notes.OrderByDescending(n=>keys.Count(k=>n.Contains(k,StringComparison.OrdinalIgnoreCase))).Take(5));
    }
    public string? Command(string raw,Scene? current=null)
    {
        raw=Regex.Replace(raw,@"^(?:你好[，, ]*)?星径[，,：: ]*","");
        string s=Regex.Replace(raw,@"\s+","").TrimEnd('。','？','！','?','!');
        if(s is "清空记忆" or "清除记忆" or "忘记全部" or "忘记所有")
            return Ui.T("请在陪伴面板里点清空，确认后才会删除。");
        if(s is "你记得什么" or "查看记忆" or "我的记忆")
            return !Enabled?Ui.T("长期记忆已关闭。"):Notes.Count==0?Ui.T("这个角色还没有记忆。"):Ui.T("我记得：")+Dialogue.Short(string.Join("；",Notes.Take(3)),145);
        const string prefix="上次进度：";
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

record Remark(string Kind,string Text);
sealed class Campfire
{
    public static bool AllowAI(List<long> calls,long now)
    {
        calls.RemoveAll(t=>t<=now-3600);
        return calls.Count<2&&(calls.Count==0||now-calls.Max()>=1200);
    }
    public static readonly Dictionary<string,string> Events=new(){
        ["level"]="升级",["quest"]="任务可交",["revive"]="复活",["party"]="组队",["zone"]="换区",["break"]="休息提醒"
    };
    Scene? last;
    long seen,next,rest;
    public void Reset(){last=null;rest=0;}
    public void Quiet(long now)=>next=Math.Max(next,now+90);
    public Remark? Observe(Scene s,long now,bool free)
    {
        if(!s.Ready)return null;
        var p=last;last=s;
        long gap=now-seen;seen=now;
        if(p==null||gap>30||gap<0||p.State?.Class!=s.State?.Class||p.Level>s.Level){
            rest=now+1800;return null;
        }
        if(!free||now<next||s.State?.Flag is "B" or "D")return null;
        Remark? r=null;
        bool alt=Random.Shared.Next(2)==1;
        if(s.Level>p.Level)
            r=new("level",alt?Ui.Pick($"恭喜，{s.Level} 级啦！下一段想冲一冲，还是边走边逛？",$"Level {s.Level}! Want to keep pushing or explore a bit?"):Ui.Pick($"{s.Level} 级了！今天这趟，哪个任务让你印象最深？",$"Level {s.Level}! Which quest stood out today?"));
        else if(p.State?.Flag=="D"&&s.State?.Flag=="N")
            r=new("revive",alt?Ui.T("欢迎回来。刚才那段要不要换个走法？"):Ui.T("又见面了！要我帮你想个稳一点的办法吗？"));
        else if(p.State?.Size==1&&s.State?.Size>1)
            r=new("party",Ui.T("有队友啦！这趟你们打算一起做任务，还是先等人齐？"));
        else if(s.Steps.FirstOrDefault(t=>t.Phase=="T"&&p.Steps.Any(q=>q.Id==t.Id&&q.Phase=="W")) is {} t)
            r=new("quest",alt?Ui.Pick($"《{t.Name}》可以交了。要顺路看看还有哪些一起交吗？",$"{t.Name} is ready. Any other turn-ins on the way?"):Ui.Pick($"拿下《{t.Name}》了！这趟还顺利吗？",$"Finished {t.Name}! How did it go?"));
        else if(p.Map>0&&s.Map>0&&s.Map!=p.Map&&s.Zone!="")
            r=new("zone",alt?Ui.Pick($"到{s.Zone}了。这里你以前来过吗？",$"Welcome to {s.Zone}. Been here before?"):Ui.Pick($"进{s.Zone}啦。你更喜欢探索新地图，还是沿着熟路升级？",$"We made it to {s.Zone}. Prefer exploring or sticking to familiar paths?"));
        else if(now>=rest){r=new("break",Ui.T("一起跑了有一阵了，喝口水吧。接下来有什么小目标？"));rest=now+1800;}
        if(r!=null)Quiet(now);
        return r;
    }
}
