using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

static partial class Verify
{
    static void TestRounds(CompanionPanel panel,VoiceRack rack,VoiceSettings old,Options options)
    {
        static void Toggle(CheckBox box,bool value){
            box.IsChecked=value;
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        }
        Pass(old.Turns==6&&!old.Unlimited&&options.Module=="wow"&&options.CheckOnStart,"1.x migration keeps six turns and WoW");
        Pass(options.StayResident&&!JsonSerializer.Deserialize<Options>(JsonSerializer.Serialize(options with{StayResident=false}))!.StayResident,
            "existing users default to resident HUD and can persist foreground-only mode");
        panel.ShowPage("voice");
        Pass(old.Pace==PauseMode.Natural&&panel.PauseChoice.SelectedIndex==0,"existing voice settings default to natural pause timing");
        panel.PauseChoice.SelectedIndex=1;
        Pass(JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!.Pace==PauseMode.Patient,"patient pause setting survives reload");
        panel.PauseChoice.SelectedIndex=0;
        Pass(panel.Rounds.MaxLength>=4,"turn limit accepts an out-of-range value before validation");
        panel.Rounds.Text="12";panel.CommitRounds();
        Pass(rack.Settings.Turns==12&&VoiceSettings.Remaining(12)==11,"custom limit includes first utterance");
        foreach(string invalid in new[]{"","0","-1","1.5","abc","1000"}){
            panel.Rounds.Text=invalid;panel.CommitRounds();
            Pass(rack.Settings.Turns==12&&panel.Rounds.Text=="12","invalid turns restore saved limit: "+invalid);
        }
        Toggle(panel.Unlimited,true);
        var saved=JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!;
        Pass(!panel.Rounds.IsEnabled&&saved.Turns==int.MaxValue&&VoiceSettings.Remaining(saved.Turns)==saved.Turns,"unlimited survives reload without countdown");
        Pass(old.AutoStopListening&&!saved.KeepWaiting(saved.Turns),"existing and unlimited sessions retain idle timeout by default");
        Toggle(panel.AutoStopListening,false);
        saved=JsonSerializer.Deserialize<VoiceSettings>(JsonSerializer.Serialize(rack.Settings))!;
        Pass(saved.KeepWaiting(saved.Turns)&&!saved.KeepWaiting(-1),"persistent idle wait enabled except in mic tests");
        Toggle(panel.ContinueTalk,false);
        Pass(!panel.AutoStopListening.IsEnabled&&!rack.Settings.KeepWaiting(1),"single shot still times out");
        Pass(rack.Settings.Turns==1&&!panel.Unlimited.IsEnabled&&!panel.Engaged,"disabling continuation wins over unlimited");
        Toggle(panel.ContinueTalk,true);Toggle(panel.Unlimited,false);
        Pass(rack.Settings.Turns==12&&panel.Rounds.IsEnabled,"unlimited preserves last finite setting");
        Pass(rack.Settings.KeepWaiting(12),"finite turn limits and idle wait are independent");
        Toggle(panel.AutoStopListening,true);
        panel.Rounds.Text="1";panel.CommitRounds();
        Pass(rack.Settings.Turns==1&&VoiceSettings.Remaining(1)==0,"one turn ends without reopening microphone");
        panel.ShowPage("chat");
    }
    static async Task TestCompatibleEndpoint(ChatPrompt prompt)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var ct=timeout.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        var uri="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port+"/v1";
        var profile=ApiProfile.Validate(uri,"fixture","local-fixture",false,null);
        var pending=KeyClient.Send(profile,prompt,ct);
        using var client=await server.AcceptTcpClientAsync(ct);
        using var stream=client.GetStream();
        using var reader=new StreamReader(stream);
        bool path=await reader.ReadLineAsync(ct)=="POST /v1/chat/completions HTTP/1.1";
        bool auth=false;
        while(await reader.ReadLineAsync(ct) is {Length:>0} header)
            if(header=="Authorization: Bearer local-fixture")auth=true;
        const string response="""{"choices":[{"message":{"content":"ok"}}]}""";
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {response.Length}\r\nConnection: close\r\n\r\n"+response),ct);
        Pass((await pending).Text=="ok"&&auth&&path,"loopback compatible HTTP endpoint and bearer header");
    }
    static async Task GeneralTests()
    {
        var model=new Model("fixture","local",true);
        var prompt=GameModules.General.Conversation(model,"","","","","look",null,"");
        await TestCompatibleEndpoint(prompt);
        var access=ToolAccess.ForTurn(new(),true,false,"look",true,true);
        Pass(!access.State&&access.Lookups==0&&access.Image&&access.Web&&!prompt.instructions.Contains("魔兽"),"general capabilities exclude WoW");
        Pass(!ToolAccess.ForTurn(new(AllowWeb:false),false,false,"search",true,true).Web,"web switch is a hard limit");
        Pass(!ToolAccess.ForTurn(new(),true,false,"不要调用截图工具，不要使用联网搜索",true,true).Any,"opt out of screenshot tool and web search");
        Pass(!ToolAccess.ForTurn(new(),false,false,"不要联网",true,true).Any&&
             !ToolAccess.ForTurn(new(),true,true,"look",true,true).Any,"web opt-out, text-only model and automatic turns");
        int step=0;
        Task<ChatTurn> Next(object request,CancellationToken token)
        {
            if(request is AgentPrompt)throw new ToolProtocolError();
            var json=JsonSerializer.Serialize(KeyClient.ConvertInput(request));
            Pass(!json.Contains("search_wow")&&!json.Contains("read_game_state")&&!json.Contains("lookup_talents"),"no WoW tool leakage in compatibility payload "+step);
            if(step==2)Pass(json.Contains("image_url")&&json.Contains("fixture-result"),"image and search observations reach compatible model");
            return Task.FromResult(new ChatTurn(step++ switch{
                0=>"""{"call":"web_search","query":"portal"}""",
                1=>"""{"call":"capture_game_window"}""",
                _=>"done"},3,[]));
        }
        var reply=await GameAgent.Run(prompt,access,Next,(name,token)=>Task.FromResult(new GameObservation("image","data:image/jpeg;base64,AA==")),
            default,search:(q,token)=>Task.FromResult(new GameObservation("fixture-result")));
        Pass(reply==("done",9)&&step==3,"compatible web + screenshot tool flow");
        var saved=ApiProfile.Validate("https://example.org/v1/chat/completions","model","fixture",true,null);
        Pass(saved.BaseUrl=="https://example.org/v1"&&ApiProfile.Validate(saved.BaseUrl,"other","",false,saved).Key=="fixture","normalize endpoint and reuse key at same endpoint");
        Reject(()=>ApiProfile.Validate("https://second.example","m","",false,saved),"never forward a saved key to a new base URL");
        Reject(()=>ApiProfile.Validate("http://example.org","m","x",false,null),"reject remote cleartext endpoint");
        Pass(ApiProfile.Validate("http://127.0.0.1:1234/v1","m","",false,null).Key=="","local endpoint may omit key");
        var parsed=KeyClient.Parse(JsonSerializer.SerializeToElement(new{choices=new[]{new{message=new{content="answer"}}},usage=new{total_tokens=42}}));
        Pass(parsed.Answer()==("answer",42),"OpenAI compatible chat result and token count");
        Reject(()=>WebSearch.ParseQuery("""{"query":"test@example.com"}"""),"reject sensitive search terms");
        Pass(!WebSearch.Link("file:///invalid")&&!WebSearch.Link("https://127.0.0.1"),"reject non-public web links");
        var sample=new[]{new{title="source",url="https://example.org",content="test",description="test"}};
        Pass(WebSearch.Parse("Tavily",JsonSerializer.Serialize(new{results=sample})).Single().Snippet=="test"&&
             WebSearch.Parse("Brave",JsonSerializer.Serialize(new{web=new{results=sample}})).Single().Snippet=="test","search provider fixtures");
        var data=new byte[]{1,2,3};
        string digest=Convert.ToHexString(SHA256.HashData(data));
        var version=new Version(3,2,1);
        JsonElement Fixture(bool pre=false,string sha="",bool other=false)=>JsonSerializer.SerializeToElement(new{
            tag_name="v3.2.1",draft=false,prerelease=pre,assets=new[]{true,false}.Select(p=>new{
                name=Releases.Name(version,p),state="uploaded",size=3,digest="sha256:"+(sha==""?digest:sha),
                browser_download_url=(other?"https://example.org":Releases.Home)+"/releases/download/v3.2.1/"+Releases.Name(version,p)})});
        var old=new Version(2,0,0);
        Pass(Releases.Parse(Fixture(),version,true)==null&&Releases.Parse(Fixture(true),old,true)==null,"skip same release and previews");
        Reject(()=>Releases.Parse(Fixture(sha:"bad"),old,false),"reject malformed digest");
        Reject(()=>Releases.Parse(Fixture(other:true),old,false),"reject unexpected update URL");
        foreach(bool portable in new[]{false,true}){
            var pkg=Releases.Parse(Fixture(),old,portable)!;
            Pass(pkg.FileName.Contains("-Portable-")==portable,"match release edition "+portable);
            await Releases.VerifyCopy(new MemoryStream(data),Stream.Null,pkg,new Progress<int>(),default);
            try{
                await Releases.VerifyCopy(new MemoryStream([1,2,4]),Stream.Null,pkg,new Progress<int>(),default);
                throw new Exception("accepted corrupt package");
            }catch(InvalidDataException){Pass(true,"reject corrupt package "+portable);}
            using var stream=new MemoryStream();
            using(var build=new ZipArchive(stream,ZipArchiveMode.Create,true))
                build.CreateEntry(Path.GetFileNameWithoutExtension(pkg.FileName)+"/../bad");
            using var fixture=new ZipArchive(stream,ZipArchiveMode.Read);
            try{Releases.Extract(fixture,Path.GetFullPath("obj/update-fixture"),pkg,default);throw new Exception("unsafe package");}
            catch(InvalidDataException){Pass(true,"reject zip traversal "+portable);}
        }
    }

    public static async Task LiveWeb()
    {
        Directory.CreateDirectory("obj");
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var hits=await WebSearch.Find(Connections.Empty,"Minecraft Wiki nether portal",timeout.Token);
        if(hits.Count==0)throw new InvalidDataException("No Exa results");
        var release=await Releases.Check(timeout.Token);
        File.WriteAllText("obj/web.log",$"Exa: {hits.Count}, {hits[0].Url}\nGitHub: {release?.FileName??"up to date"}");
    }
    // Run from the repository root with the packaged executable of each edition.
    public static async Task Package()
    {
        string name=Releases.Name(Releases.Current,Releases.Portable);
        string root=Path.GetFullPath("obj/stage-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try{
            await using var input=File.OpenRead(Path.Combine("artifacts",name));
            string hash=Convert.ToHexString(await SHA256.HashDataAsync(input));
            var package=new ReleasePackage(Releases.Current,name,"",input.Length,hash,Releases.Portable);
            input.Position=0;
            await Releases.VerifyCopy(input,Stream.Null,package,new Progress<int>(),default);
            input.Position=0;
            using var archive=new ZipArchive(input,ZipArchiveMode.Read);
            Releases.Extract(archive,root,package,default);
            Releases.CheckVersion(root,package);
            File.WriteAllText("obj/"+name+".log","PASS edition, hash, extraction, version: "+name);
        }finally{Directory.Delete(root,true);}
    }
}
