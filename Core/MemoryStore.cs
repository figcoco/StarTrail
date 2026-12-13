using System.Security.Cryptography;

namespace StarTrail;

sealed partial class ChatLibrary
{
    string? memoScope;
    Dictionary<Guid,ThreadMemo>? memos;
    string MemoPath=>Path.Combine(root,"memo-"+Persona.Id+"-"+Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Scope)))+".dat");
    Dictionary<Guid,ThreadMemo> Entries
    {
        get{
            if(memos==null||memoScope!=Scope){
                var stored=Data.Read<Dictionary<Guid,ThreadMemo>>(MemoPath,true)??[];
                memoScope=Scope;memos=stored;
            }
            return memos;
        }
    }
    internal void ForgetCache(){memos=null;memoScope=null;pageCache.Clear();}
    internal MemoryOptions Options=>index.Memory??new();
    internal bool Learning=>Enabled&&Options.Learn;
    internal void Configure(MemoryOptions options)
    {
        Commit(index with{Memory=options});
        ForgetCache();
    }
    internal ThreadMemo CurrentMemo=>Learning&&Active is {} card?Entries.GetValueOrDefault(card.Id)??ThreadMemo.Blank:ThreadMemo.Blank;
    void WriteEntries(Dictionary<Guid,ThreadMemo> next)
    {
        Data.Save(MemoPath,next,true);
        memos=next;memoScope=Scope;
    }
    void SetMemo(Guid id,ThreadMemo value)=>WriteEntries(new(Entries){[id]=value});
    void RemoveMemo(Guid id)
    {
        // A damaged, unreadable derived file must not hold the original transcript hostage.
        // Don't overwrite sibling data. The index restricts all future reads to surviving IDs.
        try{if(!Entries.ContainsKey(id))return;}
        catch(Exception ex)when(ex is CryptographicException or JsonException){return;}
        var next=new Dictionary<Guid,ThreadMemo>(Entries);
        next.Remove(id);WriteEntries(next);
    }
    internal IReadOnlyList<MemoryLine> Lines()
    {
        if(!Learning)return [];
        var current=Active?.Id;
        var results=new List<MemoryLine>();
        foreach(var card in List.OrderByDescending(c=>c.Id==current)){
            if(card.Id!=current&&!Options.Share)continue;
            if(!Entries.TryGetValue(card.Id,out var memo))continue;
            foreach(var item in memo.Items)results.Add(new(card.Id,item.Kind,item.Text,item.At));
        }
        return results;
    }
    internal void Forget(MemoryLine line)
    {
        if(!Learning||!List.Any(c=>c.Id==line.Chat)||!Entries.TryGetValue(line.Chat,out var value))return;
        // Until the next checkpoint this source turn is still in the unprocessed batch.
        // Mask it in the local and model summaries; manual reprocessing is explicit.
        var excluded=line.At>value.Through?(value.Excluded??[]).Append(line.At).Distinct().ToArray():value.Excluded;
        SetMemo(line.Chat,value with{Excluded=excluded,Items=value.Items.Where(x=>x.Text!=line.Text||x.At!=line.At).ToList()});
    }
    internal void ClearAutomatic()
    {
        if(!Learning)return;
        // Use a watermark rather than re-learning the erased interval at the next checkpoint.
        var next=new Dictionary<Guid,ThreadMemo>(Entries);
        var current=Active?.Id;
        foreach(var card in List.Where(c=>Options.Share||c.Id==current))
            next[card.Id]=new(card.Count,"",[]);
        WriteEntries(next);
    }
    internal void ClearSummary()
    {
        if(Active is {} card&&Learning)SetMemo(card.Id,CurrentMemo with{Summary="",Through=card.Count,ByModel=false,Excluded=null});
    }
    internal DigestJob? LearnTurn(Exchange turn,bool manual=false)
    {
        if(!Learning||Active is not {Count:>0} card)return null;
        var memo=CurrentMemo;
        var kind=MemoryLogic.Kind(turn.Question);
        if(!manual&&kind!=""){
            memo=memo with{Items=MemoryLogic.Merge(memo.Items.Append(new Learned(turn.Question,card.Count,kind)))};
            SetMemo(card.Id,memo);
        }
        int pending=card.Count-Math.Max(card.AutoStart,memo.Through);
        if(!manual&&pending<Options.Every)return null;
        int count=manual?Math.Min(card.Count,50):Math.Min(pending,Options.Every);
        // Older 2.1 chats start with a single bounded catch-up, never an unbounded queue of requests.
        var batch=Read(card.Count,count).Select((t,i)=>
            (!manual&&memo.Excluded?.Contains(card.Count-count+i+1)==true)||MemoryLogic.Private(t.Question)||MemoryLogic.Private(t.Answer)?
            new Exchange("[omitted]","",false,[]):t).ToArray();
        return new(card.Id,card.Count,batch,memo,Options.Size);
    }
    internal void Accept(DigestJob job,ThreadMemo result)
    {
        if(!Learning||Active?.Id!=job.Chat||result.Through!=job.Through)return;
        var previous=CurrentMemo;
        if(previous.Through>job.Through)return;
        var pending=previous.Excluded?.Where(i=>i>job.Through).ToArray();
        SetMemo(job.Chat,result with{Excluded=pending is {Length:>0}?pending:null,
            Items=MemoryLogic.Merge(previous.Items.Concat(result.Items))});
    }

    // Snapshot encrypted data on its owning UI thread. Only immutable data crosses over to the worker.
    internal Task<ConversationContext> ContextAsync(string question,Dialogue dialogue,CancellationToken ct)
    {
        var opts=Options;
        var turns=dialogue.Snapshot();var last=dialogue.LastEvent;
        if(!Learning)return Task.FromResult(ConversationContext.Fit(turns,"",last,opts));
        var memo=CurrentMemo;
        int skip=ConversationContext.Fit(turns,"",last,opts).Turns.Length;
        var old=Active is {} card&&card.Count-skip>card.AutoStart?
            Read(card.Count-skip,Math.Min(96,card.Count-skip-card.AutoStart)):[];
        int together=opts.Share?List.Sum(c=>c.Count):Active?.Count??0;
        var lines=Lines().DistinctBy(x=>x.Text).Take(160).ToArray();
        return Task.Run(()=>{
            ct.ThrowIfCancellationRequested();
            string excerpt=MemoryLogic.Excerpt(old,question);
            var keys=MemoryLogic.Keys(question);
            var ranked=lines.Select((x,i)=>(Item:x,Rank:MemoryLogic.Rank(keys,x.Text),Age:i))
                .OrderByDescending(x=>x.Rank).ThenBy(x=>x.Age).ToArray();
            var scores=opts.SemanticSearch&&ranked.Length>0?
                Semantic.Score(question,ranked.Select(x=>x.Item.Text),ct):new Dictionary<string,float>();
            var best=ranked.OrderByDescending(x=>Math.Min(4,x.Rank)*.12+scores.GetValueOrDefault(x.Item.Text))
                .ThenBy(x=>x.Age).ToArray();
            var sections=new List<string>();
            void Section(string key,string value){if(value!="")sections.Add(key+"："+value);}
            var address=lines.FirstOrDefault(x=>MemoryLogic.Address(x.Text));
            string Group(string kind,int limit)=>string.Join("；",best
                .Where(x=>x.Item.Kind==kind&&!MemoryLogic.Address(x.Item.Text))
                .Where((x,i)=>i==0||x.Rank>0||scores.GetValueOrDefault(x.Item.Text)>=.55f)
                .Take(limit).Select(x=>x.Item.Text));
            if(address!=null)Section("称呼（以本轮纠正为准）",address.Text);
            Section("本对话前情（可能已过时）",memo.Summary);
            if(together>0)Section("相处背景（勿报数）",together<8?"刚开始相处，不擅自套近乎":together<60?"已经一起聊过一些话题，沿用彼此习惯":"已聊过不少次，自然接梗但不要臆造亲密关系");
            string mood=turns.TakeLast(3).Select(t=>t.Question).Append(question).LastOrDefault(s=>Regex.IsMatch(s,@"好烦|难过|很累|崩溃|不开心|开心|太爽|好耶|郁闷|沮丧|frustrated|exhausted|excited",RegexOptions.IgnoreCase))??"";
            if(mood!="")Section("刚才的感受线索（如有变化以最新消息为准）",Dialogue.Short(mood,80));
            Section("相处习惯、称呼与共同经历（玩家原话）",Group("bonds",Math.Min(3,opts.Recall)));
            Section("偏好与经历（玩家原话）",Group("facts",opts.Recall));
            Section("较早的相关问答",excerpt);
            return ConversationContext.Fit(turns,string.Join("\n",sections),last,opts);
        },ct);
    }
}
