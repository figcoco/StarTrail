using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace StarTrail;

public partial class PacksWindow:Window
{
    readonly VoiceRack rack;
    VoiceSettings Config=>rack.Settings;
    string? reference;
    string? EventId=>Campfire.Events.Keys.ElementAtOrDefault(EventList.SelectedIndex);
    internal PacksWindow(VoiceRack voices)
    {
        rack=voices;
        InitializeComponent();
        MaxHeight=Math.Max(MinHeight,SystemParameters.WorkArea.Height);
        EventList.ItemsSource=Campfire.Events.Values.Select(Ui.T);EventList.SelectedIndex=0;
        Lang.ItemsSource=new[]{"zh","ja","en","yue","ko","auto"};Lang.SelectedIndex=0;
        Refresh();
        Closed+=(_,_)=>rack.Stop();
    }
    void Refresh()
    {
        EnginePath.Text=Config.Piper==""?Ui.T("尚未选择引擎"):Config.Piper;
        EnginePath.ToolTip=EnginePath.Text;
        Added.ItemsSource=Config.Extras;
        Added.SelectedItem=Config.Selected;
        if(Added.SelectedIndex<0&&Added.Items.Count>0)Added.SelectedIndex=0;
        ShowClip(null,null);
    }
    void Try(Action action)
    {
        try{action();}
        catch(Exception e){Status.Text=e is Notice?e.Message:Ui.T("文件读取或保存失败，请检查格式、路径和权限。");}
    }
    string? Choose(string filter)
    {
        var picker=new OpenFileDialog{Filter=filter,CheckFileExists=true,Multiselect=false};
        return picker.ShowDialog(this)==true?picker.FileName:null;
    }
    void Save(VoiceSettings updated,string label)
    {
        rack.Stop();rack.Change(updated);Refresh();Status.Text=label;
    }
    void Add(Timbre choice)
    {
        var list=(Config.Extras??[]).Where(v=>v.Type!=choice.Type||v.Path!=choice.Path).ToList();
        list.Add(choice);Save(Config with {Selected=choice,Extras=list},Ui.T("已选中 ")+choice+"。");
    }
    void ShowClip(object? sender,SelectionChangedEventArgs? e)
    {
        if(EventId is not string id)return;
        ClipPath.Text=Config.Clips?.GetValueOrDefault(id)??Ui.T("合成语音 · 可指定 WAV、MP3、OGG Vorbis，单段最长 30 秒。");
        ClipPath.ToolTip=ClipPath.Text;
    }
    void PickClip(object sender,RoutedEventArgs e)=>Try(()=>{
        if(EventId is not string id||Choose(Ui.T("短音频|*.wav;*.mp3;*.ogg")) is not string file)return;
        using var test=VoiceRack.OpenClip(file);
        var clips=new Dictionary<string,string>(Config.Clips??[]){[id]=file};
        Save(Config with {Clips=clips},Ui.T("已替换「")+Campfire.Events[id]+Ui.T("」提示音。"));
    });
    void FolderClick(object sender,RoutedEventArgs e)=>Try(()=>{
        var dialog=new OpenFolderDialog{Title=Ui.T("选择含有事件音频的文件夹（命名示例：升级.ogg、复活.wav）")};
        if(dialog.ShowDialog(this)!=true)return;
        var clips=VoiceRack.ReadFolder(dialog.FolderName);
        var matched=string.Join("、",clips.Keys.Select(k=>Campfire.Events[k]));
        if(MessageBox.Show(this,Ui.T("使用新语音包：")+matched+Ui.T("。未匹配的事件会恢复合成语音，原音频文件保留。"),Ui.T("切换预录音"),MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        Save(Config with {Clips=clips},Ui.T("已切换 ")+clips.Count+Ui.T(" 个事件：")+matched);
    });
    void ResetClip(object sender,RoutedEventArgs e)=>Try(()=>{
        if(EventId is not string id)return;
        var clips=new Dictionary<string,string>(Config.Clips??[]);clips.Remove(id);
        Save(Config with {Clips=clips},Ui.T("此事件已恢复合成语音。"));
    });
    async void Preview(object sender,RoutedEventArgs e)
    {
        if(rack.Busy){rack.Stop();return;}
        Status.Text=Ui.T("正在试听，再点一次停止。");
        Status.Text=await rack.Speak(Ui.T("这是星径的")+EventList.SelectedItem+Ui.T("提示。"),EventId,preview:true)??Ui.T("试听结束。");
    }
    void PickEngine(object sender,RoutedEventArgs e)=>Try(()=>{
        if(Choose(Ui.T("Piper 引擎|piper.exe")) is not string file)return;
        if(!Path.GetFileName(file).Equals("piper.exe",StringComparison.OrdinalIgnoreCase))throw new Notice(Ui.T("请选择 piper.exe。"));
        if(MessageBox.Show(this,Ui.T("每次合成时都会运行此程序，请确认这是你信任的 Piper 引擎：\n")+file,Ui.T("选择本地程序"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
            Save(Config with {Piper=VoiceRack.Local(file,".exe")},Ui.T("引擎已保存。现在可以添加 Piper 模型。"));
    });
    void PickModel(object sender,RoutedEventArgs e)=>Try(()=>{
        if(!File.Exists(Config.Piper))throw new Notice(Ui.T("请先选择 piper.exe。"));
        if(Choose(Ui.T("Piper 音色|*.onnx")) is string file)
            Add(new(Path.GetFileNameWithoutExtension(file),"Piper",VoiceRack.PiperModel(file)));
    });
    void PickReference(object sender,RoutedEventArgs e)=>Try(()=>{
        if(Choose(Ui.T("参考音频|*.wav;*.mp3;*.flac")) is not string file)return;
        reference=VoiceRack.Local(file,".wav",".mp3",".flac");
        RefPath.Text=reference;RefPath.ToolTip=reference;
    });
    void AddService(object sender,RoutedEventArgs e)=>Try(()=>{
        if(!int.TryParse(Port.Text,out int port)||port is <1 or >65535)throw new Notice(Ui.T("端口范围为 1–65535。"));
        if(reference==null||Prompt.Text.Trim()=="")throw new Notice(Ui.T("请选择参考音频，并填写对应原文。"));
        Add(new(Path.GetFileNameWithoutExtension(reference),"GPT-SoVITS",reference,Prompt.Text.Trim(),(string)Lang.SelectedItem,port));
    });
    void Remove(object sender,RoutedEventArgs e)=>Try(()=>{
        if(Added.SelectedItem is not Timbre v)return;
        Save(Config with {Extras=Config.Extras!.Where(t=>t!=v).ToList(),Selected=v==Config.Selected?null:Config.Selected},Ui.T("已移除配置，原始文件仍保留。"));
    });
    void Finish(object sender,RoutedEventArgs e)=>Close();
}
