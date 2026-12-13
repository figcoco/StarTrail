using System.Globalization;

namespace StarTrail;

record Step(int Id, string Phase,string Name,int Map,string Zone,string X,string Y,int? Yards,int? Progress,int Level,bool Elite,string Note)
{
    public string Title => (Phase switch {"P"=>Ui.T("接取"),"T"=>Ui.T("交付"),"X"=>Ui.T("失败"),_=>Ui.T("推进")})+" · "+Name;
    public string Where => string.Join("  ",new[]{Zone,X!=""&&Y!=""?$"{X}, {Y}":"",Yards!=null?Ui.Pick($"约 {Yards} 码",$"~{Yards} yd"):""}.Where(s=>s!=""));
    public string Detail => string.Join(" · ",new[]{Elite?Ui.T("精英"):"",Progress!=null?$"{Progress}%":"",Note}.Where(s=>s!=""));
}
record Scene(int Level,int Map,string Zone,string X,string Y,int Free,string Party,string Book,List<Step> Steps,int Revision,StateFeed? State=null)
{
    public bool Ready=>State==null || Steps.Count==State.Count;
    public string Key => $"{State?.Epoch}/{Level}/{Map}/{Party}/{Book}/"+string.Join(",",Steps.Select(q=>$"{q.Id}{q.Phase}").Order());
    public string Summary => $"Lv.{Level}    {Zone}" + (X==""?"":$"  {X}, {Y}");
    public string Compact() => State!=null ? State.Describe(this) : $"等级{Level} 当前区{Zone} {X},{Y} 空任务位{Free} 手册{Book} 队伍{Party}(S单人/L队长/F跟随)\n"+
        string.Join("\n",Steps.Select(q=>$"{q.Id} {q.Title} 等级{q.Level} {q.Where} {q.Detail}"));
    public static Scene Parse(string data)
    {
        if(data.StartsWith("ST2|",StringComparison.Ordinal))return StateFeed.Parse(data);
        string[] lines=data.Split('\n'), h=lines[0].Split('|');
        int? Num(string v,int max) => int.TryParse(v,NumberStyles.None,CultureInfo.InvariantCulture,out int x) && x<=max ? x:null;
        int Req(string s,int max=9999999) => Num(s,max)??throw new FormatException();
        string Pos(string v) => v=="" || (double.TryParse(v,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out double x) && x>=0 && x<=100) ? v : throw new FormatException();
        if(h.Length!=10 || h[0]!="ST1" || h[7] is not ("S" or "L" or "F") || lines.Length>7 ||
           Req(h[1],255)<1 || data.Any(c=>char.IsControl(c)&&c!='\n')) throw new FormatException();
        var list=new List<Step>();
        int map=Req(h[2]);
        foreach(var line in lines.Skip(1)){
            var f=line.Split('|');
            if(f.Length!=12 || f[1] is not ("P" or "W" or "T") || f[2]=="") throw new FormatException();
            int id=Req(f[0]), zone=Req(f[3]);
            if(id==0 || list.Any(x=>x.Id==id)) throw new FormatException();
            list.Add(new(id,f[1],f[2],zone,zone==0?Ui.T("待定位"):zone==map?h[3]:f[4],Pos(f[5]),Pos(f[6]),Num(f[7],999999),
                Num(f[8],100),Req(f[9],255),f[10]=="1",f[11]));
        }
        return new(Req(h[1]),map,h[3],Pos(h[4]),Pos(h[5]),Req(h[6],999),h[7],h[8],list,Req(h[9],65535));
    }
}

static class Lens
{
    // Preserve the readback budget for both old horizontal stripes and the compact block.
    public const int ScanWidth=480,ScanHeight=110;
    static readonly int[] Header=[0,63,0,63,48,12,3,63,0,21,42,63];
    public static Scene? Read(byte[] bgra, int width, int height)
    {
        if(width<=0||height<=0||bgra.Length!=(long)width*height*4) return null;
        return Scan(bgra,width,height,48,2)??Scan(bgra,width,height,120,3);
    }
    static Scene? Scan(byte[] bgra,int width,int height,int columns,int pitch)
    {
        int rows=960/columns,corner=Math.Min(width,ScanWidth);
        int maxX=corner-1-(columns-1)*pitch,maxY=height-1-(rows-1)*pitch;
        for(int y=maxY;y>=Math.Max(0,height-ScanHeight);y--)
        for(int x=0;x<=maxX;x++){
            int i=(y*width+x)*4;
            if(bgra[i]>60 || bgra[i+4*pitch]<185 || bgra[i+8*pitch]>60 || bgra[i+12*pitch]<185) continue;
            int At(int n)=>i+((n/columns)*width+n%columns)*pitch*4;
            int Match(int n) {
                int p=At(n), value=0;
                for(int c=2;c>=0;c--) {
                    int a=bgra[At(8)+c],b=bgra[At(9)+c],d=bgra[At(10)+c],e=bgra[At(11)+c];
                    int v=bgra[p+c]*2;
                    value=value*4+(v<a+b?0:v<b+d?1:v<d+e?2:3);
                }
                return value;
            }
            int j=0;
            while(j<Header.Length && Match(j)==Header[j]) j++;
            if(j!=Header.Length) continue;
            byte[] packet=new byte[711];
            int count=packet.Length;
            for(int k=0;k<count;k+=3) {
                int v=(Match(j++)<<18)|(Match(j++)<<12)|(Match(j++)<<6)|Match(j++);
                packet[k]=(byte)(v>>16);packet[k+1]=(byte)(v>>8);packet[k+2]=(byte)v;
                if(k==0) {count=4+packet[0]*256+packet[1]; if(count>709 || count<15)break;}
            }
            if(count>709||count<15) continue;
            int a1=0,a2=0;
            for(int k=4;k<count;k++) {a1=(a1+packet[k])%255;a2=(a2+a1)%255;}
            if(packet[2]!=a1 || packet[3]!=a2) continue;
            try { return Scene.Parse(new UTF8Encoding(false,true).GetString(packet,4,count-4)); }
            catch(Exception ex) when(ex is FormatException or DecoderFallbackException) { }
        }
        return null;
    }
}

record Guide(string Source,string Location,string Head,string Where,string Detail,string Next,string Then,string Why);
record Advice(string Why,int[] Order, Guide? Vision=null,string Action="");

sealed class Navigator
{
    readonly Decision decision=new();
    public Scene? Current {get;private set;}
    string? deviation;
    public string? Deviation => Current?.State!=null?decision.Trigger:deviation;
    string? pending,why;
    int confirmations;
    int? nearest,sideQuest;
    Step? anchor;
    int anchorMap;
    List<Step> preferred=[];
    public void Pause(){decision.Pause();deviation=pending=null;sideQuest=null;confirmations=0;}
    public void Reset(){decision.Reset();Current=null;why=null;Pause();nearest=null;preferred.Clear();anchor=null;}
    public List<Step> Ordered(Scene s) {
        var order=preferred.Select(p=>s.Steps.FirstOrDefault(q=>p.Id==q.Id && p.Phase==q.Phase)).OfType<Step>().ToList();
        order.AddRange(s.Steps.Where(x=>!order.Contains(x)));
        return order;
    }
    void Rebase(Scene s) {
        anchor=Ordered(s).FirstOrDefault();
        nearest=anchor?.Yards; anchorMap=s.Map;
        Pause();
    }
    public void Apply(Scene captured,Advice a)
    {
        if(Current==null || !Current.Ready || Current.Key!=captured.Key || Current.State?.Flag!=captured.State?.Flag)
            throw new Notice(Ui.T("任务已变化，本次建议已丢弃。"));
        if(Current.State!=null){decision.Set(Current,a);return;}
        preferred=a.Order.Select(id=>Current.Steps.Single(t=>t.Id==id)).ToList();
        why=a.Why; Rebase(Current);
    }
    public void Observe(Scene now)
    {
        if((Current?.State==null)!=(now.State==null))Reset();
        var prev=Current; Current=now;
        if(now.State!=null){decision.Observe(now);return;}
        if(prev==null || now.Level<prev.Level || now.Party!=prev.Party || now.Book.Split('·')[0]!=prev.Book.Split('·')[0]){
            preferred.Clear(); why=null;Rebase(now);return;
        }
        if(preferred.Count>0 && (prev.Map!=now.Map || !now.Steps.Any(q=>q.Id==preferred[0].Id && q.Phase==preferred[0].Phase))){
            preferred.Clear();why=null;
        }
        if(now.Party=="F" || now.Steps.Count<2 || anchor==null || now.Map==0) {Rebase(now);return;}
        Step? same=now.Steps.FirstOrDefault(q=>q.Id==anchor.Id && q.Phase==anchor.Phase);
        string? reason=null;
        if(now.Map!=anchorMap && anchor.Map!=now.Map && now.Steps.Any(q=>q.Map==now.Map))
            reason=Ui.T("进入计划外区域");
        else if(same==null || (same.Progress??0)>(anchor.Progress??0)) {Rebase(now);return;}
        else {
            // A side objective is interesting only outside the visible three-step route.
            // Progress on any already planned objective is a normal, free local update.
            var old=Ordered(prev);
            if(Ordered(now)[0].Id!=same.Id){Rebase(now);return;}
            foreach(var side in old.Skip(3)){
                if(side.Phase=="W" && now.Steps.Any(q=>q.Id==side.Id && q.Phase=="W" && q.Progress>(side.Progress??0)))
                    sideQuest=side.Id;
            }
            if(sideQuest!=null && same.Yards>300 && Ordered(now).Skip(3).Any(q=>q.Id==sideQuest && q.Phase=="W"))
                reason=Ui.T("正在推进原路线以外的任务");
            if(same.Yards is int distance) {
                nearest=Math.Min(nearest??distance,distance);
                if(distance-nearest>=240 && now.Steps.Any(q=>q.Id!=same.Id && q.Yards<distance-150))
                    reason=Ui.T("持续远离原目标，附近有更近的任务");
            }
            if(same.Phase!="T" && same.Level>=now.Level+5 && now.Steps.Any(q=>q.Id!=same.Id && q.Level>0 && q.Level<=now.Level+2))
                reason=Ui.T("原目标等级偏高，已有适级备选");
            if(same.Phase=="P" && now.Free==0 && now.Steps.Any(q=>q.Phase=="T"))
                reason=Ui.T("日志已满，优先腾出任务位");
        }
        if(reason==null) {
            Pause();
            if(same==null || anchorMap!=now.Map || Ordered(now)[0].Id!=anchor.Id) Rebase(now);
            return;
        }
        if(reason!=pending){pending=reason;confirmations=0;}
        deviation=++confirmations>=3 ? reason:null;
    }
    public Guide Display()
    {
        var s=Current!;
        if(s.State!=null)return decision.Display(s);
        var steps=Ordered(s);
        string Line(int i) => i>=steps.Count?"":steps[i].Title+(steps[i].Yards is int d?Ui.Pick($"   ·   {d} 码",$"   ·   {d} yd"):"");
        var first=steps.FirstOrDefault();
        return new(preferred.Count>0?Ui.T("AI 重排"):s.Party=="F"?Ui.T("跟随队长"):Ui.T("同行升级"),s.Summary,
            first?.Title??Ui.T("暂无候选任务"), first?.Where??Ui.T("展开任务日志，按 Ctrl + Alt + G 看图"),
            first?.Detail??s.Book,Line(1),Line(2),Deviation??why??s.Book);
    }
}
