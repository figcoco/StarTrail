using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StarTrail;

public partial class CompanionPanel
{
    record MemoryRow(string Label,MemoryLine Line);
    readonly Func<DigestJob,CancellationToken,Task<(string Text,int? Tokens)>> summarize;
    CancellationTokenSource? digest;
    bool loadingMemory;
    string digestStatus="";
    void CancelDigest()
    {
        var pending=digest;digest=null;
        pending?.Cancel();
        digestStatus="";
    }
    void StartDigest(Exchange turn,bool manual=false)
    {
        if(Library is not {Learning:true} library)return;
        try{
            // Local evidence is recorded immediately, including during a pending model request.
            var job=library.LearnTurn(turn,manual);
            if(job!=null){
                // Keep the previous local checkpoint if a slow refinement spans an entire interval.
                // Advancing on schedule prevents the oldest turn of the next window being lost.
                if(digest!=null)CancelDigest();
                library.Accept(job,job.Local());
                if(library.Options.ModelSummary)_=RefineDigest(library,job);
                else digestStatus=Ui.T("已在本机整理");
            }
            if(MemoryPage.Visibility==Visibility.Visible)LoadMemoryPanel();
        }catch{HintText(Ui.T("自动记忆暂不可用，本次只使用近期对话。"));}
    }
    async Task RefineDigest(ChatLibrary library,DigestJob job)
    {
        using var source=digest=new CancellationTokenSource(TimeSpan.FromSeconds(40));
        digestStatus=Ui.T("正在整理摘要…");
        try{
            var response=await summarize(job,source.Token);
            if(digest!=source||source.IsCancellationRequested||shutdown||Library!=library)return;
            library.Accept(job,job.Parse(response.Text));
            digestStatus=Ui.T("模型摘要已更新")+(response.Tokens==null?"":" · "+response.Tokens+" tokens");
        }catch{
            if(digest==source)digestStatus=Ui.T("模型摘要未完成，已保留本机摘要。");
        }finally{
            if(digest==source){
                digest=null;
                if(!shutdown&&MemoryPage.Visibility==Visibility.Visible)LoadMemoryPanel();
            }
        }
    }
    void ShowFixed(bool pins)
    {
        FixedMemoryPanel.Visibility=VisibleIf(pins);AutoMemoryPanel.Visibility=VisibleIf(!pins);
        AutoMemoryTab.Foreground=(Brush)FindResource(pins?"Ink":"Mint");
        PinsTab.Foreground=(Brush)FindResource(pins?"Mint":"Ink");
    }
    void PinsTabClick(object sender,RoutedEventArgs e)=>ShowFixed(true);
    void AutoTabClick(object sender,RoutedEventArgs e)=>ShowFixed(false);
    internal void LoadMemoryPanel()
    {
        loadingMemory=true;
        try{
            var library=Library;
            var opt=library?.Options??new();
            ShowFixed(FixedMemoryPanel.Visibility==Visibility.Visible);
            if(TierChoice.Items.Count==0)TierChoice.ItemsSource=new[]{Ui.T("节省"),Ui.T("均衡"),Ui.T("沉浸"),Ui.T("自定义")};
            TierChoice.IsEnabled=library!=null;
            TierChoice.SelectedIndex=Math.Clamp(opt.Tier,0,3);
            CustomBudget.Visibility=VisibleIf(opt.Tier==3);
            WindowCount.Text=opt.Window.ToString();DigestInterval.Text=opt.Interval.ToString();TokenLimit.Text=opt.Budget.ToString();
            TierInfo.Text=Ui.Pick($"最近 {opt.Turns} 轮 · 每 {opt.Every} 轮整理 · 历史约 {opt.Limit:N0} tokens",
                $"Last {opt.Turns} turns · Digest every {opt.Every} · ~{opt.Limit:N0} history tokens");
            HistoryHelp.Text=library?.Enabled==true?
                Ui.T("预算只估算历史文本，工具另计。模型摘要每次额外发送一次本段对话文字，关闭后仅在本机整理。"):
                Ui.T("仅本次临时聊天，已有历史保留但不读取。重新开启后可继续旧对话。");
            MemorySpeaker.Text=Speaker+"  ·  "+Ui.T("自动记忆");
            Learn.IsEnabled=library?.Enabled==true;
            Learn.IsChecked=opt.Learn;
            AiDigest.IsChecked=opt.ModelSummary;
            SharedNotes.IsChecked=opt.Share;
            SemanticSearch.IsChecked=opt.SemanticSearch&&Semantic.Installed;
            bool ready=library?.Learning==true;
            AiDigest.IsEnabled=SharedNotes.IsEnabled=ready;
            SemanticSearch.IsEnabled=ready&&Semantic.Installed;
            SemanticSearch.ToolTip=Semantic.Installed?Ui.T("使用本机 CPU 匹配相近含义，不上传向量。"):Ui.T("未安装向量模型，使用本机关键词匹配。");
            DigestNow.IsEnabled=ready&&library?.Active?.Count>0&&digest==null;
            var rows=new List<MemoryRow>();
            AutoLines.ItemsSource=null;
            if(ready&&library!=null){
                if(library.Active is {} card&&library.CurrentMemo is {Summary.Length:>0} memo){
                    string source=memo.ByModel?Ui.T("模型摘要"):Ui.T("本机摘要");
                    rows.Add(new(Ui.T("本段对话")+" · "+source+" · "+memo.Through,new(card.Id,"summary",memo.Summary,memo.Through)));
                }
                var titles=library.List.ToDictionary(c=>c.Id,c=>c.Title);
                foreach(var line in library.Lines()){
                    string kind=line.Kind=="facts"?Ui.T("长期偏好与经历"):Ui.T("称呼与共同经历");
                    rows.Add(new(kind+" · "+titles[line.Chat],line));
                }
            }
            AutoLines.ItemsSource=rows;
            RemoveAuto.IsEnabled=ClearAuto.IsEnabled=rows.Count>0;
            MemoryStatus.Text=!ready?Ui.T("自动记忆已暂停。近期上下文仍可使用。"):
                digestStatus!=""?digestStatus:opt.Share?
                Ui.T("摘要仅限当前对话。偏好和相处习惯在同一账号、人设、模式和笔记本内共享。"):
                Ui.T("仅使用本段对话的自动记忆。固定记忆独立管理。");
        }catch{
            AutoLines.ItemsSource=null;
            MemoryStatus.Text=Ui.T("自动记忆暂不可用，本次只使用近期对话。");
        }finally{loadingMemory=false;}
    }
    void SaveMemoryOptions(MemoryOptions opt)
    {
        if(Library==null)return;
        if(Engaged)Stop();
        CancelDigest();
        Guard(()=>{
            Library.Configure(opt);
            if(Library.Active is {Count:>0} card){
                dialogue.Clear();
                foreach(var pair in Library.Read(card.Count,opt.Turns))dialogue.Add(pair);
            }
            HintText(Ui.T("记忆设置已保存。"));
        });
        LoadMemoryPanel();
    }
    void TierChanged(object sender,SelectionChangedEventArgs e)
    {
        if(loadingMemory||Library==null||TierChoice.SelectedIndex<0)return;
        SaveMemoryOptions(Library.Options with{Tier=TierChoice.SelectedIndex});
    }
    void MemoryToggle(object sender,RoutedEventArgs e)
    {
        if(loadingMemory||Library==null)return;
        SaveMemoryOptions(Library.Options with{Learn=Learn.IsChecked==true,Share=SharedNotes.IsChecked==true,
            ModelSummary=AiDigest.IsChecked==true,SemanticSearch=!Semantic.Installed?Library.Options.SemanticSearch:SemanticSearch.IsChecked==true});
    }
    void SaveBudget(object sender,RoutedEventArgs e)
    {
        if(Library==null)return;
        if(!int.TryParse(WindowCount.Text,out int turns)||turns is <1 or >100||
            !int.TryParse(DigestInterval.Text,out int interval)||interval is <5 or >50||
            !int.TryParse(TokenLimit.Text,out int budget)||budget is <1500 or >60000){
            HintText(Ui.T("请输入 1–100 轮、5–50 轮摘要间隔和 1500–60000 历史预算。"));return;
        }
        SaveMemoryOptions(Library.Options with{Tier=3,Window=turns,Interval=interval,Budget=budget});
    }
    void DigestClick(object sender,RoutedEventArgs e)
    {
        if(Library?.Active is not {Count:>0} card||digest!=null)return;
        Guard(()=>StartDigest(Library.Read(card.Count,1).Single(),true));
    }
    void RemoveLearned(object sender,RoutedEventArgs e)
    {
        if(Library==null||AutoLines.SelectedItem is not MemoryRow row){HintText(Ui.T("请先选择一条记忆。"));return;}
        CancelDigest();
        Guard(()=>{
            if(row.Line.Kind=="summary")Library.ClearSummary();else Library.Forget(row.Line);
            HintText(Ui.T("已删除自动记忆，原始对话保留。"));
        });
        LoadMemoryPanel();
    }
    void ClearLearned(object sender,RoutedEventArgs e)
    {
        if(Library==null)return;
        string label=Library.Options.Share?Ui.T("清空此人设在当前模式和笔记本下所有对话的自动记忆和摘要？原始对话和固定记忆会保留。"):Ui.T("清空本段对话的摘要和自动记忆？原始对话和固定记忆会保留。");
        if(MessageBox.Show(host,label,
            Ui.T("确认清空"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        CancelDigest();
        Guard(()=>Library.ClearAutomatic());
        LoadMemoryPanel();
    }
}
