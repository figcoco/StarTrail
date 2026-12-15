using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace StarTrail;

static partial class Verify
{
    public static async Task VoiceSamples(bool meloOnly=false)
    {
        Directory.CreateDirectory("obj/voices");
        var seen=new HashSet<string>();
        File.WriteAllText("obj/voices.log","");
        foreach(var voice in LocalTts.Packs.Where(x=>!meloOnly||x==LocalTts.Melo))
        foreach(var preset in voice.Presets){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            var bytes=await VoiceRack.Audio(preset,"","我在呢。先去营地交任务，还是等队友一起出发？",default);
            long elapsed=timer.ElapsedMilliseconds;
            using var wave=new WaveFileReader(new MemoryStream(bytes));
            var data=new float[wave.SampleCount];
            var n=wave.ToSampleProvider().Read(data,0,data.Length);
            if(wave.TotalTime.TotalSeconds is <2 or >15||n!=data.Length||data.Max()<.05f||!seen.Add(Convert.ToHexString(SHA256.HashData(bytes))))
                throw new InvalidDataException(preset.Name);
            var label=preset.Name.Split(' ')[0];
            File.WriteAllBytes($"obj/voices/{label}.wav",bytes);
            int quiet=0,longest=0;
            foreach(var sample in data){
                if(Math.Abs(sample)>.005f)quiet=0;
                else longest=Math.Max(longest,++quiet);
            }
            int gap=longest*1000/voice.Rate;
            if(voice==LocalTts.Melo&&gap>=500)throw new InvalidDataException("MeloTTS demo has excessive silence");
            File.AppendAllText("obj/voices.log",$"{preset.Name} : {wave.TotalTime.TotalSeconds:F2}s / one WAV {elapsed}ms / longest quiet {gap}ms{Environment.NewLine}");
            if(voice==LocalTts.Melo){
                var replies=new[]{
                    "我在呢。先去营地交任务，还是等队友一起出发？",
                    "你现在在希尔斯布莱德丘陵，坐标五十一点一，五十八点九。可以先去南海镇交任务，再等队友集合。"
                };
                foreach(var reply in replies){
                    timer.Restart();
                    var warm=await VoiceRack.Audio(preset,"",reply,default);
                    long rendered=timer.ElapsedMilliseconds;
                    using var check=new WaveFileReader(new MemoryStream(warm));
                    if(check.TotalTime.TotalSeconds<reply.Length*.095||check.WaveFormat.SampleRate!=voice.Rate)
                        throw new InvalidDataException("incomplete full response");
                    File.AppendAllText("obj/voices.log",$"Melo warm {reply.Length} chars: {rendered}ms for {check.TotalTime.TotalSeconds:F2}s{Environment.NewLine}");
                    if(reply==replies[^1])File.WriteAllBytes("obj/melo-reply.wav",warm);
                }
            }
        }
    }
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")]static extern int GetStyle(nint h,int n);
    static void Icon()
    {
        var image=(DrawingImage)Application.Current.FindResource("Compass");
        DrawingVisual visual=new();
        using(var dc=visual.RenderOpen()) dc.DrawImage(image,new Rect(0,0,128,128));
        var surface=new RenderTargetBitmap(128,128,96,96,PixelFormats.Pbgra32);
        surface.Render(visual);
        var png=new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(surface));
        using var bytes=new MemoryStream();
        png.Save(bytes);
        using var w=new BinaryWriter(File.Create("obj/StarTrail.ico"));
        w.Write(new byte[]{0,0,1,0,1,0,128,128,0,0,1,0,32,0});w.Write((int)bytes.Length);w.Write(22);w.Write(bytes.ToArray());
    }
    static void Pass(bool ok,string name)
    {
        if(!ok)throw new InvalidOperationException(name);
        File.AppendAllText("obj/verify.log","PASS  "+name+"\n");
    }
    static void Reject(Action a,string name)
    {
        try{a();}catch(Notice){Pass(true,name);return;}
        throw new Exception("accepted "+name);
    }
    static void Render(FrameworkElement element,int w,int h,string name)
    {
        element.Measure(new Size(w,h));element.Arrange(new Rect(0,0,w,h));element.UpdateLayout();
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        var enc=new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bitmap));
        using var output=File.Create("obj/"+name+".png");
        enc.Save(output);
    }
    static async Task VerifyAuth()
    {
        using var rsa=RSA.Create(2048);var key=rsa.ExportParameters(false);
        static string Enc(byte[] src)=>Convert.ToBase64String(src).TrimEnd('=').Replace('+','-').Replace('/','_');
        var keys=JsonSerializer.SerializeToElement(new {keys=new[]{ new {kty="RSA",kid="selftest",n=Enc(key.Modulus!),e=Enc(key.Exponent!)}}});
        var header=Enc(JsonSerializer.SerializeToUtf8Bytes(new {alg="RS256",kid="selftest"}));
        var body=Enc(JsonSerializer.SerializeToUtf8Bytes(new {iss=Subscription.Auth,sub="ok",aud="fixture",exp=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+180,nonce="n"}));
        string head=header+"."+body;
        string token=head+"."+Enc(rsa.SignData(Encoding.ASCII.GetBytes(head),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
        Pass(Subscription.Validate(token,keys,"fixture","n").Sub=="ok","OIDC signed verification");
        Reject(()=>Subscription.Validate(token,keys,"bad","n"),"reject foreign client");
        Reject(()=>Subscription.Validate(token,keys,"fixture","wrong"),"reject nonce");
        Reject(()=>Subscription.Validate(head+"."+Enc(new byte[256]),keys,"fixture","n"),"reject altered signature");
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        var path="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port+"/auth/callback";
        using var stop=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var wait=Subscription.WaitForBrowser(listener,path,"n","dynamic_agent_client",stop.Token);
        using var http=new HttpClient(new HttpClientHandler{UseProxy=false});
        using var result=await http.GetAsync(path+"?state=n&code=abc&client_id=mock",stop.Token);
        Pass(await wait==("abc","mock"),"loopback authorization callback");
    }
    static async Task<FrameData> TestState()
    {
        var frame=new FrameData(File.ReadAllBytes("obj/state.bgra"),800,440);
        var s=frame.Decode()!;
        Pass(s is {Ready:true,Party:"M",State:{Class:"战士",Size:2,Xp:27,Hp:70,Power:43,Logged:3}} &&
            s.Steps.Select(q=>q.Phase).SequenceEqual(new[]{"W","T","X","P"}) && s.Steps[0].Progress==60,"ST2 live state + raw log in original order");
        var pages=new StatePages();
        var frames=File.ReadAllText("obj/pages.txt").Split("\n--\n").Select(Scene.Parse).ToArray();
        var first=pages.Accept(frames[0],100);
        Pass(!first.Ready && frames.Length>1,"partial state pending");
        var m=new Model("mock","mock",true);
        Reject(()=>Advisor.Payload(m,first,"","",null),"partial log never uploaded");
        Pass(GameAgent.Describe(first,"old").Contains(first.Summary)&&!GameAgent.Describe(first,"old").Contains("old")&&
            !GameAgent.Describe(first,"old").Contains('#'),"tool reports current coordinates but hides partial quests and old plan");
        var combined=first;
        for(int i=1;i<frames.Length;i++)combined=pages.Accept(frames[i],100+6*i);
        Pass(combined.Ready && combined.Steps.Count==25 && combined.Steps.Last().Id==125,"25 quests reconstructed");
        Pass(!pages.Accept(frames[^1],200).Ready,"stale batch expired");
        var next=frames[0] with {State=frames[0].State! with {Epoch="323-9"}};
        Pass(pages.Accept(next,202).Steps.Count==frames[0].Steps.Count,"epoch separation");
        var nav=new Navigator();
        nav.Observe(s);nav.Observe(s);
        Pass(nav.Deviation==null && nav.Display().Source=="状态插件","no preset quest plan, initial debounce");
        nav.Observe(s);
        Pass(nav.Deviation=="初次规划","auto requests initial decision after confirmation");
        var payload=JsonSerializer.SerializeToElement(Advisor.Payload(m,s,"少绕路",nav.Deviation!,null));
        Pass(payload.GetProperty("instructions").GetString()!.Contains("独立决定") && !payload.ToString().Contains("input_image") &&
             payload.GetProperty("input")[0].GetProperty("content")[0].GetProperty("text").GetString()!.Contains("#501"),"ST2 raw text only");
        string reply="{\"action\":\"先交再接\",\"order\":[102,501,101],\"why\":\"顺路\"}";
        string data="data: "+JsonSerializer.Serialize(new {type="response.output_text.delta",delta=reply})+"\n\ndata: {\"type\":\"response.completed\",\"response\":{}}\n\n";
        var result=await Advisor.Consume(new MemoryStream(Encoding.UTF8.GetBytes(data)),s,default);
        nav.Apply(s,result.Advice);
        Pass(nav.Display().Head==s.Steps[1].Title && nav.Display().Detail.Contains("先交再接"),"decision from simulated SSE shown in HUD");
        for(int i=0;i<6;i++)nav.Observe(s with {Revision=20+i,X="38.2",State=s.State! with {Hp=10+i}});
        Pass(nav.Deviation==null && nav.Display().Source=="AI 判断","movement and HP do not trigger AI");
        var carry=s with {Steps=[s.Steps[0],s.Steps[2],s.Steps[3]],State=s.State! with {Epoch="123456-9",Count=3,Logged=2}};
        for(int i=0;i<4;i++)nav.Observe(carry);
        Pass(nav.Display().Head==s.Steps[3].Title && !nav.Display().Detail.Contains("先交再接") && nav.Deviation==null,"advance to still valid second AI choice without a call");
        nav.Reset();nav.Observe(s);nav.Apply(s,result.Advice);
        for(int i=0;i<3;i++)nav.Observe(s with {X="95.0"});
        Pass(nav.Deviation=="持续远离当前任务的地图导航点","significant map drift with native waypoint");
        nav.Reset();nav.Observe(s);nav.Apply(s,result.Advice);
        Reject(()=>Advisor.Parse(reply.Replace("102","103"),s),"failed quest rejected");
        Reject(()=>Advisor.Parse(reply.Replace("102","999"),s),"invented quest rejected");
        Reject(()=>Advisor.Parse(reply.Replace("102,501","501,102"),s with {Free=0}),"no pickup without space");
        var empty=Scene.Parse(File.ReadAllText("obj/empty.txt"));
        Pass(empty.State?.Hp==null && empty.Steps.Count==0 && Advisor.Parse(reply.Replace("102,501,101",""),empty).Order.Length==0,"empty log supports non-quest guidance");
        for(int i=0;i<4;i++)nav.Observe(empty);
        Pass(nav.Deviation==null,"combat suppresses auto");
        Reject(()=>nav.Apply(s,result.Advice),"old state ignored");
        var idle=empty with {State=empty.State! with {Flag="N"}};
        for(int i=0;i<3;i++)nav.Observe(idle);
        Pass(nav.Deviation!=null,"changed roster requests new plan");
        return frame;
    }
    static MicBuffer SimulateMic(byte[] wave,float gain=1f,bool background=false,bool longWait=false,bool interrupt=false)
    {
        using var pcm=new WaveFileReader(new MemoryStream(wave,false));
        var resampled=new WdlResamplingSampleProvider(pcm.ToSampleProvider(),16000);
        var format=new SampleToWaveProvider16(new VolumeSampleProvider(resampled){Volume=gain});
        var chunk=new byte[1600];
        var recorded=new MicBuffer(longWait,interrupt||background?new PlaybackReference():null);
        if(longWait){
            for(int i=0;i<1200&&!recorded.Finished;i++)recorded.Push(chunk);
            Pass(!recorded.Finished&&!recorded.Started,"60 seconds of silence neither submits nor times out in hold mode");
        }
        int clock=0;
        var noise=new Random(78);
        void Push(int n){
            if(background){
                var data=MemoryMarshal.Cast<byte,short>(chunk.AsSpan(0,n));
                for(int k=0;k<data.Length;k++){
                    int value=(int)(data[k]+95*Math.Sin(clock++*Math.PI*2*180/16000)+noise.Next(-120,121));
                    data[k]=(short)Math.Clamp(value,short.MinValue,short.MaxValue);
                }
            }
            recorded.Push(chunk.AsSpan(0,n));
            if(recorded.Monitoring&&recorded.Started)recorded.EndPlayback();
        }
        for(int i=0;i<(background?36:6);i++){Array.Clear(chunk);Push(chunk.Length);}
        if(background&&!interrupt)recorded.EndPlayback(); // soft follow-up after speech ends
        while(!recorded.Finished&&format.Read(chunk,0,chunk.Length) is int n&&n>0)Push(n);
        for(int i=0;i<140&&!recorded.Finished;i++){Array.Clear(chunk);Push(chunk.Length);}
        if(!recorded.Finished||!recorded.Started||recorded.Problem!=null)throw new InvalidOperationException("no utterance");
        return recorded;
    }
    internal static async Task Transcripts()
    {
        Directory.CreateDirectory("obj");
        var rack=new VoiceRack(true);
        string[] lines=["我现在三十三级了，骑马去哪里交任务比较快","背包只剩两个格子，附近有没有商人",
            "我朋友一会儿上线，先陪我聊聊天吧","先把这两个任务做完再去打副本","我们去希尔斯布莱德丘陵做任务吧",
            "这条路要跑多久，我想先去学技能","帮我记住我不喜欢打精英怪","你觉得我应该换一把武器吗"];
        var ear=new LocalEar(MandarinAsr.Present(MandarinAsr.Bundled)?null:"obj/sense");
        var dir="obj/bench-fixtures";
        Directory.CreateDirectory(dir);
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(130));
        using var log=new StreamWriter("obj/transcripts.log",false,Encoding.UTF8){AutoFlush=true};
        log.WriteLine(ear.EngineName);
        int errors=0,total=0,held=0;
        for(int i=0;i<=lines.Length;i++){
            var file=i==lines.Length?"obj/sense/zh.wav":Path.Combine(dir,$"line{i}.wav");
            if(!File.Exists(file)){
                if(i==lines.Length)break;
                File.WriteAllBytes(file,await VoiceRack.WindowsAudio(rack.Builtin[i%rack.Builtin.Count],lines[i],timeout.Token));
            }
            using var recorded=SimulateMic(File.ReadAllBytes(file),1);
            var done=new TaskCompletionSource<(string?,string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var stream=recorded.Wave();
            var watch=System.Diagnostics.Stopwatch.StartNew();
            ear.Listen((text,msg)=>done.TrySetResult((text,msg)),false,stream);
            var (text,status)=await done.Task.WaitAsync(timeout.Token);
            log.WriteLine($"{i}: {text} {status??"ok"} {watch.ElapsedMilliseconds}ms");
            if(i==lines.Length)continue;
            string norm(string s)=>Regex.Replace(s,@"[\s\p{P}]+","").Replace("33","三十三");
            string a=norm(lines[i]),b=norm(text??"");
            var cost=Enumerable.Range(0,b.Length+1).ToArray();
            for(int row=1;row<=a.Length;row++){
                int prev=cost[0];cost[0]=row;
                for(int col=1;col<=b.Length;col++){
                    int old=cost[col];
                    cost[col]=Math.Min(Math.Min(old,cost[col-1])+1,prev+(a[row-1]==b[col-1]?0:1));prev=old;
                }
            }
            errors+=cost[^1];total+=a.Length;
            if(status!=null)held++;
        }
        log.WriteLine($"8 TTS samples: {errors}/{total} edits, held {held}");
        if(total==0||errors*5>total||held>1)throw new InvalidOperationException("Open-vocabulary Mandarin regression");
    }
    static bool FanOnly()
    {
        using var mic=new MicBuffer();
        var noise=new Random(729);
        byte[] frame=new byte[1600];
        for(int block=0;block<300&&!mic.Finished;block++){
            var data=MemoryMarshal.Cast<byte,short>(frame);
            for(int i=0;i<data.Length;i++)
                data[i]=(short)(145*Math.Sin((block*800+i)*Math.PI*2*180/16000)+noise.Next(-180,181));
            mic.Push(frame);
        }
        File.AppendAllText("obj/input-test.log",$"simulated fan only: peak {mic.Highest}, speech detected={mic.Started}, ended={mic.Finished}\n");
        return !mic.Started&&mic.Finished;
    }
    internal static async Task CheckInput()
    {
        Directory.CreateDirectory("obj");
        File.WriteAllText("obj/input-test.log","");
        var rack=new VoiceRack(true);
        if(rack.Builtin.Count==0)throw new Notice("需要本地中文语音来生成测试样本。");
        var ear=new LocalEar(MandarinAsr.Present(MandarinAsr.Bundled)?null:"obj/sense");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        bool passed=true;
        foreach(var line in new[]{"今天我们一起去哪里升级","星径，我现在多少级了","我现在多少级了","星径","接下来去哪里升级比较快","你好","能听到我说话吗","记住我喜欢双人升级"}){
            var wave=await VoiceRack.WindowsAudio(rack.Builtin[0],line,timeout.Token);
            bool testInterrupt=line is "能听到我说话吗" or "星径，我现在多少级了";
            foreach(var mode in testInterrupt?new[]{"first","follow","interrupt"}:new[]{"first","follow"}){
                bool next=mode!="first";
                using var recorded=SimulateMic(wave,mode=="follow" ? .15f : 1,next&&ear.Enhanced,interrupt:mode=="interrupt");
                using var stream=recorded.Wave();
                var done=new TaskCompletionSource<(string?,string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
                ear.Listen((text,msg)=>done.TrySetResult((text,msg)),next,stream);
                var (text,status)=await done.Task.WaitAsync(timeout.Token);
                File.AppendAllText("obj/input-test.log",$"{line} / {mode} / peak={recorded.Highest}: {text} {status}\n");
                if(line is "星径，我现在多少级了" or "能听到我说话吗")
                    passed&=status==null&&text?.Replace(" ","").Contains(line.Contains("级")?"多少级":"听到我说话")==true;
                if(next&&ear.Enhanced&&line=="能听到我说话吗")
                    passed&=text?.TrimStart().StartsWith("能听到")==true;
            }
        }
        if(!passed)throw new InvalidOperationException("common Mandarin utterance lost");
        if(!FanOnly())throw new InvalidOperationException("steady noise started a turn");
        if(ear.Enhanced)await CompanionPanel.VerifyThinkingPause(ear,rack.Builtin[0]);
    }
    public static async Task LiveDatabase()
    {
        Directory.CreateDirectory("obj");
        var item=await WowDatabase.Lookup(new("item","旋风之斧"),default);
        var talents=await WowDatabase.Lookup(new("talents","战士",33,"武器"),default);
        File.WriteAllText("obj/lookup.log",item.Url+"\n"+item.Text+"\n"+talents.Url+"\n"+talents.Text);
        if(item.Url!="https://wuxianwow.com/item/6975"||!item.Text.Contains("旋风之斧")||
           talents.Url!="https://wuxianwow.com/talents/1"||!talents.Text.Contains("33级")||!talents.Text.Contains("武器"))
            throw new InvalidDataException("Live database contract changed or unavailable. See obj/lookup.log.");
    }
    static async Task AgentTests(FrameData frame)
    {
        var scene=frame.Decode()!;
        var question=Advisor.Conversation(new("fixture","fixture",true),null,"练级","","","","星径，你能看到我在哪吗？");
        var access=ToolAccess.ForTurn(new(AllowDatabase:false),true,false,"我在哪");
        Pass(access==new ToolAccess(true,true)&&!ToolAccess.ForTurn(new(),true,true,"看图").Any&&
            !ToolAccess.ForTurn(new(),false,false,"看看").Image&&!ToolAccess.ForTurn(new(),true,false,"不用截图，我在哪").Image&&
            !ToolAccess.ForTurn(new(AllowImage:false),true,false,"别读状态，不要联网").Any,"permission gates for automatic, text-only and explicit opt-out");
        const string state=GameAgent.State,photo=GameAgent.Image;
        static JsonElement Call(string name,string id="a",string space="startrail",string args="{}")=>
            JsonSerializer.SerializeToElement(new{type="function_call",@namespace=space,call_id=id,name,arguments=args});
        static MemoryStream Line(object item)=>new(Encoding.UTF8.GetBytes("data: "+JsonSerializer.Serialize(item)+"\n\n"));
        var reasoning=new{type="reasoning",encrypted_content="fixture",summary=Array.Empty<string>()};
        var first=await Advisor.ReadTurn(Line(new{type="response.completed",response=new{output=new object[]{reasoning,Call(state)},usage=new{total_tokens=5}}}),default);
        using var events=Line(new{type="response.output_item.done",output_index=0,item=Call(photo,"b")});
        using var done=Line(new{type="response.completed",response=new{usage=new{total_tokens=8}}});
        var second=await Advisor.ReadTurn(new MemoryStream([..events.ToArray(),..done.ToArray()]),default);
        var end=new ChatTurn("看到啦。",17,[]);
        var requests=new List<JsonElement>();
        var captures=new List<string>();
        var queue=new Queue<ChatTurn>();
        async Task<ChatTurn> Send(object payload,CancellationToken token)
        {
            using var content=System.Net.Http.Json.JsonContent.Create(payload);
            requests.Add(JsonSerializer.Deserialize<JsonElement>(await content.ReadAsByteArrayAsync(token)));
            return queue.Dequeue();
        }
        Task<GameObservation> Observe(string name,CancellationToken token)
        {
            captures.Add(name);
            return Task.FromResult(name==photo?new GameObservation("截图",FrameData.Jpeg(frame.Preview(true))):new(GameAgent.Describe(scene,"")));
        }
        queue.Enqueue(first);queue.Enqueue(second);queue.Enqueue(end);
        var result=await GameAgent.Run(question,access,Send,Observe,default);
        var tools=requests[0].GetProperty("tools")[0];
        var afterState=requests[1].GetProperty("input").EnumerateArray().ToArray();
        var all=requests[2].GetProperty("input").EnumerateArray().ToArray();
        Pass(result==("看到啦。",30)&&captures.SequenceEqual([state,photo])&&requests.Count==3&&question.input.Count==1,"agent tool loop, isolated history and total tokens");
        Pass(tools.Str("type")=="namespace"&&tools.Str("name")=="startrail"&&tools.GetProperty("tools").GetArrayLength()==2&&
            requests[0].GetProperty("include")[0].GetString()=="reasoning.encrypted_content"&&!requests[0].ToString().Contains("input_image")&&
            requests.All(j=>j.GetProperty("stream").GetBoolean()&&!j.GetProperty("store").GetBoolean()),"namespaced tools, no capture in initial prompt");
        Pass(afterState[1].Str("encrypted_content")=="fixture"&&afterState.Last().Str("call_id")=="a"&&afterState.Last().Str("output").Contains(scene.Summary)&&
            !requests[1].ToString().Contains("input_image")&&requests[1].GetProperty("tools")[0].GetProperty("tools").GetArrayLength()==1,"reasoning replay, real state text, no screenshot");
        var output=all.Last().GetProperty("output");
        Pass(all.Last().Str("call_id")=="b"&&output[1].Str("type")=="input_image"&&output[1].Str("image_url").StartsWith("data:image/jpeg;base64,")&&
            !requests[2].TryGetProperty("tools",out _),"image result linked to function, no more tool calls");
        captures.Clear();requests.Clear();queue.Enqueue(end);
        await GameAgent.Run(question,access,Send,Observe,default);
        Pass(requests.Count==1&&captures.Count==0&&!requests[0].ToString().Contains("input_image"),"plain chat makes no observations and reuses no images");
        queue.Enqueue(first);queue.Enqueue(end);
        await GameAgent.Run(question,access,Send,Observe,default);
        Pass(captures.SequenceEqual([state]),"location can be answered without a picture");
        captures.Clear();
        foreach(var call in new[]{Call("other"),Call(photo),Call(state,"a","wrong"),Call(state,args:"{\"path\":1}")}){
            queue.Enqueue(new("",1,[call]));
            try{await GameAgent.Run(question,new(true,false),Send,Observe,default);throw new Exception("bad call accepted");}
            catch(Notice){}
        }
        Pass(captures.Count==0,"foreign, disabled and parameterized tools never executed");
        queue.Enqueue(first);queue.Enqueue(first);
        try{await GameAgent.Run(question,access,Send,Observe,default);throw new Exception("duplicate call accepted");}
        catch(Notice){Pass(captures.SequenceEqual([state]),"duplicate observation blocked");}
        captures.Clear();requests.Clear();
        queue.Enqueue(new("{\"call\":\"capture_game_window\"}",4,[]));queue.Enqueue(end);
        Task<ChatTurn> Compat(object request,CancellationToken ct)=>request is AgentPrompt?throw new ToolProtocolError():Send(request,ct);
        var fallback=await GameAgent.Run(question,access,Compat,Observe,default);
        Pass(fallback.Tokens==21&&captures.SequenceEqual([photo])&&requests.Last().ToString().Contains("input_image"),"older route prompt fallback");
        using var cancelled=new CancellationTokenSource();
        cancelled.Cancel();
        try{await GameAgent.Run(question,access,Send,Observe,cancelled.Token);throw new Exception("cancellation ignored");}
        catch(OperationCanceledException){Pass(requests.Count==2,"cancel before tool send");}
        var db=ToolAccess.ForTurn(new(),false,false,"我这个等级的天赋怎么点？");
        Pass(db.Lookups==2&&!db.Image&&ToolAccess.ForTurn(new(),true,false,"不要查数据库").Lookups==0&&
            ToolAccess.ForTurn(new(),true,false,"no web search").Lookups==0,"database independent of vision, Chinese and English opt-out");
        Pass(!ToolAccess.ForTurn(new(),true,false,"Don't read game state, no screenshot and do not use the database").Any,"English per-turn tool opt-out");
        Pass(new[]{"Only read the game state.","Only read game state","Only use my state","只读我的游戏状态"}.All(text=>
            ToolAccess.ForTurn(new(),true,false,text)==new ToolAccess(true,false)),"state-only requests disable both screenshot and external lookup");
        var queries=new List<WowQuery>();
        Task<GameObservation> Lookup(WowQuery q,CancellationToken token){
            queries.Add(q);return Task.FromResult(new GameObservation("test-db-answer"));
        }
        var gear=Call(WowQuery.Search,"gear",args:"""{"kind":"item","query":"旋风之斧"}""");
        var tree=Call(WowQuery.Talents,"tree",args:"""{"class":"战士","level":33,"tree":"武器"}""");
        requests.Clear();captures.Clear();
        queue.Enqueue(first);queue.Enqueue(new("",2,[tree,gear]));queue.Enqueue(end);
        await GameAgent.Run(question,db,Send,Observe,default,Lookup);
        Pass(captures.SequenceEqual([state])&&queries.SequenceEqual([new WowQuery("talents","战士",33,"武器"),new WowQuery("item","旋风之斧")])&&
            requests.Last().ToString().Contains("test-db-answer")&&!requests.Last().TryGetProperty("tools",out _),"read state, query talents & gear, then stop tools");
        queue.Enqueue(new("""{"call":"search_wow","kind":"item","query":"6975"}""",1,[]));queue.Enqueue(end);
        await GameAgent.Run(question,db,Compat,Observe,default,Lookup);
        Pass(queries.Last().Query=="6975","compatibility database call");
        foreach(var args in new[]{"""{"kind":"item","query":"https://example.com"}""","""{"kind":"item","query":"abc","extra":1}""","""{"kind":"report_issue","query":"abc"}"""})
            Reject(()=>WowQuery.Parse(WowQuery.Search,args),"only allow-listed game fields and no URLs");
        Reject(()=>WowQuery.Parse(WowQuery.Talents,"""{"class":"战士","tree":"","level":99}"""),"reject invalid talent level");
        queue.Enqueue(new("",1,[gear,tree,Call(WowQuery.Search,"more",args:"""{"kind":"item","query":"123"}""")]));
        try{await GameAgent.Run(question,db,Send,Observe,default,Lookup);throw new Exception("too many queries accepted");}
        catch(Notice){Pass(queries.Count==3,"reject the entire oversized batch before sending");}
        Task<JsonElement> FakeRpc(string name,object args,CancellationToken token)=>Task.FromResult(name switch{
            "search"=>JsonSerializer.SerializeToElement(new{outcome="ok",results=new[]{new{id="item:42",title="示例"}}}),
            "fetch"=>JsonSerializer.SerializeToElement(new{outcome="ok",id="item:42",title="示例",text="任务奖励",metadata=new{req_level=20},url="https://example.com"}),
            _=>throw new HttpRequestException()
        });
        var testItem=await WowDatabase.Lookup(new("item","示例"),default,FakeRpc);
        var offline=await WowDatabase.Lookup(new("talents","战士"),default,FakeRpc);
        Pass(testItem.Url=="https://wuxianwow.com/item/42"&&testItem.Text.Contains("req_level=20")&&offline.Url==null,"local source links, item details and offline fallback");
    }
    static async Task SpeechTimingTests(MainWindow parent)
    {
        const string answer="我在呢。先去营地交任务，还是等队友一起出发？然后回南海镇，坐标 51.1，58.9。";
        var ready=new TaskCompletionSource<Action<TimeSpan>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renders=new List<string>();
        var voice=new VoiceRack(async (_,_,text,started,ct)=>{
            renders.Add(text);
            ready.TrySetResult(started);
            await finish.Task.WaitAsync(TimeSpan.FromSeconds(5));
        });
        if(voice.Active==null)voice.Builtin.Add(new("fixture","Windows"));
        var panel=new CompanionPanel(parent,voice);
        var pending=panel.PresentReply(answer,true);
        var play=await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Pass(renders.SequenceEqual([answer])&&!parent.CaptionText.Contains(answer)&&!pending.IsCompleted,
            "one whole answer delivered for synthesis; HUD does not reveal words early");
        play(TimeSpan.FromSeconds(12));
        for(int i=0;i<80&&!parent.CaptionText.Contains(answer);i++)await Task.Delay(10);
        Pass(parent.CaptionText.EndsWith(answer)&&!pending.IsCompleted,"overlay reveals full answer on playback start, not completion");
        finish.SetResult();
        Pass(await pending==null&&!voice.Busy,"single audio session released");
        ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        finish=new(TaskCreationOptions.RunContinuationsAsynchronously);
        var late=panel.PresentReply("不再播放的旧回复",true,"zone");
        var stale=await ready.Task.WaitAsync(TimeSpan.FromSeconds(3));
        panel.Stop();
        await panel.PresentReply("只显示文字",false);
        stale(TimeSpan.FromSeconds(1));finish.SetResult();await late;
        Pass(parent.CaptionText.EndsWith("只显示文字")&&renders.Count==2,"text-only is immediate and cancelled event never overwrites it");
        panel.Finish();
        var failed=new VoiceRack((_,_,_,_,_)=>throw new Notice("模拟输出失败"));
        failed.Change(failed.Settings with{Selected=new("fixture","Windows")});
        var silent=new CompanionPanel(parent,failed);
        Pass(await silent.PresentReply(answer,true)=="模拟输出失败"&&parent.CaptionText.EndsWith(answer),"retain answer if audio fails before first sample");
        silent.Finish();
        var original=new VoiceSettings(Selected:Doubao.Presets3[0],InputName:"fixture",CloudChatOnly:true);
        var upgraded=VoiceRack.WithDefault(original,true);
        var picked=upgraded with{Selected=LocalTts.Kokoro.Presets[3]};
        Pass(upgraded.Selected==null&&upgraded.MeloDefaultApplied&&upgraded.InputName=="fixture"&&upgraded.CloudChatOnly&&
            VoiceRack.WithDefault(original,false)==original&&VoiceRack.WithDefault(JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(picked))!,true)==picked,
            "Melo is applied once, without losing preferences or overriding later voice changes");
    }
    static async Task LevelTests(MainWindow parent)
    {
        var defaults=JsonSerializer.Deserialize<VoiceSettings>("{}")!;
        Pass(defaults is {InputGain:100,PlaybackVolume:100,AutoLevel:true},"existing profiles keep original mic and output levels");
        var rack=new VoiceRack((_,_,_,_,_)=>throw new Exception("muted output requested synthesis"));
        rack.Builtin.Add(new("test","Windows"));
        var panel=new CompanionPanel(parent,rack);
        panel.AutoLevel.IsChecked=false;
        panel.Gain.Value=175;panel.Volume.Value=37;
        var saved=JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!;
        Pass(saved is {InputGain:175,PlaybackVolume:37,AutoLevel:false}&&panel.GainLabel.Text=="175%"&&panel.VolumeLabel.Text=="37%",
            "level controls round-trip without a microphone");
        panel.Volume.Value=300;
        var boosted=JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!;
        Pass(panel.Volume.Maximum==AppVolume.MaxPercent&&panel.VolumeLabel.Text=="300%"&&
             boosted is {PlaybackVolume:300,InputGain:175,AutoLevel:false},"300% playback round-trips independently of mic gain");
        panel.Volume.Value=0;
        Pass(rack.Muted&&await rack.Speak("静音")==null&&(await rack.Speak("试听",preview:true))?.Contains("静音")==true,
            "muted speech skips synthesis including cloud preview");
        panel.ResetAudio.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pass(!rack.Muted&&rack.Settings is {InputGain:100,PlaybackVolume:100,AutoLevel:true}&&panel.AutoLevel.IsChecked==true,
            "level reset restores gain, normalization and output");
        panel.Finish();
        Reject(()=>new LocalEar{InputGain=0}.Listen((_,_)=>{}),"muted mic blocked before opening a device");
        static short[] Adjust(int percent,bool auto)
        {
            using var buffer=new MicBuffer();
            short[] input=[1000,-2000,12000,-12000];
            buffer.Push(System.Runtime.InteropServices.MemoryMarshal.AsBytes(input.AsSpan()),percent);
            using var stream=buffer.Wave(auto);
            using var reader=new WaveFileReader(stream);
            byte[] pcm=new byte[8];reader.ReadExactly(pcm);
            return System.Runtime.InteropServices.MemoryMarshal.Cast<byte,short>(pcm).ToArray();
        }
        Pass(Adjust(50,false).SequenceEqual(new short[]{500,-1000,6000,-6000})&&
            Adjust(300,false).SequenceEqual(new short[]{3000,-6000,32767,-32768})&&Adjust(100,true)[2]==20000,
            "PCM mic gain, saturating limits, optional normalization");
        short[] samples=[16384,16384,16384,4096,4096,-4096,16384,-16384,32767,-32768,4096];
        using var source=new RawSourceWaveStream(new MemoryStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray()),new WaveFormat(16000,16,1));
        int volume=100;
        var playback=new AppVolume(source.ToSampleProvider(),()=>volume).ToWaveProvider16();
        int ReadAt(int v){
            volume=v;
            var bytes=new byte[2];
            if(playback.Read(bytes,0,2)!=2)throw new Exception("short playback");
            return BitConverter.ToInt16(bytes);
        }
        Pass(ReadAt(100) is 16383 or 16384&&ReadAt(25) is 4095 or 4096&&ReadAt(0)==0,
            "one live playback stream follows per-buffer app volume");
        Pass(ReadAt(200) is 8191 or 8192&&ReadAt(300) is 12287 or 12288&&ReadAt(300) is -12287 or -12288,
            "quiet PCM samples receive 2x and 3x playback gain without changing polarity");
        int positive=ReadAt(300),negative=ReadAt(300),peak=ReadAt(300),trough=ReadAt(300);
        Pass(positive>28000&&negative== -positive&&peak>positive&&trough<negative&&ReadAt(400) is 12287 or 12288,
            "300% playback soft-limits loud peaks without flattening, wrapping or exceeding the gain limit");
    }
    static async Task PreviewTests(MainWindow parent)
    {
        var attempts=new List<string>();
        var played=new List<string>();
        var rendered=new List<Timbre>();
        bool denied=true;
        var rack=new VoiceRack(async (voice,_,_,started,ct)=>{
            attempts.Add(voice.Name);
            rendered.Add(voice);
            if(denied&&voice.Type==Doubao.Type){
                using var response=new HttpResponseMessage(HttpStatusCode.Forbidden){
                    Content=new StringContent("""{"message":"resource ID seed-tts-2.0 is not granted to fixture-secret"}""")};
                await Doubao.Receive(response,ct,Doubao.IsV3(voice));
            }
            started(TimeSpan.FromSeconds(1));played.Add(voice.Name);
        });
        if(rack.Builtin.Count==0)rack.Builtin.Add(new("本机","Windows"));
        var panel=new CompanionPanel(parent,rack);
        panel.Voices.ItemsSource=Doubao.All;
        var pair=new[]{Doubao.Presets[0],Doubao.Presets[4]};
        foreach(var voice in pair){
            panel.Voices.SelectedItem=voice;
            await panel.PreviewVoice();
        }
        Pass(played.Count==0&&attempts.SequenceEqual(pair.Select(v=>v.Name))&&panel.Hint.Text.Contains("403"),
             "no substitute on 403; requested: "+string.Join(" -> ",attempts)+"; played: "+string.Join(", ",played));
        Pass(panel.VoiceFeedback.Visibility==Visibility.Visible&&panel.VoiceFeedback.Text.Contains("403")&&
            panel.VoiceFeedback.Text.Contains("开通管理")&&!panel.Hint.Text.Contains("fixture-secret"),"403 explanation next to selector without reflecting response data");
        panel.ShowPage("voice");Render(panel.Board,734,556,"preview-error");
        var message=await rack.Speak("普通回复");
        Pass(played.Count==1&&message?.Contains("403")==true&&message.Contains(played[0]),"normal chat still announces its actual fallback");
        denied=false;attempts.Clear();played.Clear();
        foreach(var voice in Doubao.Presets){
            panel.Voices.SelectedItem=voice;
            await panel.PreviewVoice();
        }
        Pass(played.SequenceEqual(Doubao.Presets.Select(v=>v.Name))&&attempts.SequenceEqual(played),"six distinct selections reach the audio renderer");
        Pass(panel.VoiceFeedback.Text.Contains(played.Last())&&!panel.VoiceFeedback.Text.Contains("403"),"successful preview replaces stale error with actual speaker");
        rendered.Clear();
        foreach(var voice in Doubao.Presets3){
            panel.Voices.SelectedItem=voice;
            await panel.PreviewVoice();
        }
        Pass(rendered.SequenceEqual(Doubao.Presets3)&&panel.VoiceFeedback.Text.Contains("3.0"),"all eight 3.0 speakers reach preview by exact id, including shared names");
        denied=true;rendered.Clear();
        await panel.PreviewVoice();
        Pass(rendered.Count==1&&panel.Hint.Text.Contains("403")&&panel.Hint.Text.Contains("3.0")&&!panel.Hint.Text.Contains("2.0"),"3.0 permission failure never retries a paid or local voice");
        denied=false;rendered.Clear();
        rack.Change(rack.Settings with{CloudChatOnly=true});
        await rack.Speak("路线",route:true);
        await rack.Speak("事件","quest");
        await rack.Speak("记忆",localOnly:true);
        await rack.Speak("聊天");
        await panel.PreviewVoice();
        Pass(rendered.Count==5&&rendered.Take(3).All(v=>v.Type!=Doubao.Type)&&rendered.Skip(3).All(v=>v==rack.Active),
            "opt-in local guide and cues; only conversation and selected preview use cloud");
        var saved=JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!;
        var configuration=new DoubaoWindow(rack,true);
        Pass(saved.CloudChatOnly&&Doubao.IsV3(saved.Selected)&&configuration.Selection()==saved,
            "model, voice, and savings option survive round trip and dialog reopen");
        configuration.ModelChoice.SelectedIndex=0;
        Pass(configuration.Selection().Selected==Doubao.Presets[0],"switching to 2.0 resets incompatible voice");
        configuration.SpeakerChoice.SelectedIndex=1;
        configuration.ModelChoice.SelectedIndex=1;
        Pass(configuration.Selection().Selected==Doubao.Presets3[0],"switching to 3.0 reselects matching name with correct model id");
        configuration.Close();
        panel.Finish();
    }
    static async Task Cloud3Tests()
    {
        const string key="fixture-123";
        foreach(var voice in Doubao.Presets3){
            using var req=Doubao.Request(voice,"星径",key);
            var body=JsonSerializer.Deserialize<JsonElement>(await req.Content!.ReadAsByteArrayAsync());
            var fmt=body.GetProperty("output_format");
            if(req.Method!=HttpMethod.Post||req.RequestUri?.AbsoluteUri!="https://voice.cn-beijing.volces.com/api/v3/text-to-speech/"+voice.Path+"/streaming"||
               req.Headers.GetValues("X-Api-Key").Single()!=key||!req.Headers.Contains("X-Request-Id")||req.Headers.Contains("X-Api-Resource-Id")||
               body.Str("model_id")!="doubao-seed-tts-3.0"||body.Str("text")!="星径"||body.TryGetProperty("req_params",out _)||
               fmt.Str("format")!="pcm"||fmt.GetProperty("sample_rate").GetInt32()!=24000||body.ToString().Contains(key))
                throw new Exception("3.0 endpoint, headers and body mismatch");
        }
        Pass(Doubao.All.Select(v=>v.Path).Distinct().Count()==14&&Doubao.All.Select(v=>v.ToString()).Distinct().Count()==14,
            "separate 3.0 endpoint, request format, headers, unique ids and versioned display");
        Reject(()=>Doubao.Request(Doubao.Presets3[0] with{Path="../unexpected"},"星径",key),"unknown cloud voice id blocked");
        const string ready="{\"event\":\"ready\",\"session_id\":\"test\"}\r\n";
        const string audio="{\"event\":\"audio\",\"audio\":\"AQIDBA==\"}\n";
        const string final="{\"event\":\"final\",\"is_final\":true,\"reason\":\"TTS_STREAM_FINAL_REASON_CLOSED\"}";
        const string error="{\"event\":\"error\",\"error\":{\"code\":\"voice_access_denied\",\"message\":\"fixture-secret\"}}";
        static async Task<byte[]> Read(string value){
            using var response=new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(value)};
            return await Doubao.Receive(response,default,true);
        }
        var data=await Read(ready+audio+audio.Replace("AQIDBA==","BQYHCA==")+final);
        using var wave=new WaveFileReader(new MemoryStream(data));
        byte[] pcm=new byte[8];
        Pass(wave.WaveFormat.SampleRate==24000&&wave.WaveFormat.Channels==1&&wave.WaveFormat.BitsPerSample==16&&
            wave.Read(pcm,0,8)==8&&pcm.SequenceEqual(new byte[]{1,2,3,4,5,6,7,8}),"Doubao 3.0 ready / multiple audio / closed final events decoded in order");
        foreach(var bad in new[]{ready+audio,ready+audio+error,ready+final,audio+final,ready+audio+final.Replace("true","false"),
            ready+audio+final.Replace("CLOSED","INTERRUPTED"),ready+audio.Replace("AQIDBA==","!")+final,error}){
            try{await Read(bad);throw new Exception("accepted invalid 3.0 responses");}
            catch(Notice ex)when(!ex.Message.Contains("fixture-secret")){}
        }
        Pass(true,"3.0 errors redacted and malformed or truncated streams rejected");
    }
    static async Task CloudAudioTests()
    {
        foreach(var (status,body,expected) in new[]{
            (401,"invalid token","API Key"),(403,"invalid_api_key","API Key"),(403,"voice_access_denied","音色"),
            (403,"","所属项目"),(403,"<html>","网络"),(429,"","并发"),(503,"","稍后重试")}){
            using var response=new HttpResponseMessage((HttpStatusCode)status){Content=new StringContent(body+" fixture-secret")};
            const string log="2026041513355271DF5CF1A0AE0508E78C";
            response.Headers.Add("X-Tt-Logid",log);
            try{await Doubao.Receive(response,default);throw new Exception("accepted HTTP error");}
            catch(Notice ex){
                if(!ex.Message.Contains(status.ToString())||!ex.Message.Contains(expected)||!ex.Message.Contains(log)||ex.Message.Contains("fixture-secret"))
                    throw new Exception("unhelpful or unsafe Doubao error: "+status);
            }
        }
        Pass(true,"cloud HTTP error categories, service log id and redaction");
        const string key="fixture-123";
        foreach(var preset in Doubao.Presets){
            using var request=Doubao.Request(preset,"你好",key);
            var body=JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsByteArrayAsync());
            var p=body.GetProperty("req_params");
            if(request.RequestUri?.Host!="openspeech.bytedance.com"||request.Headers.Authorization!=null||
                request.Content.Headers.ContentLength is not >0||request.Content.Headers.ContentType?.MediaType!="application/json"||
                request.Headers.GetValues("X-Api-Key").Single()!=key||request.Headers.GetValues("X-Api-Resource-Id").Single()!="seed-tts-2.0"||
                p.Str("speaker")!=preset.Path||p.Str("text")!="你好"||p.GetProperty("audio_params").Str("format")!="pcm"||body.ToString().Contains(key))
                throw new Exception("Doubao request");
        }
        Pass(Doubao.Presets.Select(v=>v.Path).Distinct().Count()==6,"Doubao fixed endpoint, auth isolation and six speaker ids");
        Reject(()=>Doubao.Request(Doubao.Presets[0],"你好","test\r\ninvalid"),"reject malformed cloud key");
        const string pcm="{\"code\":0,\"data\":\"AQIDBA==\"}\n";
        var data=await Doubao.Decode(new MemoryStream(Encoding.UTF8.GetBytes(pcm+pcm+"{\"code\":20000000}\n")),default);
        using var wave=new WaveFileReader(new MemoryStream(data));
        var bytes=new byte[8];
        Pass(wave.WaveFormat.SampleRate==24000&&wave.WaveFormat.Channels==1&&wave.SampleCount==4&&wave.Read(bytes,0,8)==8&&
            bytes.SequenceEqual(new byte[]{1,2,3,4,1,2,3,4}),"Doubao mock stream PCM chunks to WAV");
        foreach(var bad in new[]{pcm,pcm+"{\"code\":45000000}\n"}){
            try{await Doubao.Decode(new MemoryStream(Encoding.UTF8.GetBytes(bad)),default);throw new Exception("partial audio accepted");}
            catch(Notice){}
        }
        Pass(true,"truncated and failed TTS streams rejected");
        Pass(LocalTts.Spoken("我在呢。先去营地交任务。").Contains("营第"),"speech pronunciation dictionary");
    }
    static async Task CompanionTests(MainWindow parent,Scene scene)
    {
        string path=Path.GetFullPath("obj/memory-fixture-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var notes=new MemoryBook("local-test",path);
        Pass(notes.Enabled&&notes.Notes.Count==0,"manual memory enabled by default; no automatic notes");
        notes.Enable(false);
        Pass(notes.Command("记住我喜欢双人升级")!=null&&notes.Notes.Count==0,"memory honors explicit opt-out");
        notes.Enable(true);
        notes.Command("记住，我喜欢双人升级。");
        notes.Command("记住，我喜欢双人升级。");
        var restored=new MemoryBook("local-test",path);
        Pass(restored.Notes.Count==1&&restored.Context("今天一起吗")=="我喜欢双人升级","explicit notes persist and deduplicate");
        Pass(!Encoding.UTF8.GetString(File.ReadAllBytes(Directory.GetFiles(path).Single())).Contains("我喜欢双人升级")
             &&new MemoryBook("different",path).Notes.Count==0,"encrypted notes scoped to identity");
        restored.Select("第二角色");Pass(restored.Notes.Count==0,"separate character notebooks");
        restored.Select("默认角色");
        restored.Enable(false);Pass(restored.Context("双人")==""&&!new MemoryBook("local-test",path).Enabled,"disabled memory excluded after restart");
        restored.Enable(true);restored.Command("忘记双人");
        Pass(new MemoryBook("local-test",path).Notes.Count==0,"forget survives restart");
        Pass(LocalEar.Normalize("星境我现在多少级了")=="星径我现在多少级了"&&LocalEar.Normalize("这就是星境")=="这就是星境","limit name correction to direct address");
        Pass(restored.Command("星径，记住我喜欢双人升级")!=null&&restored.Notes.Single()=="我喜欢双人升级","addressed memory command recognized locally");
        restored.Clear();
        restored.Command("记住当前进度");
        Pass(restored.Notes.Count==0,"no false progress without fresh state");
        restored.Command("记住当前进度",scene);restored.Command("记住当前进度",scene);
        Pass(restored.Notes.Count==1&&new MemoryBook("local-test",path).Command("上次玩到哪了？")!.Contains(scene.Level+"级战士"),"named checkpoint upsert and local recall");
        Pass(restored.Context("进度",true)==""&&restored.Context("进度")!="","no WoW checkpoint in general context");
        restored.Clear();
        restored.Remember("优先和朋友一起升级");restored.Remember("跑图时喜欢听故事");
        var rack=new VoiceRack(true);
        var panel=new CompanionPanel(parent,rack);
        using var silent=new MicBuffer();
        if(silent.SpeechGate)Pass(FanOnly(),"steady synthetic fan noise does not start a speech turn");
        Pass(silent.Problem!.Contains("数据"),"differentiate missing capture callbacks");
        for(int i=0;i<140;i++)silent.Push(new byte[1600]);
        Pass(silent.Finished&&!silent.Started&&silent.Highest==0&&silent.Problem!.Contains("没有信号"),"silent microphone timeout, never submit");
        Pass(MicDevice.Resolve("")==-1,"use default mapper unless microphone explicitly chosen");
        Reject(()=>MicDevice.Resolve("fixture-no-such-input"),"never silently switch to a different microphone");
        panel.Attach("offline",restored);
        Pass(panel.ReadChat.IsChecked==true&&panel.Shortcut.IsChecked==true&&panel.ContinueTalk.IsChecked==true&&panel.Proactive.IsChecked==true&&
             panel.Remember.IsChecked==true&&panel.AutoTalk.IsChecked==true&&!panel.Engaged,"all requested companion toggles on; mic inactive");
        Pass(parent.Auto.IsChecked==true&&parent.AutoFollow.IsChecked==true&&parent.Voice.IsChecked==false&&
             parent.Locked.IsChecked==true&&parent.Mask.IsChecked==true,"guide screenshot settings with route audio off");
        Pass(MainWindow.CanFollow(true,1,true,false)&&!MainWindow.CanFollow(false,1,true,false)&&!MainWindow.CanFollow(true,2,true,false)
             &&!MainWindow.CanFollow(true,1,false,false)&&!MainWindow.CanFollow(true,1,true,true),"start only with a unique available game and idle UI");
        var legacySettings=JsonSerializer.Deserialize<VoiceSettings>("""{"InputName":"fixture","ReadChat":true,"Proactive":true,"Shortcut":true}""")!;
        var legacyOptions=JsonSerializer.Deserialize<Options>("""{"Zoom":1.1,"Model":"last","Goal":"goal"}""")!;
        Pass(legacySettings.Continue&&legacySettings.Improvise&&!legacySettings.PreferWindows&&legacySettings.InputName=="fixture"&&
            legacyOptions.Model=="last"&&legacyOptions.AutoPlan&&legacyOptions.FollowOnStart&&legacyOptions.PassThrough&&!legacyOptions.ReadRoute,"upgrade preserves input, model and defaults new flags");
        var disabled=legacySettings with{Continue=false,Improvise=false,Shortcut=false,PreferWindows=true};
        Pass(JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(disabled))==disabled,"saved toggles and engine choice round-trip");
        TestRounds(panel,rack,legacySettings,legacyOptions);
        Pass(!MandarinAsr.Present(path)&&!new LocalEar(path).Enhanced,"light package avoids missing models");
        panel.AccountLabel.Text="演示  /  装备查询";
        panel.Chat.Children.Clear();
        panel.Line("你","旋风之斧有什么属性，怎么拿？");
        panel.TraceTool("查询无限图鉴：旋风之斧");
        panel.Reference("https://wuxianwow.com/item/6975");
        panel.Line("星径","双手斧，加 16 力量和 15 耐力。完成「旋风武器」后选它。");
        panel.HintText("演示 · 可点击来源查看详情");
        Render(panel.Board,734,556,"wow-chat");
        var packs=new PacksWindow(rack);
        Render(packs.Board,592,650,"voice-packs");
        var cloud=new DoubaoWindow(rack,true);
        Pass(cloud.Selection().Selected==Doubao.Presets[0]&&!legacySettings.CloudChatOnly,"2.0 default retained for existing installs");
        cloud.ModelChoice.SelectedIndex=1;
        cloud.ChatOnly.IsChecked=true;
        Render(cloud.Board,524,504,"doubao");cloud.Close();
        Pass(panel.AllowImage.IsChecked==true&&panel.AllowState.IsChecked==true&&legacySettings.AllowImage&&legacySettings.AllowState&&
            !rack.Choices.Any(v=>v.Type==Doubao.Type)&&(!LocalTts.Melo.Installed||rack.Active==LocalTts.Melo.Presets[0]),"Melo default, tool switches and cloud opt-in only");
        panel.Finish();packs.Close();
        restored.Clear();
        Pass(new MemoryBook("local-test",path).Notes.Count==0,"erase notes and render companion / pack picker");
        var camp=new Campfire();
        var usage=new List<long>{1000,2200};
        Pass(!Campfire.AllowAI(usage,3400)&&Campfire.AllowAI(usage,4600)&&!Campfire.AllowAI([4150],4700),"improvised speech separate two-per-hour and 20 minute limits");
        var s=scene with {State=scene.State! with {Flag="N"}};
        var up=s with {Level=s.Level+1};
        Pass(camp.Observe(s,0,true)==null&&camp.Observe(up,4,true)?.Kind=="level","no greeting spam; celebrate actual level");
        Pass(camp.Observe(up,7,true)==null&&camp.Observe(up with {Map=21},11,true)==null,"repeated and rapid events suppressed");
        Pass(camp.Observe(s,300,true)==null&&camp.Observe(up with {State=s.State! with{Flag="B"}},304,true)==null,"stale and in-combat frames quiet");
        Pass(camp.Observe(s,400,true)==null&&camp.Observe(up,404,false)==null,"busy speech channel quiet");
        camp.Reset();camp.Observe(s,600,true);camp.Observe(s with {State=s.State! with {Flag="D"}},604,true);
        Pass(camp.Observe(s,608,true)?.Kind=="revive","revival prompts");
        var d=new Dialogue();
        for(int i=0;i<120;i++)d.Add(new("test"+i,"answer",false,[]));
        Pass(d.Snapshot().Length==100&&d.Snapshot()[0].Question=="test20","bounded full-turn memory");
        var m=new Model("fixture","fixture",false);
        var payload=JsonSerializer.SerializeToElement(Advisor.Conversation(m,s,"练级","建议","偏好","对话","怎么走"));
        var content=payload.GetProperty("input")[0].GetProperty("content");
        Pass(!payload.GetProperty("store").GetBoolean()&&payload.GetProperty("stream").GetBoolean()&&
            content.GetArrayLength()==1&&content[0].Str("type")=="input_text"&&content[0].Str("text").Contains(s.Summary),"subscription turn: only text and current summary");
        var partial=JsonSerializer.SerializeToElement(Advisor.Conversation(m,s with {Steps=[]},"","旧计划","","","你好"));
        Pass(!partial.GetProperty("input")[0].GetProperty("content")[0].Str("text").Contains("旧计划"),"no incomplete context or stale plan");
        const string reply="data: {\"type\":\"response.output_text.delta\",\"delta\":\"我在。\"}\n\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"total_tokens\":12}}}\n";
        using var stream=new MemoryStream(Encoding.UTF8.GetBytes(reply));
        Pass(await Advisor.ReadText(stream,default)==("我在。",12),"plain-text speech SSE and usage");
        var service=JsonSerializer.SerializeToElement(VoiceRack.SovitsPayload(new("demo","GPT-SoVITS","ref.wav","文本"),"你好"));
        Pass(service.Str("media_type")=="wav"&&service.Str("text_lang")=="zh"&&service.Str("ref_audio_path")=="ref.wav"&&!service.GetProperty("streaming_mode").GetBoolean(),"GPT-SoVITS v2 request shape");
        string fake=Path.Combine(path,"我的 音色.onnx");
        File.WriteAllText(fake,"");
        Reject(()=>VoiceRack.PiperModel(fake),"Piper rejects missing config");
        File.WriteAllText(fake+".json","{}");
        string exe=Path.Combine(path,"piper.exe");
        File.WriteAllText(exe,"");
        var cfg=VoiceRack.PiperStart(exe,fake,"out.wav");
        Pass(!cfg.UseShellExecute&&cfg.RedirectStandardInput&&cfg.ArgumentList.SequenceEqual(new[]{"-m",fake,"-f","out.wav"}),"Piper argument isolation + sidecar detection");
        foreach(var ext in new[]{"wav","ogg","mp3"}){
            string sample=Path.GetFullPath("obj/voice-test."+ext);
            if(!File.Exists(sample))continue;
            using var clip=VoiceRack.OpenClip(sample);
            var mixed=new AppVolume(clip.ToSampleProvider(),()=>50).ToWaveProvider16();
            Pass(mixed.Read(new byte[2048],0,2048)>0,"decode and mix event pack "+ext);
        }
        if(File.Exists("obj/voice-test.ogg")&&File.Exists("obj/voice-test.mp3")){
            File.Copy("obj/voice-test.ogg",Path.Combine(path,"升级.ogg"));
            File.Copy("obj/voice-test.mp3",Path.Combine(path,"questcomplete.mp3"));
            var pack=VoiceRack.ReadFolder(path);
            Pass(pack.Count==2&&pack.ContainsKey("quest")&&pack.ContainsKey("level"),"multi-format folder mapping ignores unrelated files");
        }
        if(Path.GetDirectoryName(path)!=Path.GetFullPath("obj"))throw new InvalidDataException();
        Directory.Delete(path,true); // Includes the account's test-only Conversations index.
        Reject(()=>VoiceRack.Local(@"\\otherhost\sample.wav",".wav"),"reject remote cue path");
        File.AppendAllText("obj/verify.log","Windows voices: "+string.Join(", ",rack.Builtin.Select(t=>t.Name))+"\n");
        if(rack.Builtin.Count==0)return;
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var wav=await Task.Run(()=>VoiceRack.WindowsAudio(rack.Builtin[0],"今天我们一起去哪里升级",cts.Token));
        Pass(wav.Length>1000&&Encoding.ASCII.GetString(wav,0,4)=="RIFF","Windows Chinese synthesis to RAM");
        if(File.Exists("obj/voice-test.wav")){
            using var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            var voice=new Timbre("fixture","GPT-SoVITS",Path.GetFullPath("obj/voice-test.wav"),"测试","zh",((IPEndPoint)server.LocalEndpoint).Port);
            var call=VoiceRack.Sovits(voice,"本机测试",cts.Token);
            using var socket=await server.AcceptTcpClientAsync(cts.Token);
            using var connection=socket.GetStream();
            using var reader=new StreamReader(connection,Encoding.UTF8,leaveOpen:true);
            bool tts=(await reader.ReadLineAsync(cts.Token))=="POST /tts HTTP/1.1";
            while(await reader.ReadLineAsync(cts.Token) is {Length:>0} line)
                if(line.StartsWith("Authorization:",StringComparison.OrdinalIgnoreCase))tts=false;
            await connection.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: audio/wav\r\nContent-Length: {wav.Length}\r\nConnection: close\r\n\r\n"),cts.Token);
            await connection.WriteAsync(wav,cts.Token);
            Pass(tts&&(await call).SequenceEqual(wav),"loopback /tts stub returns WAV without subscription credentials");
        }
        var ear=new LocalEar();
        var result=new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var waiting=SimulateMic(wav,longWait:true);
        using var delayedClip=waiting.Wave();
        Pass(waiting.Finished&&waiting.Started&&delayedClip.Length<16*32000,"delayed speech ends on pause with bounded audio");
        using var utterance=SimulateMic(wav);
        Pass(utterance.Started&&utterance.Finished&&utterance.Highest>0,"microphone simulation: 16kHz frames -> meter -> end of voice");
        if(!ear.Installed&&LocalEar.MandarinRecognizer==null){
            File.AppendAllText("obj/verify.log","SKIP  dictation: no SenseVoice pack or Windows zh-CN recognizer\n");
            return;
        }
        using var input=utterance.Wave();
        ear.Listen((text,_)=>result.TrySetResult(text),synthetic:input);
        string? transcript=await result.Task.WaitAsync(TimeSpan.FromSeconds(22));
        File.AppendAllText("obj/verify.log",ear.EngineName+" synthetic WAV transcription: "+transcript+"\n");
        Pass(!ear.Listening&&!string.IsNullOrEmpty(transcript),"async dictation from test WAV (no microphone)");
        Pass(LocalEar.Normalize("去哪里生机")=="去哪里升级"&&LocalEar.Normalize("充满生机")=="充满生机","contextual homophone repair");
    }
    static void CheckCaptureModes(MainWindow main)
    {
        // Bright pixels across the entire area previously blacked out by the WoW mask.
        var frame=new FrameData(Enumerable.Repeat((byte)210,320*180*4).ToArray(),320,180);
        bool BrightCorner(BitmapSource source){
            var pixel=new byte[4];
            source.CopyPixels(new Int32Rect(24,160,1,1),pixel,4,0);
            return pixel[0]>180&&pixel[1]>180&&pixel[2]>180;
        }
        main.Mode.SelectedIndex=1;
        main.Mask.IsChecked=true;
        Pass(!BrightCorner(main.GameImage(frame)),"WoW keeps the lower-left mask");
        main.Mode.SelectedIndex=0;
        var image=main.GameImage(frame);
        byte[] preview=new byte[frame.Pixels.Length];
        image.CopyPixels(preview,frame.Width*4,0);
        Pass(main.General&&main.Mask.Visibility==Visibility.Collapsed&&preview.SequenceEqual(frame.Pixels),
            "Any game preview keeps all pixels even with a saved WoW mask");
        var jpeg=FrameData.Jpeg(image);
        using var data=new MemoryStream(Convert.FromBase64String(jpeg[(jpeg.IndexOf(',')+1)..]));
        var decoded=BitmapFrame.Create(data,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Pass(decoded.PixelWidth==frame.Width&&decoded.PixelHeight==frame.Height&&BrightCorner(decoded),
            "Any game screenshot JPEG retains lower-left content");
        main.Mode.SelectedIndex=1;
        Pass(main.Mask.Visibility==Visibility.Visible&&main.Mask.IsChecked==true&&!BrightCorner(main.GameImage(frame)),
            "switching back restores the enabled WoW mask");
        main.Mask.IsChecked=false;
        main.Mode.SelectedIndex=0;
        main.Mode.SelectedIndex=1;
        Pass(main.Mask.IsChecked==false&&BrightCorner(main.GameImage(frame)),"disabled WoW mask survives switching too");
        main.Mask.IsChecked=true;
    }
    static void RenderShell(MainWindow main,string suffix)
    {
        main.Mode.SelectedIndex=0;
        var panel=(CompanionPanel)main.PanelHost.Content;
        DemoLibrary(main,panel,suffix);
        panel.Chat.Children.Clear();
        panel.Line(Ui.T("你"),Ui.Pick("帮我查一下，生存模式要做一个最小的下界传送门，需要哪些材料？","Look up the materials for the smallest Nether portal in survival mode."));
        panel.TraceTool(Ui.T("联网搜索")+" · Minecraft Wiki  /  Nether Portal");
        panel.Reference("https://minecraft.wiki/w/Nether_portal","Nether portal — Minecraft Wiki");
        panel.Line(panel.Library!.Persona.Name,Ui.Pick("准备 10 块黑曜石和打火石。外框宽 4 格、高 5 格，四个角可以空着，最后对着框内底部点火。","Bring 10 obsidian blocks and flint and steel. Make a frame 4 blocks wide and 5 tall, skip the corners, then light the inside at the bottom."));
        panel.AccountLabel.Text="Demo  /  Web search";
        main.LiveState.Text=Ui.T("游戏已就绪");
        Render(main.Board,1096,696,"companion"+suffix);
        panel.HintText(Ui.T("麦克风已关闭。"));
        Pass(main.General&&main.RoutePage.Visibility==Visibility.Collapsed&&panel.AllowDatabase.Visibility==Visibility.Collapsed&&panel.AllowState.Visibility==Visibility.Collapsed,"general mode hides game-specific tools "+suffix);
        main.Go("voice");Render(main.Board,1096,696,"voice"+suffix);
        main.Go("overlay");Render(main.Board,1096,696,"resident"+suffix);
        panel.RecordExchange(Ui.Pick("我喜欢在水边建家","I prefer to build near water."),"OK",false);
        panel.RecordExchange(Ui.Pick("以后叫我阿远","Call me Ari."),"OK",false);
        var library=panel.Library!;
        var demo=library.LearnTurn(library.Read(library.Active!.Count,1).Single(),true)!;
        library.Accept(demo,new(demo.Through,Ui.Pick("打算先找一片靠水的平地建小屋，再准备黑曜石和打火石。","Find a level spot near water for a cabin, then gather obsidian and flint and steel."),[],true));
        main.Go("memory");Render(main.Board,1096,696,"history"+suffix);
        panel.TierChoice.SelectedIndex=3;Render(main.Board,1096,696,"custom"+suffix);
        main.Go("tools");Render(main.Board,1096,696,"tools"+suffix);
        main.Go("model");main.Providers.SelectedIndex=1;Render(main.Board,1096,696,"model"+suffix);
        main.Go("about");Render(main.Board,1096,696,"about"+suffix);
        main.Mode.SelectedIndex=1;
    }
    public static async Task Run()
    {
        Directory.CreateDirectory("obj");
        File.WriteAllText("obj/verify.log","");
        Icon();
        await new MainWindow(true).VerifyBackground(Pass);
        CheckHistories();
        var window=new MainWindow(true);
        await LevelTests(window);
        await PreviewTests(window);
        await PersonaVoiceTests(window);
        await MemoryTests(window);
        await SpeechTimingTests(window);
        Render(window.Board,1096,696,"welcome");
        window.ForVerification();
        Render(window.Board,1096,696,"dashboard");
        var hud=new Overlay();
        hud.Bind(MainWindow.Example,"演示数据  ·  不消耗额度");
        hud.Card.Measure(new Size(366,double.PositiveInfinity));
        Render(hud.Card,366,(int)Math.Ceiling(hud.Card.DesiredSize.Height),"overlay");
        Pass(true,"render dashboard + HUD");
        Ui.English=true;
        try{
            var english=new MainWindow(true);
            english.ForVerification();
            Render(english.Board,1096,696,"dashboard-en");
            var voices=new VoiceRack(true);
            var englishChat=new CompanionPanel(english,voices);
            englishChat.Attach("offline",new MemoryBook("english",Path.GetFullPath("obj/memory-en-"+Guid.NewGuid().ToString("N"))));
            englishChat.Chat.Children.Clear();
            englishChat.Line("You","Which talents should I take for solo leveling?");
            englishChat.AccountLabel.Text="Demo  /  Talents";
            englishChat.TraceTool("Searching WoW DB: 战士 · 武器 · Lv.33");
            englishChat.Reference("https://wuxianwow.com/talents/1");
            englishChat.Line("StarTrail","Try Two-Handed Weapon Specialization after 15 points in Arms.");
            englishChat.HintText("Demo · Open the source link to inspect the tree.");
            Render(englishChat.Board,734,556,"wow-chat-en");
            var englishPacks=new PacksWindow(voices);
            var englishCloud=new DoubaoWindow(voices,true);
            Render(englishPacks.Board,592,650,"voice-packs-en");
            Render(englishCloud.Board,524,504,"doubao-en");
            var englishHud=new Overlay();
            englishHud.Bind(MainWindow.Example,"Demo · No plan usage");
            englishHud.Card.Measure(new Size(366,double.PositiveInfinity));
            Render(englishHud.Card,366,(int)Math.Ceiling(englishHud.Card.DesiredSize.Height),"overlay-en");
            Pass(english.Title.StartsWith("StarTrail")&&english.Head.Text.StartsWith("Turn in")&&
                englishChat.AllowDatabase.IsChecked==true&&englishChat.AllowDatabase.Content.ToString()=="WoW DB"&&
                englishPacks.Title.Contains("Voice packs")&&englishCloud.Title.Contains("Doubao")&&englishHud.HudTag.Text.StartsWith("StarTrail"),
                "English UI across five views with database switch and unchanged game and voice identifiers");
            RenderShell(english,"-en");
            englishHud.Close();englishPacks.Close();englishCloud.Close();englishChat.Finish();english.Close();
        }finally{Ui.English=false;}
        Pass(MainWindow.Example.Head.Contains("交付"),"switch back to Chinese");
        var independent=await TestState();
        var compact=new byte[96*40*4];
        for(int row=0;row<40;row++)Array.Copy(independent.Pixels,((400+row)*800)*4,compact,row*96*4,96*4);
        Pass(Lens.Read(compact,96,40)?.State?.Class=="战士","flush compact block at physical display origin");
        var repositioned=new byte[480*110*4];
        for(int row=0;row<40;row++)Array.Copy(compact,row*96*4,repositioned,((20+row)*480+300)*4,96*4);
        Pass(Lens.Read(repositioned,480,110)?.State?.Class=="战士","compact block offset preserved in 480x110 crop");
        Pass(Lens.Read(new byte[94*40*4],94,40)==null,"undersized crop rejected");
        await CompanionTests(window,independent.Decode()!);
        RenderShell(window,"");
        CheckCaptureModes(window);
        await GeneralTests();
        await AgentTests(independent);
        await CloudAudioTests();
        await Cloud3Tests();
        hud.Show();hud.Lock(true);
        Pass((GetStyle(hud.Handle,-20)&0x8000028)==0x8000028,"HUD topmost / click-through / no activate");
        hud.Lock(false);
        Pass((GetStyle(hud.Handle,-20)&0x20)==0,"HUD draggable mode");
        hud.Close();
        var raw=new FrameData(File.ReadAllBytes("obj/lens.bgra"),800,440);
        var scene=raw.Decode()!;
        Pass(scene is {Level:14,Steps.Count:3}&&scene.Steps[0].Progress==60 && scene.Steps[1].Name=="返回营地","Lua lens -> BGRA -> scene");
        var broken=raw with{ Pixels=(byte[])raw.Pixels.Clone()};
        for(int y=412;y<415;y++)for(int x=49;x<52;x++)broken.Pixels[(y*800+x)*4]^=255;
        Pass(broken.Decode()==null,"reject damaged stripe");
        byte[] pixel=new byte[4];raw.Preview(true).CopyPixels(new Int32Rect(11,415,1,1),pixel,4,0);
        Pass(pixel[0]+pixel[1]+pixel[2]==0 && FrameData.Jpeg(raw.Preview(true)).Length>1000,"mask chat + JPEG");
        var nav=new Navigator();
        nav.Observe(scene);
        Scene Drift(int y)=>scene with {Steps=[scene.Steps[0] with{Yards=y},..scene.Steps.Skip(1)]};
        nav.Observe(Drift(560));nav.Observe(Drift(550));
        Pass(nav.Deviation==null,"two samples do not spend quota");
        var off=Drift(555);nav.Observe(off);
        Pass(nav.Deviation!=null,"persistent detour");
        var payload=JsonSerializer.SerializeToElement(Advisor.Payload(new("mock","mock",true),off,"goal","偏离",null));
        Pass(!payload.GetProperty("store").GetBoolean()&&payload.GetProperty("stream").GetBoolean()&& !payload.ToString().Contains("input_image"),"auto uses text only");
        var sse="data: "+JsonSerializer.Serialize(new {type="response.output_text.delta",delta="{\"order\":[202,101],\"why\":\"先清任务位\"}"})+
            "\n\ndata: {\"type\":\"response.completed\",\"response\":{\"usage\":{\"total_tokens\":111}}}\n\n";
        var ai=await Advisor.Consume(new MemoryStream(Encoding.UTF8.GetBytes(sse)),off,default);
        nav.Apply(off,ai.Advice);
        Pass(ai.Tokens==111&&nav.Display().Head.Contains("返回营地"),"SSE -> verified ordering");
        Reject(()=>Advisor.Parse("{\"order\":[999],\"why\":\"x\"}",scene),"reject invented ID");
        Reject(()=>Advisor.Parse("{\"order\":[101,101],\"why\":\"x\"}",scene),"reject duplicate ID");
        nav.Observe(scene with{Level=15,Steps=[..scene.Steps.Where(t=>t.Id!=202)]});
        Pass(nav.Display().Source=="同行升级" && nav.Deviation==null,"normal turn-in resets pin, no AI");
        Reject(()=>nav.Apply(off,ai.Advice),"discard stale advice");
        nav.Reset();nav.Observe(scene);
        for(int i=0;i<5;i++)nav.Observe(scene with {Party="F",Map=20});
        Pass(nav.Deviation==null,"never reorder followers automatically");
        nav.Reset();
        var side=scene.Steps[0] with {Id=404,Name="支线",Progress=0};
        var extra=scene with {Steps=[scene.Steps[0] with {Yards=350}, ..scene.Steps.Skip(1),side]};
        nav.Observe(extra);
        var working=extra with{Steps=[..extra.Steps.Take(3),side with {Progress=20}]};
        nav.Observe(working);nav.Observe(working);nav.Observe(working);
        Pass(nav.Deviation=="正在推进原路线以外的任务","detour to off-route quest");
        nav.Pause();Pass(nav.Deviation==null,"pause discards old evidence");
        nav.Reset();nav.Observe(scene);
        var zone=scene with {Map=62,Steps=[scene.Steps[0],scene.Steps[1] with {Map=62}]};
        nav.Observe(zone);nav.Observe(zone);nav.Observe(zone);
        Pass(nav.Deviation=="进入计划外区域","unplanned zone");
        var normal=scene with {Steps=[scene.Steps[0] with{Map=62},scene.Steps[1]]};
        nav.Reset();nav.Observe(normal);
        for(int i=0;i<3;i++)nav.Observe(zone);
        Pass(nav.Deviation==null,"expected zone transition is local");
        var screen=Advisor.Parse("{\"location\":\"西部荒野\",\"head\":\"核对目标\",\"why\":\"计数未知\"}",null);
        Pass(screen.Vision?.Head=="核对目标","standalone screenshot route");
        var catalog=Advisor.Catalog(JsonSerializer.Deserialize<JsonElement>("{\"models\":[{\"slug\":\"m\",\"visibility\":\"list\",\"input_modalities\":[\"text\",\"image\"]},{\"slug\":\"x\",\"visibility\":\"hide\"}]}"));
        Pass(catalog.Count==1 && catalog[0].Vision,"OAuth catalog discovery");
        var limit=new AutoLimit([]);
        for(int i=0;i<6;i++){
            long t=10000+i*200;
            Pass(limit.Ready(t,i.ToString()),"quota slot "+(i+1));
            limit.Take(t,i.ToString());
            if(limit.Ready(t+179,"other")||limit.Ready(t+190,i.ToString()))throw new Exception("throttle failed");
        }
        Pass(!limit.Ready(11700,"extra") && limit.Ready(13600,"extra"),"rolling hourly cap and cooldown");
        await VerifyAuth();
        string folder=Path.Combine("obj","test-addon-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        Integration.InstallState(folder);Integration.InstallState(folder);
        var install=Path.Combine(folder,"StarTrailState");
        Pass(Directory.GetFiles(install).Length==3 && File.ReadAllText(Path.Combine(install,"State.lua"))==File.ReadAllText("StarTrailState/State.lua"),"independent add-on installer only writes own files");
        File.AppendAllText(Path.Combine(install,"State.lua"),"\n-- custom");
        Reject(()=>Integration.InstallState(folder),"preserve local plugin edits");
        File.WriteAllText(Path.Combine(folder,"PartyLevelGuide.toc"),"## Version: 0.3.0\nMain.lua\nWindow.lua\n");
        foreach(string f in new[]{"Main.lua","Window.lua"})File.WriteAllText(Path.Combine(folder,f),"-- legacy add-on fixture\n");
        Integration.Patch(folder); Integration.Patch(folder);
        Pass(File.ReadAllLines(Path.Combine(folder,"PartyLevelGuide.toc")).Count(l=>l=="StarTrailLens.lua")==1&&
            File.Exists(Path.Combine(folder,"PartyLevelGuide.toc.pre-startrail")),"idempotent Lens installer + backup");
        // Exercise D3D capture solely on our own fixture window, not on any user application.
        var probe=new Window{Width=320,Height=180,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowActivated=false,
            Content=new Grid(),ShowInTaskbar=false,Background=new SolidColorBrush(Color.FromRgb(30,133,200)),Title="StarTrail 本地捕获自测"};
        var firstPaint=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        probe.ContentRendered+=(_,_)=>firstPaint.TrySetResult();
        probe.Show();
        try{
            await firstPaint.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(350);
            using var c=new Capture(new WindowInteropHelper(probe).Handle);
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
            timer.Tick+=(_,_)=>probe.Background=new SolidColorBrush(Color.FromRgb(30,133,(byte)Random.Shared.Next(170,210)));
            timer.Start();
            var frame=await c.Read(default);
            // A newly created DWM surface may initially be blank; await the animated fixture.
            if(frame.Pixels[(frame.Width*(frame.Height/2)+frame.Width/2)*4]==0)
                frame=await c.Read(default);
            int center=(frame.Width*(frame.Height/2)+frame.Width/2)*4;
            Pass(frame.Width>=270 && frame.Pixels[center]>130 && frame.Pixels[center+2]<90,"WGC live single-window + D3D pixel");
            var dpi=VisualTreeHelper.GetDpi(probe);
            probe.Width=800/dpi.DpiScaleX;probe.Height=440/dpi.DpiScaleY;
            var art=new Image {Source=BitmapSource.Create(800,440,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Bgr32,null,raw.Pixels,800*4),
                Stretch=Stretch.None,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Bottom,SnapsToDevicePixels=true};
            probe.Content=art;probe.UpdateLayout();
            await Task.Delay(220);
            using var sample=new Capture(new WindowInteropHelper(probe).Handle);
            var shot=await sample.Read(default);
            Pass(shot.Decode()?.Steps[0].Progress==60,"Lua -> WPF fixture -> Windows capture -> task progress");
            File.AppendAllText("obj/verify.log","WGC throttle accepted: "+sample.Throttled+"\n");
            var corner=await sample.Read(default,lensOnly:true);
            Pass(corner.Width==480 && corner.Height==110 && corner.Pixels.Length==211200,"follow readback limited to 480 x 110");
            Pass(corner.Decode()?.Compact()==shot.Decode()?.Compact(),"cropped capture preserves quest data");
            var again=await sample.Read(default,lensOnly:true);
            Pass(again.Decode()?.Compact()==corner.Decode()?.Compact(),"reused crop surface");
            var full=await sample.Read(default);
            Pass(full.Width==shot.Width && full.Height==shot.Height && full.Decode()?.Level==14,"manual full frame after crop");
            using var legacy=new Capture(new WindowInteropHelper(probe).Handle,allowThrottle:false);
            var single=await legacy.Read(default,lensOnly:true);
            Pass(!legacy.Throttled && single.Decode()?.Steps.Count==3,"one-shot compatibility capture");
            art.Source=BitmapSource.Create(800,440,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Bgr32,null,independent.Pixels,800*4);
            probe.UpdateLayout();
            await Task.Delay(200);
            var fromPlugin=await sample.Read(default,lensOnly:true);
            Pass(fromPlugin.Decode()?.State?.Class=="战士","standalone Lua -> WGC 480 x 110 -> state");
            timer.Stop();
        }finally{probe.Close();}
    }
}
