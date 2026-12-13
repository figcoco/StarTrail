using System.Globalization;

namespace StarTrail;

// ST2 carries observations, never a game-generated order. Epoch changes when the roster,
// phase, map or page boundaries change. Revision is a separate, short-lived heartbeat.
record StateFeed(string Class,string Race,string Faction,int? Xp,int? Hp,string Resource,int? Power,
    string Flag,int Size,string Epoch,int Page,int Pages,int Count,int Logged,int? Total)
{
    public string Status=>Flag switch{"D"=>Ui.T("死亡/灵魂"),"B"=>Ui.T("战斗中"),_=>Ui.T("非战斗")};
    static string P(int? n)=>n.HasValue?n+"%":Ui.T("未知");
    public string Brief=>Ui.Pick($"{Class} · {Status} · 生命 {P(Hp)} · 经验 {P(Xp)}",$"{Class} · {Status} · HP {P(Hp)} · XP {P(Xp)}");
    public string LogSummary=>Ui.English?$"Log {Logged}/{Total?.ToString()??"?"} · Offers {Count-Logged} · Party {Size}":$"日志 {Logged}/{Total?.ToString()??"?"} · 对话可接 {Count-Logged} · {Size} 人";
    public static Scene Parse(string data)
    {
        var lines=data.Split('\n');var h=lines[0].Split('|');
        if(h.Length!=24 || h[0]!="ST2" || h[7] is not ("S" or "M" or "L") || h[15] is not ("N" or "D" or "B")
            || !Regex.IsMatch(h[17],@"^[0-9]{1,8}-[0-9]{1,6}$") || data.Any(c=>char.IsControl(c) && c!='\n'))throw new FormatException();
        static int N(string v,int max=9999999,int min=0)=>int.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out var x)&&
            x>=min&&x<=max?x:throw new FormatException();
        static int? Opt(string v,int max=100)=>v==""?null:N(v,max);
        static string Pos(string s)=>s==""||double.TryParse(s,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var x)
            && x>=0 && x<=100?s:throw new FormatException();
        int map=N(h[2]),count=N(h[20],150),pages=N(h[19],Math.Max(1,count),1);
        var f=new StateFeed(h[8],h[23],h[10],Opt(h[11]),Opt(h[12]),h[13],Opt(h[14]),h[15],N(h[16],80,1),h[17],
            N(h[18],pages,1),pages,count,N(h[21],count),Opt(h[22],999));
        var tasks=new List<Step>();
        foreach(string line in lines.Skip(1)) {
            var a=line.Split('|');
            if(a.Length!=10 || a[1] is not ("P" or "T" or "W" or "X") || a[4].Trim()=="" || (a[7]=="")!=(a[8]==""))throw new FormatException();
            int id=N(a[0],9999999,1),target=N(a[6]);
            if(tasks.Any(t=>t.Id==id))throw new FormatException();
            string zone=target==0?Ui.T("未提供导航点"):map==target?h[3]:Ui.T("地图 #")+target;
            tasks.Add(new(id,a[1],a[4],target,zone,Pos(a[7]),Pos(a[8]),null,Opt(a[3]),N(a[2],255),N(a[9],1)==1,a[5]));
        }
        if(tasks.Count>count || (tasks.Count==0&&count>0) || (pages==1&&tasks.Count!=count))throw new FormatException();
        return new(N(h[1],255,1),map,h[3],Pos(h[4]),Pos(h[5]),Opt(h[6],999)??-1,h[7],Ui.T("星径状态"),tasks,N(h[9],65535),f);
    }
    public string Describe(Scene scene)
    {
        var status=$"{scene.Summary} · {Race}{Class} · {Faction} · {Brief} · {Resource} {P(Power)} · {LogSummary} · "+
            (scene.Party switch{"L"=>Ui.T("队长"),"M"=>Ui.T("队员"),_=>Ui.T("单人")})+Ui.T(" · 空位 ")+(scene.Free<0?Ui.T("未知"):scene.Free);
        return status+"\n以下是日志顺序，不代表优先级。只含当前可见任务及对话选项，不代表地图全部任务。\n"+
            string.Join("\n",scene.Steps.Select(t=>$"#{t.Id} {t.Title} {(t.Level>0?"等级"+t.Level:"")} {t.Where} {t.Detail}"));
    }
}

sealed class StatePages
{
    readonly Dictionary<int,List<Step>> parts=[];
    string batch="";
    long seen;
    public void Reset(){parts.Clear();batch="";seen=0;}
    public Scene Accept(Scene frame,long now)
    {
        if(frame.State is not {} f){Reset();return frame;}
        var id=$"{f.Epoch}/{frame.Level}/{frame.Map}/{frame.Party}/{f.Size}/{f.Class}/{f.Race}/{f.Faction}/{f.Pages}/{f.Count}/{f.Logged}";
        if(id!=batch || now-seen>15){Reset();batch=id;}
        seen=now;
        parts[f.Page]=frame.Steps;
        var tasks=parts.OrderBy(k=>k.Key).SelectMany(k=>k.Value).ToList();
        if(tasks.Select(q=>q.Id).Distinct().Count()!=tasks.Count || tasks.Count>f.Count ||
            (parts.Count==f.Pages && (tasks.Count!=f.Count || tasks.Count(t=>t.Phase!="P")!=f.Logged))){
            Reset();throw new Notice(Ui.T("任务日志在换页期间发生变化，正在重新读取。"));
        }
        return frame with {Steps=tasks};
    }
}

sealed class Decision
{
    Advice? plan;
    string? pending;
    int samples;
    int? oldLevel,oldMap;
    string? oldParty;
    string? oldEpoch;
    string? actor;
    Step[] planned=[];
    double? nearest;
    bool continued;
    static string Identity(Scene s)=>$"{s.State!.Epoch.Split('-')[0]}:{s.State.Race}:{s.State.Class}:{s.State.Faction}:{s.State.Size}";
    static double? Gap(Scene s,Step? q) {
        if(q==null || q.Map==0 || q.Map!=s.Map || s.X=="" || s.Y=="" || q.X=="" || q.Y=="")return null;
        static double Coordinate(string n)=>double.Parse(n,CultureInfo.InvariantCulture);
        double dx=Coordinate(s.X)-Coordinate(q.X),dy=Coordinate(s.Y)-Coordinate(q.Y);
        return Math.Sqrt(dx*dx+dy*dy);
    }
    public string? Trigger{get;private set;}
    public void Pause(){samples=0;pending=Trigger=null;}
    public void Reset(){Pause();plan=null;planned=[];continued=false;nearest=null;oldLevel=oldMap=null;oldParty=oldEpoch=actor=null;}
    public void Set(Scene scene,Advice answer)
    {
        plan=answer;oldLevel=scene.Level;oldMap=scene.Map;oldParty=scene.Party;oldEpoch=scene.State!.Epoch;Pause();
        actor=Identity(scene);continued=false;
        planned=answer.Order.Select(id=>scene.Steps.Single(t=>t.Id==id)).ToArray();
        nearest=Gap(scene,planned.FirstOrDefault());
    }
    public void Observe(Scene s)
    {
        var f=s.State!;
        if(!s.Ready || s.Map==0){Pause();return;}
        if(plan!=null && oldEpoch!=f.Epoch){
            // Carry only an AI-selected step that is still present in its original phase.
            // Never promote an arbitrary log entry when the old first task disappears.
            if(oldLevel==s.Level && oldMap==s.Map && oldParty==s.Party && actor==Identity(s)){
                var kept=planned.Where(p=>s.Steps.Any(q=>q.Id==p.Id && p.Phase==q.Phase)
                    && (p.Phase!="P" || s.Free>0)).ToArray();
                if(kept.Length>0){
                    Set(s,new Advice(Ui.T("已核对任务阶段，沿用上次 AI 选择的有效步骤。"),kept.Select(t=>t.Id).ToArray()));
                    continued=true;
                }
            }
        }
        if(f.Flag!="N"){Pause();return;}
        var goal=planned.FirstOrDefault();
        var live=goal==null?null:s.Steps.Find(q=>q.Id==goal.Id && q.Phase==goal.Phase);
        var gap=Gap(s,live);
        if(gap!=null){
            if(live!.Progress>goal!.Progress){nearest=gap;planned[0]=live;}
            nearest=Math.Min(nearest??gap.Value,gap.Value);
        }
        string? why=plan==null?Ui.T("初次规划"):oldLevel!=s.Level?Ui.T("角色升级"):oldMap!=s.Map?Ui.T("区域变化"):
            oldParty!=s.Party?Ui.T("队伍变化"):oldEpoch!=f.Epoch?Ui.T("任务或对话列表变化"):
            gap-nearest>=10?Ui.T("持续远离当前任务的地图导航点"):null;
        if(why==null){Pause();return;}
        var signature=s.Key+"|"+why;
        if(pending!=signature){Pause();pending=signature;}
        if(++samples>=3)Trigger=why;
    }
    public Guide Display(Scene s)
    {
        var f=s.State!;
        if(!s.Ready)return new(Ui.T("状态插件"),s.Summary,Ui.Pick($"正在读取任务  {s.Steps.Count} / {f.Count}",$"Reading quests  {s.Steps.Count} / {f.Count}"),f.Brief,
            Ui.Pick($"数据条第 {f.Page} / {f.Pages} 页 · 保持游戏在前台",$"Page {f.Page} / {f.Pages} · Keep WoW in front"),"","",Ui.T("收齐日志后再提交，避免根据残缺进度判断。"));
        if(f.Flag=="D")return new(Ui.T("状态插件"),s.Summary,Ui.T("角色处于死亡或灵魂状态"),f.Brief,f.LogSummary,"","",Ui.T("已暂停自动规划。"));
        if(plan==null || oldEpoch!=f.Epoch || oldLevel!=s.Level || oldMap!=s.Map || oldParty!=s.Party)
            return new(Ui.T("状态插件"),s.Summary,Ui.Pick($"已读取 {s.Steps.Count} 项任务信息",$"Read {s.Steps.Count} quest entries"),f.Brief,f.LogSummary,
                Ui.English?$"Ready {s.Steps.Count(q=>q.Phase=="T")}  ·  Active {s.Steps.Count(q=>q.Phase=="W")}  ·  Failed {s.Steps.Count(q=>q.Phase=="X")}":
                $"可交 {s.Steps.Count(q=>q.Phase=="T")}  ·  进行中 {s.Steps.Count(q=>q.Phase=="W")}  ·  失败 {s.Steps.Count(q=>q.Phase=="X")}",
                Ui.T("Ctrl + Alt + R   请 AI 判断下一步"),f.Flag=="B"?Ui.T("战斗中暂停自动规划。"):Ui.T("可开启自动判断；次数受每小时额度限制。"));
        Step? At(int i)=>i<plan.Order.Length?s.Steps.Find(q=>q.Id==plan.Order[i]):null;
        var first=At(0);
        return new(Ui.T("AI 判断"),s.Summary,first?.Title??plan.Action,
            first==null?f.Brief:first.Where,first==null?f.LogSummary:string.Join(" · ",new[]{first.Detail,plan.Action}.Where(x=>x!="")),
            At(1)?.Title??"",At(2)?.Title??"",continued && f.Flag=="B"?Ui.T("战斗中 · 沿用已核对的步骤"):plan.Why);
    }
}
