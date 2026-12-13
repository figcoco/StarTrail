using System.Windows;

namespace StarTrail;

public partial class DoubaoWindow:Window
{
    readonly VoiceRack rack;
    readonly bool testMode;
    Timbre[] choices=[];
    internal DoubaoWindow(VoiceRack voices,bool test=false)
    {
        InitializeComponent();
        rack=voices;testMode=test;
        Remove.IsEnabled=!test&&Doubao.Configured;
        KeyHint.Text=Remove.IsEnabled?Ui.T("已保存 · 留空沿用，填写则替换"):Ui.T("首次使用需要填写");
        ChatOnly.IsChecked=voices.Settings.CloudChatOnly;
        ModelChoice.ItemsSource=new[]{Ui.T("豆包语音合成 2.0"),Ui.T("豆包语音合成 3.0")};
        ModelChoice.SelectedIndex=Doubao.IsV3(rack.Active)?1:0;
        int current=Array.IndexOf(choices,rack.Active);
        if(current>=0)SpeakerChoice.SelectedIndex=current;
        Closed+=(_,_)=>Secret.Clear();
    }
    void ModelChanged(object sender,System.Windows.Controls.SelectionChangedEventArgs e)
    {
        string? old=SpeakerChoice.SelectedItem as string;
        bool v3=ModelChoice.SelectedIndex==1;
        choices=v3?Doubao.Presets3:Doubao.Presets;
        SpeakerChoice.ItemsSource=choices.Select(v=>v.Name=="Vivi 2.0"?"Vivi":Ui.T(v.Name)).ToArray();
        SpeakerChoice.SelectedIndex=Math.Max(0,Array.FindIndex(choices,v=>Ui.T(v.Name)==old));
        Info.Text=Ui.English?$"{choices.Length} voices. Check model access, save, then click Test.":$"已列出 {choices.Length} 款 {(v3?"3.0":"2.0")} 音色。请确认对应版本已开通，保存后点「试听」验证。";
    }
    internal VoiceSettings Selection()
    {
        if(ModelChoice.SelectedIndex<0||SpeakerChoice.SelectedIndex<0)throw new Notice(Ui.T("请先选择模型和音色。"));
        return rack.Settings with{Selected=choices[SpeakerChoice.SelectedIndex],CloudChatOnly=ChatOnly.IsChecked==true};
    }
    void ConsoleClick(object sender,RoutedEventArgs e){
        try{Data.Browse("https://console.volcengine.com/speech/");}
        catch{Info.Text=Ui.T("请在浏览器打开火山引擎语音技术控制台。");}
    }
    void BillingClick(object sender,RoutedEventArgs e){
        try{Data.Browse("https://docs.volcengine.com/docs/doubao-voice/billing-instructions?lang=zh");}
        catch{Info.Text=Ui.T("请在火山引擎官方文档查看豆包语音计费说明。");}
    }
    void SaveClick(object sender,RoutedEventArgs e)
    {
        try{
            var updated=Selection();
            if(testMode)return;
            if(Secret.Password.Length!=0)Doubao.Save(Secret.Password);
            else if(!Doubao.Configured)throw new Notice(Ui.T("请先填写豆包语音服务 API Key。"));
            Secret.Clear();Remove.IsEnabled=true;
            rack.Change(updated);
            DialogResult=true;
        }catch(Exception ex){Info.Text=ex is Notice?ex.Message:Ui.T("密钥或音色设置保存失败，请检查本地配置权限。");}
    }
    void ForgetClick(object sender,RoutedEventArgs e)
    {
        if(testMode)return;
        try{
            Doubao.Forget();
            if(rack.Active?.Type==Doubao.Type)rack.Change(rack.Settings with {Selected=null});
            DialogResult=true;
        }catch{Info.Text=Ui.T("移除失败，请检查本地配置权限。");}
    }
}
