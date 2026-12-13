using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

static partial class Verify
{
    static void CheckHistories()
    {
        string root=Path.GetFullPath("obj/chats-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        ChatLibrary Open()=>new(new MemoryBook("test-user",root),true);
        var original=new MemoryBook("test-user",root);
        original.Remember("legacy pin");original.Enable(false);
        var disabled=Open();
        Pass(!disabled.Enabled&&!disabled.Pins.Enabled,"legacy memory opt-out also disables automatic history at first launch");
        original.Enable(true);
        Pass(!Open().Enabled&&Open().Pins.Enabled,"pin toggles never opt a legacy account into automatic history");
        disabled.Enable(true);
        var library=Open();
        Pass(library.All.Count()>=5&&library.Pins.Notes.Single()=="legacy pin"&&library.Enabled,"built-ins and existing memory file");
        Pass(library.Pins.Command("记住我喜欢探索",speaker:"记住")!=null&&library.Pins.Notes.Contains("我喜欢探索")&&
            library.Pins.Command("岚，记住我喜欢建造",speaker:"岚")!=null&&library.Pins.Notes.Contains("我喜欢建造"),
            "local commands take priority over persona names and also work with direct address");
        var questions=new Exchange("sapphire cave","follow the blue trail",true,[new("https://example.org/map","Map")]);
        library.Append(questions);
        var first=library.Active!.Id;
        Pass(library.Active.Title==questions.Question&&library.Active.Count==1,"automatic title on first answer");
        for(int i=1;i<=66;i++)library.Append(new("step "+i,"reply "+i,false,[]));
        library.Rename("original-secret-title");
        library=Open();
        var rows=library.Read(67,100);
        Pass(rows.Count==67&&rows[0].Voice&&rows[0].Links.Single().Title=="Map"&&rows[32].Question=="step 32"&&
            rows[^1].Answer=="reply 66"&&library.Read(34,4)[0].Question=="step 30","restore text, voice and public references across encrypted pages");
        Pass(library.Recall("which sapphire?",3).Contains("blue trail")&&library.Recall("unrelated",3)=="","earlier relevant turn recalled locally");
        library.New();
        Pass(library.List.Count()==2&&library.Active?.Count==0&&library.Recall("sapphire",3)=="","new chat never reads sibling chats");
        library.Append(new("quiet","testing",false,[]));
        var second=library.Active!.Id;
        library.Select(first);
        Pass(Open().Active?.Id==first,"last open conversation is restored, not necessarily newest");
        library.Mode(false);
        Pass(library.Active==null&&!library.List.Any(),"separate WoW and general history");
        library.Mode(true);
        library.Pins.Select("Raider");
        Pass(!library.List.Any(),"separate notebooks");
        library.Pins.Select(Ui.T("默认角色"));
        library.Switch("coach");
        Pass(library.Active==null&&library.Pins.Notes.Count==0,"preset histories and pins are isolated");
        library.SavePersona("Aster","persona-style-marker","greeting",false);
        var persona=library.Persona;
        library.Append(new("persona-only","reply",false,[]));
        library.Pins.Remember("pinned-only");
        library.SavePersona("Aster Two",persona.Style,persona.Greeting,false);
        Pass(library.Persona.Id!=persona.Id&&!library.List.Any()&&library.Pins.Notes.Count==0,"clone user template without copying conversations or pins");
        Reject(()=>library.SavePersona("Aster","duplicate","",false),"reject duplicate persona names");
        var copy=library.Persona;
        library.SavePersona("Nova","persona-style-marker","updated",true,persona);
        Pass(library.Persona.Id==copy.Id&&library.Pins.Notes.Count==0,"editing an inactive persona leaves current pins and draft scope alone");
        library.Switch(persona.Id);
        library.DeletePersona(copy);
        Pass(!library.All.Any(p=>p.Id==copy.Id)&&library.Persona.Id==persona.Id,"manage inactive custom personas without editing the selected one");
        library=Open();
        Pass(library.Persona.Id==persona.Id&&library.Persona.Name=="Nova"&&library.Pins.Notes.Single()=="pinned-only"&&
            library.Active?.Title=="persona-only","edit persona in place; restore persona, pins and history");
        foreach(var module in new[]{GameModules.Wow,GameModules.General}){
            var prompt=library.Persona.Apply(module.Conversation(new("test","test",false),"","","","","question",null,""));
            var text=JsonSerializer.Serialize(KeyClient.ConvertInput(prompt));
            Pass(!prompt.instructions.Contains("persona-style-marker")&&text.Contains("persona-style-marker")&&
                !text.Contains("greeting")&&text.Contains("question"),"persona is unprivileged context for "+module.Id);
        }
        var other=new ChatLibrary(new MemoryBook("test-other",root),true);
        Pass(!other.List.Any()&&!other.All.Any(p=>p.Name=="Nova"),"separate identities");
        bool english=Ui.English;
        try{
            Ui.English=!english;
            Pass(Open().Active?.Title=="persona-only"&&Open().ListFor("star").Count()==2,"switch UI language without losing groups");
        }finally{Ui.English=english;}
        library.Enable(false);library.Append(new("private","hidden",true,[]));
        Pass(!Open().Enabled&&library.Active==null&&library.List.Count()==0,"temporary history excluded from restore");
        library.Enable(true);
        Pass(Open().Active?.Count==1,"private turns never persisted");
        foreach(string file in Directory.GetFiles(root,"*.dat",SearchOption.AllDirectories)){
            string value=Encoding.UTF8.GetString(File.ReadAllBytes(file));
            if(value.Contains("original-secret-title")||value.Contains("persona-style-marker")||value.Contains("blue trail"))
                throw new Exception("history not encrypted");
        }
        Pass(true,"encrypted index and pages");
        library.DeletePersona();
        Pass(library.Persona.Id==Persona.DefaultId&&!Open().All.Any(p=>p.Id==persona.Id)&&library.Active?.Id==first,"delete custom persona, keep existing history");
        library.Delete();
        Pass(Open().Active?.Id==second&&Open().List.Count()==1&&Directory.GetFiles(root,first.ToString("N")+"*",SearchOption.AllDirectories).Length==0,"delete chat and pages; resume remaining chat");
        Reject(()=>library.DeletePersona(),"protect built-in templates");
        if(Path.GetDirectoryName(root)!=Path.GetFullPath("obj"))throw new InvalidDataException();
        Directory.Delete(root,true);
    }

    static async Task PersonaVoiceTests(MainWindow main)
    {
        string root=Path.GetFullPath("obj/voice-profiles-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var played=new List<Timbre>();
        var rack=new VoiceRack((v,_,_,started,_)=>{
            played.Add(v);started(TimeSpan.FromSeconds(.1));return Task.CompletedTask;
        });
        var global=new Timbre("global","Windows","fixture-global");
        var local=new Timbre("local","Windows","fixture-local");
        var v2=Doubao.Presets[1];
        var v3=Doubao.Presets3[0];
        rack.Builtin.Add(global);rack.Builtin.Add(local);
        rack.Change(rack.Settings with{Selected=global,Extras=[v2,v3]});
        var panel=new CompanionPanel(main,rack);
        panel.Attach("voices",new MemoryBook("voices",root));
        var library=panel.Library!;
        Persona Get(string id)=>library.All.Single(p=>p.Id==id);
        var original=Get("star");var second=Get("coach");
        var indexFile=Path.Combine(root,"Conversations",library.Pins.AccountKey,"index.dat");
        Data.Save(indexFile,new{SaveHistory=true,Selected=original.Id,Custom=Array.Empty<Persona>(),
            Chats=Array.Empty<ChatCard>(),Last=new Dictionary<string,Guid>()},true);
        var legacy=new ChatLibrary(new MemoryBook("voices",root),main.General);
        Pass(legacy.Voice==null&&rack.Resolve(legacy.Voice)==global,"2.1.0 index without voice bindings uses unchanged global choice");
        void Pick(PersonaEditor editor,Timbre voice){
            editor.VoiceChoice.SelectedIndex=1+rack.Choices.ToList().IndexOf(voice);
            Pass(editor.SelectedVoice?.Matches(voice)==true,"persona choice -> "+voice);
        }
        var preset=new PersonaEditor(library,rack,true,second);
        Pass(preset.Alias.IsReadOnly&&preset.Remove.Visibility==Visibility.Collapsed&&preset.SelectedVoice==null,
            "unchanged preset follows global voice without editing its personality");
        Pick(preset,v2);
        await preset.Preview();
        Pass(played.Single()==v2&&rack.Active==global&&library.VoiceFor(second)==null,"preview uses exact draft speaker without saving");
        preset.SaveChanges();preset.Close();
        Pass(library.Persona==original&&library.Voice==null&&library.VoiceFor(second)?.Matches(v2)==true,
            "save voice for inactive preset without switching chat");
        var duplicate=new PersonaEditor(library,rack,true,second);
        Pick(duplicate,local);
        duplicate.CopyPreset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pass(duplicate.SelectedVoice?.Matches(local)==true&&!duplicate.Alias.IsReadOnly&&library.VoiceFor(second)?.Matches(v2)==true,
            "copy preset keeps draft voice without mutating preset");
        duplicate.Close();
        var create=new PersonaEditor(library,rack,false,second);
        Pass(create.SelectedVoice?.Matches(v2)==true,"inherit preset voice");
        create.Templates.SelectedItem=original;
        Pass(create.SelectedVoice==null,"changing template resets unsaved speaker");
        Pick(create,v3);
        create.Alias.Text="Saffron";create.SaveChanges();create.Close();
        panel.ResetChat();
        var custom=library.Persona;
        library.New();library.Append(new("saved","answer",false,[]));
        var thread=library.Active!.Id;
        await panel.PresentReply("test",true);
        await panel.PresentReply("test",true,"party");
        await rack.Speak("route",route:true);
        library.Switch(second.Id);panel.ResetChat();
        await panel.PresentReply("test",true);
        library.Switch(original.Id);panel.ResetChat();
        await panel.PresentReply("test",true);
        Pass(played.SequenceEqual(new[]{v2,v3,v3,global,v2,global})&&rack.Active==global,
            "speech follows persona, including same-name Doubao versions; routes use global");
        library.Switch(custom.Id);panel.ResetChat();
        rack.Change(rack.Settings with{CloudChatOnly=true});
        await panel.PresentReply("test",true,"party");
        await panel.PresentReply("test",true,privateCommand:true);
        Pass(played.TakeLast(2).All(v=>v.Type!=Doubao.Type),"persona cannot override cue or private speech restrictions");
        var edit=new PersonaEditor(library,rack,true);
        Pick(edit,local);edit.SaveChanges();edit.Close();
        var restored=new ChatLibrary(new MemoryBook("voices",root),main.General);
        Pass(restored.Voice?.Matches(local)==true&&restored.Active?.Id==thread&&restored.VoiceFor(second)?.Matches(v2)==true,
            "preset and edited persona voices survive restart with original thread");
        var copy=new PersonaEditor(library,rack,false,custom);
        copy.SaveChanges();copy.Close();
        Pass(library.Voice?.Matches(local)==true&&library.Active==null,"clone inherits custom voice only, no chats");
        var cloned=library.Persona;
        library.DeletePersona();
        Pass(library.VoiceFor(cloned)==null&&library.VoiceFor(custom)?.Matches(local)==true,"deleting persona clears only its voice binding");
        var other=new ChatLibrary(new MemoryBook("different",root),main.General);
        Pass(other.VoiceFor(second)==null,"persona voices isolated by account");
        rack.Change(rack.Settings with{Selected=v3,Extras=[v3]});
        rack.Change(rack.Settings with{Clips=new(){["fixture"]=Path.Combine(root,"missing.wav")}});
        var clipError=await rack.Speak("preview","fixture",preview:true,voice:library.Voice);
        Pass(clipError==Ui.T("提示音试听失败，请检查文件和输出设备。"),"cue preview reaches the clip even without a matching speaker");
        var missing=new PersonaEditor(library,rack,true,second);
        Pass(!missing.PlayVoice.IsEnabled&&missing.SelectedVoice?.Matches(v2)==true,"unavailable binding shown, not silently replaced");
        missing.SaveChanges();missing.Close();
        library.Switch(second.Id);panel.ResetChat();
        await panel.PresentReply("missing pack",true);
        Pass(played.Last().Type!=Doubao.Type&&library.Voice?.Matches(v2)==true,"unavailable voice falls back locally rather than to paid global voice");
        var reset=new PersonaEditor(library,rack,true,second);
        reset.VoiceChoice.SelectedIndex=0;reset.SaveChanges();reset.Close();
        await panel.PresentReply("use global",true);
        Pass(played.Last()==v3&&library.Voice==null,"reset to global removes override");
        panel.Finish();
        if(Path.GetDirectoryName(root)!=Path.GetFullPath("obj"))throw new InvalidDataException();
        Directory.Delete(root,true);
    }

    static void DemoLibrary(MainWindow main,CompanionPanel panel,string suffix)
    {
        var library=panel.Library!;
        var template=library.All.First(p=>p.Id=="scout");
        library.SavePersona("DraftTest","style","hi",false);
        var inactive=library.Persona;
        library.Switch("star");library.Enable(false);panel.ResetChat();
        panel.Line("test","temporary message");panel.Draft.Text="draft";
        int before=panel.Chat.Children.Count;
        library.DeletePersona(inactive);panel.SyncAfterEditor();
        Pass(panel.Draft.Text=="draft"&&before==panel.Chat.Children.Count,"inactive deletion preserves temporary chat "+suffix);
        library.Enable(true);
        main.Mode.SelectedIndex=1;
        Pass(panel.Draft.Text=="","mode change clears the previous draft "+suffix);
        main.Mode.SelectedIndex=0;
        main.Games.ItemsSource=new[]{"Demo  ·  Minecraft"};main.Games.SelectedIndex=0;
        PersonaGroup Group(string id)=>main.PersonaGroups.Children.OfType<PersonaGroup>().Single(x=>x.Profile.Id==id);
        void Click(Button b)=>b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Button Row(ChatCard card)=>Group(card.PersonaId).ThreadRows.Children.OfType<Button>().Single(b=>Equals(b.Tag,card.Id));
        for(int i=0;i<5;i++)Click(Group("coach").Compose);
        var old=library.List.Last();
        Click((Button)Group("coach").ThreadRows.Children[^1]);
        Click(Row(old));
        Click((Button)Group("coach").ThreadRows.Children[^1]);
        Pass(library.Active==old&&Row(old).Tag!=null&&Group("coach").ThreadRows.Children.Count==5,"show more and collapse keeping selected thread visible "+suffix);
        Click(Group("coach").Toggle);
        Click(Group("star").Compose);
        panel.RecordExchange(Ui.Pick("这周一起玩的游戏","Games for the weekend"),"Demo",false);
        var weekend=library.Active!;
        Click(Group("star").Compose);
        panel.RecordExchange(Ui.Pick("双人联机计划","Co-op plans"),"Demo",false);
        Click(Group("scout").Pick);
        Pass(library.Persona.Id=="scout"&&!library.List.Any()&&Group("star").ThreadRows.Children.Count==2,"sidebar switches persona with other threads visible "+suffix);
        Click(Group("star").Toggle);
        Pass(Group("star").ThreadRows.Children.Count==0&&library.Persona.Id=="scout","collapse does not change persona "+suffix);
        Click(Group("star").Toggle);
        Click(Row(weekend));
        Pass(library.Active?.Id==weekend.Id,"open thread directly in a different group "+suffix);
        var dialog=new PersonaEditor(library,panel.VoicesForEditor,false,template);
        dialog.Templates.SelectedItem=library.All.First(p=>p.Id=="coach");
        Pass(dialog.Prompt.Text==((Persona)dialog.Templates.SelectedItem).Style,"template picker populates the editor "+suffix);
        dialog.Templates.SelectedItem=template;
        dialog.Alias.Text=Ui.Pick("阿岚 · 建筑搭档","Lan · Builder");
        dialog.Prompt.Text=Ui.Pick("擅长生存建造的探索向导。根据我手头的材料给建议，一次只讲一步。遇到解谜先给线索，等我追问再说答案。","A survival building guide. Work with the materials I have and explain one step at a time. Offer hints first, then the full solution if I ask.");
        dialog.Greeting.Text=Ui.Pick("这次准备把家建在哪儿？","Where shall we build our base this time?");
        var speaker=panel.VoicesForEditor.Choices.ToList().IndexOf(LocalTts.Kokoro.Presets[4]);
        if(speaker>=0)dialog.VoiceChoice.SelectedIndex=speaker+1;
        Render(dialog.Board,590,652,"persona"+suffix);
        dialog.Close();
        Click(Group("scout").Compose);
        panel.RecordExchange(Ui.Pick("雪山小屋怎么选址？","Picking a cabin site"),Ui.Pick("找块靠水的平地。","Try a flat spot near water."),true);
        var first=library.Active!;
        Click(Group("scout").Compose);
        panel.RecordExchange(Ui.Pick("第一晚要准备什么？","First night essentials"),Ui.Pick("先备好木头和火把。","Start with wood and torches."),false);
        main.FilterTitle.Text=first.Title;
        Pass(main.PersonaGroups.Children.Count==1&&Group("scout").ThreadRows.Children.Count==1,"filter nested threads "+suffix);
        Click(Row(first));
        Pass(library.Active?.Id==first.Id&&panel.ThreadTitle.Text.Contains(first.Title)&&panel.Chat.Children.Count==2,
            "sidebar replays a voice exchange, without TTS "+suffix);
        Click(Group("scout").Compose);
        panel.RecordExchange(Ui.Pick("建下界传送门需要什么？","Nether portal materials"),"Demo",false);
        Pass(library.List.Count()==3&&Group("scout").ThreadRows.Children.Count==3&&Row(library.Active!).Content!=null,"multiple chats under one persona "+suffix);
    }
}
