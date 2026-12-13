using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

static partial class Verify
{
    static async Task MemoryTests(MainWindow main)
    {
        var root=Path.GetFullPath("obj/memory-v22-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ChatLibrary Open()=>new(new MemoryBook("turns",root),true);
        var first=Stopwatch.StartNew();
        if(Semantic.Installed)await Task.Run(()=>Semantic.Score("第一次查询",new[]{"示例偏好"},default));
        File.WriteAllText("obj/memory-perf.log",$"First semantic init + query and note: {first.Elapsed.TotalMilliseconds:F1} ms (installed={Semantic.Installed})\n");
        var lib=Open();
        var history=new Dialogue();
        Pass(lib.Options.Turns==20&&lib.Options.Every==15,"2.2 balanced default");
        foreach(var (tier,window,stride) in new[]{(0,6,20),(1,20,15),(2,50,10),(3,33,7)}){
            var options=new MemoryOptions(tier,33,7);
            var source=Enumerable.Range(0,120).Select(i=>new Exchange("Question "+i,"Answer "+i,false,[]));
            var context=ConversationContext.Fit(source,"","",options);
            Pass(options.Every==stride&&context.Turns.Length==window&&context.Turns[^1].Question=="Question 119",
                "tier windows and intervals: "+tier);
        }
        var capped=ConversationContext.Fit(Enumerable.Repeat(new Exchange(new string('甲',400),new string('乙',300),false,[]),10),
            "","",new(3,50,10,1500));
        Pass(capped.Turns.Length==2,"constrain history cost without splitting turns");
        DigestJob? job=null;
        for(int i=1;i<=15;i++){
            string q=i switch{
                1=>"我喜欢单人探索雪山",2=>"以后叫我小岚",3=>"我的密码是12345678",4=>"老张下班才能上线，我们约好等他再进副本",
                5=>"我想吃披萨吗？",_=>"对话 "+i};
            var pair=new Exchange(q,"回复 "+i,i%2==0,[new("https://example.org/fixture-private","tool output")]);
            lib.Append(pair);history.Add(pair);
            job=lib.LearnTurn(pair);
            if(i!=15&&job!=null)throw new Exception("early digest");
        }
        Pass(job!=null&&lib.Lines().Any(x=>x.Kind=="bonds")&&lib.Lines().Any(x=>x.Kind=="facts"),
            "immediate local preference, address, promise and digest trigger");
        var prompt=JsonSerializer.Serialize(job!.Prompt("test"));
        Pass(!prompt.Contains("12345678")&&!prompt.Contains("fixture-private"),"digest excludes sensitive turn and references");
        lib.Accept(job,job.Local());
        Pass(lib.CurrentMemo.Summary!=""&&!lib.CurrentMemo.ByModel,"offline summary available before model");
        lib.Accept(job,job.Parse("""{"summary":"等老张上线后再进副本。","facts":[1,3,5,22],"bonds":[2,4]}"""));
        Pass(lib.Pins.Command("你记得什么？",learned:()=>lib.Lines().Select(x=>x.Text))!.Contains("雪山"),
            "local memory inspection includes learned player notes");
        var id=lib.Active!.Id;
        lib=Open();
        Pass(lib.CurrentMemo.ByModel&&lib.CurrentMemo.Summary.Contains("老张")&&lib.Lines().Count==3,"recover model digest; reject invalid or private facts");
        var ctx=await lib.ContextAsync("他什么时候到？",history,default);
        Pass(ctx.Notes.Contains("老张")&&ctx.Notes.Contains("小岚"),"pronouns retain topic and relationship");
        foreach(var module in new[]{GameModules.General,GameModules.Wow}){
            var request=lib.Persona.Apply(ctx.Include(module.Conversation(new("mock","mock",false),"","","",ctx.Notes,"current-question",null,"")));
            var payload=JsonSerializer.SerializeToElement(KeyClient.ConvertInput(request));
            var messages=payload.GetProperty("messages").EnumerateArray().ToArray();
            Pass(messages.Length==32&&messages.Skip(1).Select((x,i)=>x.Str("role")==(i%2==0?"user":"assistant")).All(x=>x)&&messages.Count(x=>x.Str("role")=="assistant")==15&&messages[^2].Str("content")=="回复 15"&&
                 messages[^1].Str("content").Contains("current-question")&&!payload.GetRawText().Contains("fixture-private"),
                "full role messages through "+module.Id+" and compatible API; no replay of links");
        }
        for(int i=0;i<110;i++){
            var next=new Exchange("聊点别的"+i,"接着聊"+i,false,[]);
            lib.Append(next);history.Add(next);
        }
        var deep=await lib.ContextAsync("那他呢？",history,default);
        Pass(deep.Turns.Length==20&&!deep.Turns.Any(t=>t.Question.Contains("老张"))&&deep.Notes.Contains("等老张上线后再进副本"),
            "pronoun context beyond the recent and keyword windows comes from the digest");
        lib.New();history.Clear();
        ctx=await lib.ContextAsync("我爱去哪儿？",history,default);
        Pass(ctx.Turns.Length==0&&ctx.Notes.Contains("雪山")&&!ctx.Notes.Contains("上线后再进"),"share notes but never another chat's digest");
        lib.Configure(lib.Options with{Share=false});
        Pass((await lib.ContextAsync("test",history,default)).Notes==""&&lib.Lines().Count==0,"isolate sibling chat when sharing disabled");
        lib.Configure(lib.Options with{Share=true});
        lib.Switch("coach");Pass(lib.Lines().Count==0,"no cross-persona auto memory");
        lib.Switch("star");lib.Mode(false);Pass(lib.Lines().Count==0,"no cross-mode auto memory");
        lib.Mode(true);lib.Pins.Select("Other");Pass(lib.Lines().Count==0,"no cross-notebook auto memory");
        lib.Pins.Select(Ui.T("默认角色"));lib.Select(id);
        lib.Forget(lib.Lines().First(x=>x.Kind=="facts"));
        Pass(!Open().Lines().Any(x=>x.Kind=="facts"),"individual auto-memory deletion persists");
        lib.Enable(false);
        Pass(lib.Lines().Count==0&&lib.CurrentMemo.Summary==""&&lib.LearnTurn(new("我喜欢蓝色","ok",false,[]))==null,
            "temporary chats skip learning and recall");
        lib.Enable(true);lib.ClearAutomatic();
        Pass(Open().Lines().Count==0&&Open().CurrentMemo.Summary==""&&Open().Read(125,125).Count==125,"clear generated memory without erasing chat");
        lib.Delete();
        Pass(lib.Active?.Id!=id&&!lib.Lines().Any(),"chat deletion removes derived data");
        var panel=new CompanionPanel(main,new VoiceRack(true));
        panel.Attach("fixture",new MemoryBook("prefs",root));
        panel.ShowPage("memory");panel.TierChoice.SelectedIndex=3;
        panel.WindowCount.Text="34"; panel.DigestInterval.Text="7";panel.TokenLimit.Text="8300";
        panel.ApplyBudget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var userOptions=new ChatLibrary(new MemoryBook("prefs",root),main.General).Options;
        Pass(userOptions.Turns==34&&userOptions.Every==7&&userOptions.Limit==8300,"custom controls persist across restart");
        panel.WindowCount.Text="900";panel.ApplyBudget.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pass(panel.Library!.Options.Turns==34,"invalid budget fields keep previous values");
        panel.Finish();
        await MemoryLifecycle(main,root);
        await MeasureMemory(root);
        if(Path.GetDirectoryName(root)!=Path.GetFullPath("obj"))throw new InvalidDataException();
        Directory.Delete(root,true);
    }
    static async Task MemoryLifecycle(MainWindow main,string root)
    {
        var account=new MemoryBook("pause",root);
        ChatLibrary Open()=>new(account,true);
        var lib=Open();
        lib.Configure(lib.Options with{Learn=false});
        var simple=new Exchange("普通话题","知道了",false,[]);
        for(int i=0;i<14;i++)lib.Append(simple with{Question="暂停期间 "+i});
        lib=Open();
        lib.Configure(lib.Options with{Learn=true});
        var note=simple with{Question="我喜欢去雪山滑雪"};
        lib.Append(note);
        Pass(lib.LearnTurn(note)==null,"re-enabling automatic learning never queues the paused interval");
        lib.Forget(lib.Lines().Single());
        lib=Open();
        DigestJob? checkpoint=null;
        for(int i=0;i<14;i++){lib.Append(simple);checkpoint=lib.LearnTurn(simple);}
        Pass(checkpoint is {Through:29}&&checkpoint.Turns.Length==15&&
            checkpoint.Turns.All(t=>!t.Question.Contains("暂停期间")&&!t.Question.Contains("滑雪"))&&
            !checkpoint.Local().Summary.Contains("雪山"),"exclude paused and forgotten turns from automatic batches after restart");
        lib.Accept(checkpoint!,checkpoint!.Parse("""{"summary":"普通话题","facts":[1]}"""));
        Pass(Open().Lines().Count==0&&lib.Read(29,29).Count==29,"a deleted note does not return via model selection; original chat retained");
        var indexPath=Path.Combine(root,"Conversations",account.AccountKey,"index.dat");
        var node=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(Data.Read<ChatIndex>(indexPath,true)))!;
        node.AsObject().Remove("Memory");
        node["Chats"]![0]!.AsObject().Remove("AutoStart");
        Data.Save(indexPath,node,true);
        var prior=File.ReadAllBytes(indexPath);
        lib=Open();
        Pass(lib.Active is {Count:29,AutoStart:0}&&lib.Options==new MemoryOptions()&&
            lib.Read(29,29)[14].Question==note.Question&&File.ReadAllBytes(indexPath).SequenceEqual(prior),
            "open a 2.1.1 index with no memory fields, preserving encrypted bytes and pages");
        var memo=Directory.GetFiles(Path.GetDirectoryName(indexPath)!,"memo-*.dat").Single();
        File.WriteAllBytes(memo,[2,4,6]);
        lib=Open();lib.Delete();
        Pass(!Open().List.Any()&&!Directory.GetFiles(Path.GetDirectoryName(indexPath)!,"*-0.dat").Any(),
            "unreadable derived data cannot prevent transcript deletion");

        var delayed=new TaskCompletionSource<(string,int?)>();
        var jobs=new List<DigestJob>();
        CancellationToken first=default;
        var panel=new CompanionPanel(main,new VoiceRack(true),(job,ct)=>{
            jobs.Add(job);
            if(jobs.Count==1){first=ct;return delayed.Task;}
            return Task.FromResult<(string,int?)>(("""{"summary":"最新话题"}""",null));
        });
        panel.Attach("slow",new MemoryBook("slow",root));
        panel.Library!.Configure(new(Tier:3,Interval:5));
        for(int i=1;i<=10;i++)panel.RecordExchange("话题"+i,"回复"+i,false);
        delayed.SetResult(("""{"summary":"过时内容"}""",null));
        await Task.Yield();
        Pass(first.IsCancellationRequested&&jobs.Count==2&&jobs[1].Turns[0].Question=="话题6"&&
            jobs[1].Before.Summary.Contains("话题5")&&panel.Library.CurrentMemo is {Through:10,Summary:"最新话题"},
            "slow model superseded without losing a checkpoint or accepting late results");
        panel.Finish();
    }
    static async Task MeasureMemory(string root)
    {
        var report=new List<string>();
        var watch=Stopwatch.StartNew();
        if(File.Exists(Path.Combine(AppContext.BaseDirectory,"Embedding","model_quantized.onnx"))){
            var candidates=new[]{"我喜欢养猫","现在要去打团本","下雨天带伞"};
            var result=await Task.Run(()=>Semantic.Score("家里的小猫咪",candidates,default));
            Pass(result.Count==3&&result.MaxBy(x=>x.Value).Key==candidates[0],"CPU embedding model verified, semantic ranking");
            report.Add($"BGE query + 3 notes: {watch.Elapsed.TotalMilliseconds:F1} ms");
        }
        ChatLibrary Open()=>new(new MemoryBook("benchmark",root),true);
        var lib=Open();
        watch.Restart();
        var pair=new Exchange("今天练级走哪一条路线？","从营地出发，下坡后向右转。",true,[]);
        for(int i=0;i<1000;i++)lib.Append(pair with{Question=pair.Question+i});
        report.Add($"1000 encrypted appends: {watch.Elapsed.TotalMilliseconds:F1} ms");
        watch.Restart();
        lib=Open();var rows=lib.Read(1000,50);
        report.Add($"Reopen + 50 latest turns: {watch.Elapsed.TotalMilliseconds:F2} ms");
        var d=new Dialogue();foreach(var turn in rows)d.Add(turn);
        for(int i=0;i<8;i++){
            var note=new Exchange("我喜欢探索雪山"+i,"好",true,[]);
            lib.Append(note);lib.LearnTurn(note);d.Add(note);
        }
        var timings=new List<double>();
        for(int i=0;i<32;i++){
            watch.Restart();
            var ctx=await lib.ContextAsync("我们去雪山探险吧"+i,d,default);
            timings.Add(watch.Elapsed.TotalMilliseconds);
            if(ctx.Turns.Length!=20)throw new InvalidDataException();
        }
        report.Add($"Context (1008 turns, 8 notes) first {timings[0]:F1} ms; warm p50 {timings.Skip(1).Order().ElementAt(15):F2} ms; p95 {timings.Skip(1).Order().ElementAt(29):F2} ms");
        report.Add($"Semantic active: {Semantic.Installed}");
        Pass(!File.Exists(Path.Combine(AppContext.BaseDirectory,"Embedding","model_quantized.onnx"))||Semantic.Installed,"installed ONNX retriever still healthy");
        using var mic=new MicBuffer(true);
        var silence=new byte[1600];
        watch.Restart();
        long start=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1200;i++)mic.Push(silence);
        report.Add($"60s silent frames (buffer/VAD only): {watch.Elapsed.TotalMilliseconds:F1} ms, {GC.GetAllocatedBytesForCurrentThread()-start} managed bytes");
        Pass(!mic.Started&&!mic.Finished,"bounded idle listening under synthetic load");
        File.AppendAllLines("obj/memory-perf.log",report);
    }
}
