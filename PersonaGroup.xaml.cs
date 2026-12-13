using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;

namespace StarTrail;

public partial class PersonaGroup:UserControl
{
    internal Persona Profile {get;}
    internal PersonaGroup(Persona profile,bool selected,bool open,bool temporary)
    {
        InitializeComponent();
        Profile=profile;
        Label.Text=profile.Name;
        Pick.ToolTip=profile.Style;
        Manage.ToolTip=profile.BuiltIn?Ui.T("设置声线或复制预设"):Ui.T("编辑人设和声线");
        AutomationProperties.SetName(Manage,Manage.ToolTip.ToString()+" · "+profile.Name);
        AutomationProperties.SetName(Pick,profile.Name);
        if(temporary)Compose.ToolTip=Ui.T("临时对话");
        AutomationProperties.SetName(Compose,Compose.ToolTip.ToString()+" · "+profile.Name);
        if(open){
            Chevron.Data=Geometry.Parse("M0,1 L4,5 8,1");
            Folder.Data=Geometry.Parse("M1,13 V3 Q1,1 3,1 H7 L9,3 H14 Q16,3 16,5 V6 M1,13 L4,6 H19 L16,14 H2 Z");
        }
        if(selected){
            Folder.Stroke=Label.Foreground=(Brush)FindResource("Mint");
            Header.Background=new SolidColorBrush(Color.FromRgb(28,52,66));
        }
    }
    internal void AddRow(string title,Action click,ChatCard? card=null,bool selected=false)
    {
        var label=new TextBlock{Text=title,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=13,
            Foreground=(Brush)FindResource(selected?"Mint":card==null?"Muted":"Ink"),
            FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal};
        var button=new Button{Tag=card?.Id,Style=(Style)FindResource("Flat"),Padding=new Thickness(51,0,9,0),
            Margin=new Thickness(0,1,0,0),ToolTip=card==null?title:title+"\n"+card.Detail,Content=label};
        if(selected)button.Background=new SolidColorBrush(Color.FromRgb(34,72,76));
        AutomationProperties.SetName(button,title);
        button.Click+=(_,_)=>click();
        ThreadRows.Children.Add(button);
    }
}
