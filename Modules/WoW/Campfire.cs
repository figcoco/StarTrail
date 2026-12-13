namespace StarTrail;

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
