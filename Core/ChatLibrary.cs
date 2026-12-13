namespace StarTrail;

record ChatLink(string Url,string? Title);
record Exchange(string Question,string Answer,bool Voice,ChatLink[] Links);
record ChatCard(Guid Id,string PersonaId,string Notebook,bool General,string Title,long Updated,int Count=0,bool Named=false,int AutoStart=0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string Detail=>DateTimeOffset.FromUnixTimeSeconds(Updated).LocalDateTime.ToString("MM/dd HH:mm")+
        Ui.Pick($"  ·  {Count} 轮",$"  ·  {Count} turns");
}
record ChatIndex(bool SaveHistory,string Selected,List<Persona> Custom,List<ChatCard> Chats,Dictionary<string,Guid> Last,
    Dictionary<string,PersonaVoice>? Voices=null,MemoryOptions? Memory=null);

// The encrypted index is small. Read or rewrite only the current 32-turn page while chatting.
// Identifiers are generated locally; display names, prompts and window titles never enter paths.
sealed partial class ChatLibrary
{
    internal const int PageSize=32;
    readonly MemoryBook original;
    readonly Dictionary<string,MemoryBook> notebooks=new();
    readonly Persona[] presets=Persona.Presets();
    readonly string root;
    string IndexPath=>Path.Combine(root,"index.dat");
    string PagePath(Guid id,int page)=>Path.Combine(root,$"{id:N}-{page}.dat");
    ChatIndex index;
    string Scope=>Persona.Id+":"+(general?"g":"w")+":"+Pins.Current;
    bool general;
    public MemoryBook Pins {get;private set;}
    public Persona Persona=>All.First(p=>p.Id==index.Selected);
    public IEnumerable<Persona> All=>presets.Concat(index.Custom);
    public bool Enabled=>index.SaveHistory;
    public IEnumerable<ChatCard> List=>ListFor(index.Selected);
    public IEnumerable<ChatCard> ListFor(string personaId)
    {
        if(!Enabled)return [];
        string name=Notebook(personaId).Current;
        return index.Chats.Where(c=>c.PersonaId==personaId&&c.Notebook==name&&c.General==general);
    }
    public ChatCard? Active=>Enabled&&index.Last.TryGetValue(Scope,out var id)?List.FirstOrDefault(t=>t.Id==id):null;
    public ChatLibrary(MemoryBook book,bool general)
    {
        this.general=general;
        original=book;
        root=Path.Combine(book.Root,"Conversations",book.AccountKey);
        var existing=Data.Read<ChatIndex>(IndexPath,true);
        index=existing??new(book.Enabled,Persona.DefaultId,[],[],new());
        Pins=Notebook(Persona.Id);
        if(existing==null)Commit(index); // Import the old opt-out once, before pins can be toggled.
    }
    MemoryBook Notebook(string id)
    {
        if(id==Persona.DefaultId)return original;
        if(!notebooks.TryGetValue(id,out var value))
            notebooks[id]=value=new MemoryBook(original.AccountKey+"|persona|"+id,original.Root,original.Enabled);
        return value;
    }
    void Commit(ChatIndex next)
    {
        Directory.CreateDirectory(root);
        Data.Save(IndexPath,next,true);
        index=next;
    }
    public void Mode(bool anyGame){if(general!=anyGame)ForgetCache();general=anyGame;}
    public void Enable(bool enabled){Commit(index with{SaveHistory=enabled});ForgetCache();}
    public void Switch(string id)
    {
        if(!All.Any(p=>p.Id==id))throw new InvalidDataException();
        var pins=Notebook(id);
        Commit(index with{Selected=id});Pins=pins;ForgetCache();
    }
    public PersonaVoice? VoiceFor(Persona profile)=>index.Voices?.GetValueOrDefault(profile.Id);
    public PersonaVoice? Voice=>VoiceFor(Persona);
    Dictionary<string,PersonaVoice> WithVoice(string id,PersonaVoice? voice)
    {
        var result=new Dictionary<string,PersonaVoice>(index.Voices??[]);
        if(voice==null)result.Remove(id);else result[id]=voice;
        return result;
    }
    public void SetPresetVoice(Persona preset,PersonaVoice? voice)
    {
        if(!presets.Contains(preset))throw new InvalidDataException();
        Commit(index with{Voices=WithVoice(preset.Id,voice)});
    }
    public void SavePersona(string name,string style,string greeting,bool edit,Persona? source=null,PersonaVoice? voice=null)
    {
        name=Dialogue.Clean(name);style=style.Trim();greeting=Dialogue.Clean(greeting);
        if(name.Length is <1 or >32||style.Length is <1 or >700||greeting.Length>160)
            throw new Notice(Ui.T("请填写名字和人设描述。"));
        source??=Persona;
        if(edit&&(source.BuiltIn||!index.Custom.Contains(source)))throw new Notice(Ui.T("预设只读，请基于模板新建。"));
        string id=edit?source.Id:Guid.NewGuid().ToString("N");
        if(All.Any(p=>p.Id!=id&&p.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
            throw new Notice(Ui.T("人设名称已存在，请换个名字。"));
        var pins=edit?Pins:Notebook(id);
        var custom=index.Custom.Where(p=>p.Id!=id).ToList();
        custom.Insert(0,new(id,name,style,greeting));
        Commit(index with{Selected=edit?index.Selected:id,Custom=custom,Voices=WithVoice(id,voice)});Pins=pins;
    }
    public void DeletePersona(Persona? source=null)
    {
        source??=Persona;
        if(source.BuiltIn||!index.Custom.Contains(source))throw new Notice(Ui.T("预设只读，请基于模板新建。"));
        string id=source.Id;
        var old=Notebook(id);
        bool current=id==index.Selected;
        var removed=index.Chats.Where(x=>x.PersonaId==id).ToList();
        Commit(index with{
            Custom=index.Custom.Where(p=>p.Id!=id).ToList(),Selected=current?Persona.DefaultId:index.Selected,
            Chats=index.Chats.Where(x=>x.PersonaId!=id).ToList(),Voices=WithVoice(id,null),
            Last=index.Last.Where(x=>!x.Key.StartsWith(id+":",StringComparison.Ordinal)).ToDictionary()
        });
        if(current)Pins=original;
        notebooks.Remove(id);
        if(current)ForgetCache();
        if(Guid.TryParseExact(id,"N",out _))
            foreach(var file in Directory.EnumerateFiles(root,"memo-"+id+"-*.dat"))File.Delete(file);
        foreach(var item in removed)ErasePages(item);
        old.Erase();
    }
    ChatCard Blank()=>new(Guid.NewGuid(),Persona.Id,Pins.Current,general,Ui.T("新对话"),DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    void SaveCard(ChatCard item)
    {
        Pins.EnsureStored();
        var chats=index.Chats.Where(t=>t.Id!=item.Id).ToList();
        chats.Insert(0,item);
        Commit(index with{Chats=chats,Last=new(index.Last){[Scope]=item.Id}});
    }
    public void New()
    {
        if(Enabled)SaveCard(Blank());
    }
    public void Select(Guid id)
    {
        if(!List.Any(t=>t.Id==id))throw new InvalidDataException();
        Commit(index with{Last=new(index.Last){[Scope]=id}});
    }
    public void Rename(string title)
    {
        title=Dialogue.Clean(title);
        if(title.Length is <1 or >64)throw new Notice(Ui.T("请输入对话标题。"));
        if(Active is {} item)SaveCard(item with{Title=title,Named=true});
    }
    public void Delete()
    {
        if(Active is not {} item)return;
        var last=new Dictionary<string,Guid>(index.Last);
        last.Remove(Scope);
        if(List.FirstOrDefault(t=>t.Id!=item.Id) is {} next)last[Scope]=next.Id;
        RemoveMemo(item.Id);
        Commit(index with{Chats=index.Chats.Where(t=>t.Id!=item.Id).ToList(),Last=last});
        ErasePages(item);
    }
    void ErasePages(ChatCard card)
    {
        for(int i=0;i*PageSize<card.Count;i++){
            pageCache.Remove((card.Id,i));File.Delete(PagePath(card.Id,i));
        }
    }
    // Only the last few pages in the selected conversation are hot. Reuse them between turns.
    readonly Dictionary<(Guid,int),List<Exchange>> pageCache=new();
    void CachePage(Guid id,int page,List<Exchange> rows)
    {
        if(pageCache.Count>=6)pageCache.Remove(pageCache.Keys.First());
        pageCache[(id,page)]=rows;
    }
    List<Exchange> ReadPage(ChatCard card,int page)
    {
        int count=Math.Clamp(card.Count-page*PageSize,0,PageSize);
        if(count==0)return [];
        if(pageCache.TryGetValue((card.Id,page),out var hit)&&hit.Count==count)return hit;
        var rows=Data.Read<List<Exchange>>(PagePath(card.Id,page),true);
        if(rows==null||rows.Count<count)throw new InvalidDataException();
        var visible=rows.Take(count).ToList();
        CachePage(card.Id,page,visible);
        return visible;
    }
    public void Append(Exchange pair)
    {
        if(!Enabled)return;
        var card=Active??Blank();
        int page=card.Count/PageSize;
        var rows=new List<Exchange>(ReadPage(card,page));
        rows.Add(pair);
        Directory.CreateDirectory(root);
        // Commit the count last. A failed write never exposes a half-written pair.
        Data.Save(PagePath(card.Id,page),rows,true);
        // A pause in automatic memory must survive reopening and switching threads.
        SaveCard(card with{Count=card.Count+1,AutoStart=Learning?card.AutoStart:card.Count+1,Updated=DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Title=card.Count==0&&!card.Named?Dialogue.Short(Dialogue.Clean(pair.Question),48):card.Title});
        CachePage(card.Id,page,rows);
    }
    public List<Exchange> Read(int before,int limit)
    {
        var rows=new List<Exchange>();
        if(Active is not {} item)return rows;
        int end=Math.Min(before,item.Count),start=Math.Max(0,end-limit);
        for(int i=start;i<end;){
            int page=i/PageSize,offset=i%PageSize,take=Math.Min(end-i,PageSize-offset);
            rows.AddRange(ReadPage(item,page).Skip(offset).Take(take));
            i+=take;
        }
        return rows;
    }
    public string Recall(string question,int skip)
    {
        if(Active is not {} card||card.Count<=skip)return "";
        return MemoryLogic.Excerpt(Read(card.Count-skip,96),question);
    }
}
