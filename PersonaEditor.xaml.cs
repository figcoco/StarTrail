using System.Windows;
using System.Windows.Controls;

namespace StarTrail;

partial class PersonaEditor:Window
{
    readonly ChatLibrary library;
    readonly bool edit;
    readonly Persona template;

    internal PersonaEditor(ChatLibrary library,bool edit,Persona? source=null)
    {
        this.library=library;
        template=source??library.Persona;
        this.edit=edit&&!template.BuiltIn;
        InitializeComponent();
        Title=Heading.Text=this.edit?Ui.T("编辑人设"):Ui.T("新建人设");
        Description.Text=this.edit?Ui.T("修改只影响之后的回复，原来的对话会保留。"):
            Ui.T("选择一个预设或自建模板，再修改下面的内容。只复制人设，不复制记忆与对话。");
        Templates.IsEnabled=!this.edit;
        Remove.Visibility=this.edit?Visibility.Visible:Visibility.Collapsed;
        if(this.edit)Save.Content=Ui.T("保存");
        Templates.ItemsSource=library.All.ToArray();
        Templates.SelectedItem=template;
        Loaded+=(_,_)=>{Alias.Focus();Alias.SelectAll();};
    }
    void TemplateChanged(object sender,SelectionChangedEventArgs e)
    {
        if(Templates.SelectedItem is not Persona template)return;
        Alias.Text=edit?template.Name:Dialogue.Short(template.Name,24)+Ui.Pick(" · 副本"," · Copy");
        Prompt.Text=template.Style;
        Greeting.Text=template.Greeting;
        Feedback.Text="";
    }
    void SaveClick(object sender,RoutedEventArgs e)
    {
        try{
            library.SavePersona(Alias.Text,Prompt.Text,Greeting.Text,edit,template);
            DialogResult=true;
        }catch(Notice ex){Feedback.Text=ex.Message;}
        catch{Feedback.Text=Ui.T("本地配置保存失败。");}
    }
    void RemoveClick(object sender,RoutedEventArgs e)
    {
        if(!edit||MessageBox.Show(this,Ui.T("将删除该人设、所有模式下的对话和固定记忆。确定继续？"),
            template.Name,MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{library.DeletePersona(template);DialogResult=true;}
        catch{Feedback.Text=Ui.T("本地配置保存失败。");}
    }
}
