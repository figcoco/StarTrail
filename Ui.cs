using System.Windows.Markup;

namespace StarTrail;

// Chinese literals are the resource keys. Never translate saved IDs, user input or game data.
static class Ui
{
    static readonly Lazy<Dictionary<string,string>> Strings=new(()=>{
        using var stream=typeof(Ui).Assembly.GetManifestResourceStream("StarTrail.en.json")!;
        return JsonSerializer.Deserialize<Dictionary<string,string>>(stream)!;
    });
    internal static bool English {get;set;}
    internal static string Pick(string zh,string en)=>English?en:zh;
    internal static string T(string zh)=>English?Strings.Value.GetValueOrDefault(zh,zh):zh;
    internal static void Load()
    {
        try{English=Data.Read<string>("language.json")=="en";}
        catch(Exception e)when(e is IOException or JsonException or UnauthorizedAccessException){English=false;}
    }
    internal static void Save(bool english)=>Data.Save("language.json",english?"en":"zh-CN");
}

[MarkupExtensionReturnType(typeof(string))]
public sealed class TrExtension(string text):MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider)=>Ui.T(text);
}
