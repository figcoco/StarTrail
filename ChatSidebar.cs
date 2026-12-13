using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

public partial class MainWindow
{
    ChatLibrary? sidebar;
    readonly HashSet<string> collapsed=[],showAll=[];
    string? selectedGroup;
    Guid? selectedThread;
    void ToggleFilter(object sender,RoutedEventArgs e)
    {
        bool show=FilterTitle.Visibility!=Visibility.Visible;
        FilterTitle.Visibility=VisibleIf(show);
        if(show)FilterTitle.Focus();else FilterTitle.Clear();
    }
    void FilterChanged(object sender,TextChangedEventArgs e)
    {
        if(PersonaGroups==null)return;
        RenderGroups();TreeScroll.ScrollToTop();
    }
    internal void DisplayLibrary(CompanionPanel owner,ChatLibrary? library)
    {
        if(PanelHost.Content!=owner)return;
        if(sidebar!=library){
            sidebar=library;selectedGroup=null;selectedThread=null;
            collapsed.Clear();showAll.Clear();FilterTitle.Visibility=Visibility.Collapsed;
            FilterTitle.Clear();TreeScroll.ScrollToTop();
        }
        AddPersona.IsEnabled=SearchChats.IsEnabled=library!=null;
        bool changed=selectedGroup!=library?.Persona.Id||selectedThread!=library?.Active?.Id;
        if(changed&&library!=null){
            selectedGroup=library.Persona.Id;
            selectedThread=library.Active?.Id;
            collapsed.Remove(selectedGroup);FilterTitle.Clear();
        }
        RenderGroups(changed);
    }
    void RenderGroups(bool reveal=false)
    {
        PersonaGroups.Children.Clear();
        var library=sidebar;
        HistoryCaption.Visibility=VisibleIf(library?.Enabled!=true);
        HistoryCaption.Text=library==null?Ui.T("历史记录不可用"):Ui.T("临时对话 · 不保存");
        if(library==null)return;
        string term=FilterTitle.Text.Trim();
        bool Match(string text)=>text.Contains(term,StringComparison.OrdinalIgnoreCase);
        var current=library.Persona;
        var active=library.Active;
        FrameworkElement? target=null;
        foreach(var profile in library.All.OrderBy(p=>p.BuiltIn)){
            string id=profile.Id;
            bool selected=current.Id==id;
            ChatCard[] cards;
            try{cards=library.ListFor(id).Where(c=>Match(profile.Name)||Match(c.Title)).ToArray();}
            catch{cards=[];} // An unreadable inactive notebook must not block other groups.
            if(!Match(profile.Name)&&cards.Length==0)continue;
            bool open=term!=""||!collapsed.Contains(id)&&(selected||cards.Length>0||showAll.Contains(id));
            var group=new PersonaGroup(profile,selected,open,!library.Enabled);
            PersonaGroups.Children.Add(group);
            void Toggle(){
                if(term!=""){FilterTitle.Clear();return;}
                if(open)collapsed.Add(id);
                else{collapsed.Remove(id);if(cards.Length==0)showAll.Add(id);}
                RenderGroups();
            }
            void Open(Guid? thread=null,bool create=false){
                collapsed.Remove(id);FilterTitle.Clear();
                companion?.Activate(l=>{
                    if(l.Persona.Id!=id)l.Switch(id);
                    if(create)l.New();
                    else if(thread!=null)l.Select(thread.Value);
                });
            }
            group.Toggle.Click+=(_,_)=>Toggle();
            group.Pick.Click+=(_,_)=>{
                if(!selected)Open();
                else if(page=="chat")Toggle();
                else Go("chat");
            };
            group.Compose.Click+=(_,_)=>Open(create:true);
            group.Manage.Click+=(_,_)=>companion?.OpenEditor(true,profile);
            if(selected)target=group.Header;
            if(!open)continue;
            if(cards.Length==0)group.AddRow(library.Enabled?Ui.T("＋  新对话"):Ui.T("＋  临时对话"),()=>Open(create:true));
            const int preview=4;
            bool full=showAll.Contains(id)||term!="";
            var visible=cards.AsEnumerable();
            if(!full){
                visible=cards.Take(preview);
                if(selected&&active!=null&&!visible.Contains(active))visible=cards.Take(preview-1).Append(active);
            }
            foreach(var card in visible){
                bool chosen=card.Id==active?.Id;
                group.AddRow(card.Title,()=>{
                    if(chosen){FilterTitle.Clear();Go("chat");}
                    else Open(card.Id);
                },card,chosen);
                if(chosen)target=group.ThreadRows.Children[^1] as FrameworkElement;
            }
            if(cards.Length>preview&&term==""){
                group.AddRow(full?Ui.T("收起"):Ui.T("展开显示"),()=>{
                    if(full)showAll.Remove(id);else showAll.Add(id);
                    RenderGroups();
                });
            }
        }
        if(PersonaGroups.Children.Count==0){
            HistoryCaption.Text=Ui.T("没有匹配的人设或对话");HistoryCaption.Visibility=Visibility.Visible;
        }
        if(reveal&&target!=null)Dispatcher.BeginInvoke(()=>{if(target.IsVisible)target.BringIntoView();});
    }
    internal void UpdateThreadDetail(ChatCard card)
    {
        foreach(var group in PersonaGroups.Children.OfType<PersonaGroup>().Where(g=>g.Profile.Id==card.PersonaId))
            foreach(var row in group.ThreadRows.Children.OfType<Button>().Where(b=>Equals(b.Tag,card.Id)))
                row.ToolTip=card.Title+"\n"+card.Detail;
    }
    void CreatePersona(object sender,RoutedEventArgs e)=>companion?.OpenEditor(false);
}

public partial class CompanionPanel
{
    internal ChatLibrary? Library {get;private set;}
    readonly List<ChatLink> currentLinks=[];
    int olderCount;
    internal VoiceRack VoicesForEditor=>rack;
    string Speaker=>Library?.Persona.Name??Ui.T("星径");
    internal void Activate(Action<ChatLibrary> action)
    {
        Stop();
        try{
            if(Library!=null)action(Library);
            camp.Reset();Draft.Clear();ResetChat();host.Go("chat");Draft.Focus();
        }catch(Exception ex){
            ResetChat();HintText(ex is Notice?ex.Message:Ui.T("本地配置保存失败。"));
        }
    }
    internal void OpenEditor(bool edit,Persona? source=null)
    {
        if(Library==null)return;
        Stop();
        var editor=new PersonaEditor(Library,rack,edit,source){Owner=host};
        editor.ShowDialog();
        SyncAfterEditor();
    }
    internal void SyncAfterEditor()
    {
        if(book!=Library?.Pins)Activate(_=>{});
        else RefreshThreads();
    }
    void RefreshThreads()
    {
        var card=Library?.Active;
        host.DisplayLibrary(this,Library);
        ThreadTitle.Text=Speaker+"   /   "+(card?.Title??(Library?.Enabled==true?Ui.T("新对话"):Ui.T("临时对话")));
        ThreadTitle.ToolTip=ThreadTitle.Text;
        RenameChat.Visibility=DeleteChat.Visibility=VisibleIf(card!=null);
        HistoryEnabled.IsEnabled=Library!=null;
        HistoryEnabled.IsChecked=Library?.Enabled==true;
        UpdateVoiceLabel();
        PinHeading.Text=Ui.T("固定记忆")+"  ·  "+Speaker;
    }
    void HistoryChanged(object sender,RoutedEventArgs e)
    {
        Stop();
        Guard(()=>{
            Library?.Enable(HistoryEnabled.IsChecked==true);
            Draft.Clear();ResetChat();
            HintText(Library?.Enabled==true?Ui.T("对话历史已开启。"):Ui.T("临时对话 · 不保存"));
        });
        RefreshThreads();
    }
    void RenameThread(object sender,RoutedEventArgs e)
    {
        if(Library?.Active is not {} active)return;
        if(Input(Ui.T("重命名"),64,active.Title) is string title)
            Guard(()=>{Library.Rename(title);RefreshThreads();});
    }
    void DeleteThread(object sender,RoutedEventArgs e)
    {
        if(Library?.Active is not {} active)return;
        Stop();
        if(MessageBox.Show(host,Ui.T("删除这段对话和它的历史记录？固定记忆会保留。"),
            active.Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            Activate(l=>l.Delete());
    }
    internal void ResetChat()
    {
        CancelDigest();
        if(Library!=null){
            Library.Mode(host.General);
            book=Library.Pins;
        }
        dialogue.Clear();Chat.Children.Clear();host.Caption("");
        RefreshMemory();RefreshThreads();
        if(MemoryPage.Visibility==Visibility.Visible)LoadMemoryPanel();
        olderCount=0;Earlier.Visibility=Visibility.Collapsed;
        if(Library?.Active is {Count:>0} active){
            try{
                var rows=Library.Read(active.Count,Math.Max(16,Library.Options.Turns));
                olderCount=Math.Max(0,active.Count-16);
                foreach(var row in rows)dialogue.Add(row);
                foreach(var row in rows.TakeLast(16))ShowPair(row);
                Earlier.Visibility=VisibleIf(olderCount>0);
                Scroll.ScrollToEnd();
            }catch{Line(Ui.T("提示"),Ui.T("历史记录读取失败，请新建对话。"));}
            return;
        }
        if(Library?.Persona is {} p&&p.Id!=Persona.DefaultId){
            Line(Speaker,p.Greeting==""?p.Name:p.Greeting);
        }else if(host.General){
            Line(Speaker,Ui.T("今天玩什么？告诉我游戏名，或者选好窗口，让我看看你的画面。"));
        }else Line(Speaker,Ui.T("我在。想聊聊今天的目标，还是看看手头哪个任务顺路？"));
        Line(Ui.T("提示"),Library?.Enabled==true?Ui.T("问答会自动保存。左侧可切换人设，或新建一段独立对话。"):Ui.T("临时对话 · 不保存"));
    }
    void ShowPair(Exchange pair)
    {
        Line(Ui.T("你")+(pair.Voice?Ui.T(" · 语音"):""),pair.Question,false);
        foreach(var link in pair.Links)Reference(link.Url,link.Title,true);
        Line(Speaker,pair.Answer,false);
    }
    void EarlierClick(object sender,RoutedEventArgs e)
    {
        if(Library==null||olderCount<=0)return;
        try{
            var batch=Library.Read(olderCount,16);
            double height=Scroll.ExtentHeight,offset=Scroll.VerticalOffset;
            var tail=Chat.Children.Cast<UIElement>().ToArray();
            Chat.Children.Clear();
            foreach(var pair in batch)ShowPair(pair);
            foreach(var child in tail)Chat.Children.Add(child);
            olderCount-=batch.Count;
            Earlier.Visibility=VisibleIf(olderCount>0);
            Scroll.UpdateLayout();
            Scroll.ScrollToVerticalOffset(offset+Scroll.ExtentHeight-height);
        }catch{HintText(Ui.T("历史记录读取失败，请新建对话。"));}
    }
    internal async Task<ConversationContext> HistoryContext(string question,CancellationToken ct)
    {
        try{
            if(Library!=null)return await Library.ContextAsync(question,dialogue,ct);
        }catch(OperationCanceledException){throw;}
        catch{HintText(Ui.T("自动记忆暂不可用，本次只使用近期对话。"));}
        return ConversationContext.Fit(dialogue.Snapshot(),"",dialogue.LastEvent,Library?.Options??new());
    }
    internal void TrimChat()
    {
        if(Chat.Children.Count<=110)return;
        if(Library?.Active is {Count:>0} active){
            try{
                var rows=Library.Read(active.Count,16);
                Chat.Children.Clear();
                foreach(var row in rows)ShowPair(row);
                olderCount=active.Count-rows.Count;
                Earlier.Visibility=VisibleIf(olderCount>0);
                return;
            }catch{}
        }
        while(Chat.Children.Count>60)Chat.Children.RemoveAt(0);
    }
    internal void RecordExchange(string question,string answer,bool voice)
    {
        var pair=new Exchange(question,answer,voice,currentLinks.Take(6).ToArray());
        dialogue.Add(pair);
        if(Library?.Enabled!=true)return;
        try{
            var current=Library.Active;
            bool moved=current==null||current.Count==0||Library.List.FirstOrDefault()?.Id!=current.Id;
            Library.Append(pair);
            if(moved)RefreshThreads();
            else host.UpdateThreadDetail(Library.Active!);
        }catch{HintText(Ui.T("本轮未保存，请检查本机数据目录。"));return;}
        StartDigest(pair);
    }
}
