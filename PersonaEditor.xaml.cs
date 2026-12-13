using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

partial class PersonaEditor:Window
{
    readonly ChatLibrary library;
    readonly VoiceRack rack;
    readonly Persona template;
    bool edit;
    int previewId;
    bool playing;
    bool Preset=>edit&&template.BuiltIn;
    record Choice(PersonaVoice? Voice,string Label)
    {
        public override string ToString()=>Label;
    }
    internal PersonaVoice? SelectedVoice=>(VoiceChoice.SelectedItem as Choice)?.Voice;

    internal PersonaEditor(ChatLibrary library,VoiceRack rack,bool edit,Persona? source=null)
    {
        this.library=library;
        this.rack=rack;
        template=source??library.Persona;
        this.edit=edit;
        InitializeComponent();
        MaxHeight=Math.Max(MinHeight,SystemParameters.WorkArea.Height);
        Configure();
        Templates.ItemsSource=library.All.ToArray();
        Templates.SelectedItem=template;
        Loaded+=(_,_)=>FocusEditor();
        Closed+=(_,_)=>StopPreview();
    }
    void FocusEditor()
    {
        if(Preset)VoiceChoice.Focus();
        else{Alias.Focus();Alias.SelectAll();}
    }
    void Configure()
    {
        Title=Heading.Text=Preset?Ui.T("设置预设声线"):edit?Ui.T("编辑人设"):Ui.T("新建人设");
        Description.Text=Preset?Ui.T("只更换这个预设的声线。想修改名字或性格，可以用它创建新人设。"):
            edit?Ui.T("修改只影响之后的回复，原来的对话会保留。"):
            Ui.T("模板会带入性格、开场白和声线，不会复制记忆与对话。");
        Templates.IsEnabled=!edit;
        Alias.IsReadOnly=Prompt.IsReadOnly=Greeting.IsReadOnly=Preset;
        Remove.Visibility=edit&&!Preset?Visibility.Visible:Visibility.Collapsed;
        CopyPreset.Visibility=Preset?Visibility.Visible:Visibility.Collapsed;
        Save.Content=edit?Ui.T("保存"):Ui.T("创建并使用");
    }
    void CopyClick(object sender,RoutedEventArgs e)
    {
        StopPreview();
        edit=false;Configure();
        Alias.Text=CopyName(template);
        FocusEditor();
    }
    static string CopyName(Persona source)=>Dialogue.Short(source.Name,24)+Ui.Pick(" · 副本"," · Copy");
    void TemplateChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Templates.SelectedItem is not Persona source)return;
        Alias.Text=edit?source.Name:CopyName(source);
        Prompt.Text=source.Style;
        Greeting.Text=source.Greeting;
        var saved=library.VoiceFor(source);
        var choices=new List<Choice>{new(null,Ui.T("跟随全局")+(rack.Active==null?"":" · "+rack.Active))};
        Choice selected=choices[0];
        foreach(var voice in rack.Choices){
            var option=new Choice(PersonaVoice.From(voice),voice.ToString());
            choices.Add(option);
            if(saved?.Matches(voice)==true)selected=option;
        }
        if(saved!=null&&selected.Voice==null){
            selected=new(saved,Ui.T("不可用")+" · "+saved.Type+" / "+saved.Name);
            choices.Add(selected);
        }
        VoiceChoice.ItemsSource=choices;
        VoiceChoice.SelectedItem=selected;
    }
    void StopPreview()
    {
        previewId++;
        if(playing)rack.Stop();
        playing=false;
        PlayVoice.Content=Ui.T("试听");
        Feedback.Text="";
    }
    void VoiceChanged(object sender,SelectionChangedEventArgs e)
    {
        StopPreview();
        var actual=rack.Resolve(SelectedVoice);
        PlayVoice.IsEnabled=actual!=null;
        VoiceInfo.Text=actual==null?Ui.T("声线不可用，请重新选择。"):
            actual.Type==Doubao.Type?Ui.T("豆包试听和朗读按量计费，文字会发送到火山引擎。"):
            Ui.T("仅影响该人设的聊天和主动搭话。路线朗读使用全局声线。");
    }
    async void PreviewClick(object sender,RoutedEventArgs e)=>await Preview();
    internal async Task Preview()
    {
        if(playing){StopPreview();return;}
        if(!PlayVoice.IsEnabled)return;
        int id=++previewId;
        playing=true;
        PlayVoice.Content=Ui.T("停止");
        Feedback.Text=Ui.T("正在试听  ·  ")+rack.Resolve(SelectedVoice);
        var error=await rack.Speak(Ui.T("我在呢。先去营地交任务，还是等队友一起出发？"),preview:true,voice:SelectedVoice);
        if(id!=previewId)return;
        playing=false;PlayVoice.Content=Ui.T("试听");
        Feedback.Text=error??Ui.T("试听完成  ·  ")+rack.Resolve(SelectedVoice);
    }
    internal void SaveChanges()
    {
        if(Preset)library.SetPresetVoice(template,SelectedVoice);
        else library.SavePersona(Alias.Text,Prompt.Text,Greeting.Text,edit,template,SelectedVoice);
    }
    void SaveClick(object sender,RoutedEventArgs e)
    {
        StopPreview();
        try{
            SaveChanges();
            DialogResult=true;
        }catch(Notice ex){Feedback.Text=ex.Message;}
        catch{Feedback.Text=Ui.T("本地配置保存失败。");}
    }
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        StopPreview();
        if(!edit||Preset||MessageBox.Show(this,Ui.T("将删除该人设、所有模式下的对话和固定记忆。确定继续？"),
            template.Name,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{library.DeletePersona(template);DialogResult=true;}
        catch{Feedback.Text=Ui.T("本地配置保存失败。");}
    }
}
