using System.Text;

namespace DualStick.Runtime;

public static class CharacterTransforms
{
    private static readonly Dictionary<string,string> Small = Pairs(
        "あぁ いぃ うぅ えぇ おぉ つっ やゃ ゆゅ よょ わゎ");
    private static readonly Dictionary<string,string> Voicing = Cycles(
        "かが きぎ くぐ けげ こご さざ しじ すず せぜ そぞ ただ ちぢ つづ てで とど " +
        "はばぱ ひびぴ ふぶぷ へべぺ ほぼぽ うゔ");
    private static readonly Dictionary<string,string> Combined = Cycles(
        "あぁ いぃ うぅゔ えぇ おぉ つっづ やゃ ゆゅ よょ わゎ " +
        "かが きぎ くぐ けげ こご さざ しじ すず せぜ そぞ ただ ちぢ てで とど " +
        "はばぱ ひびぴ ふぶぷ へべぺ ほぼぽ");

    public static string? Apply(ActionKind kind,string? actionId)
    {
        if (actionId is null) return null;
        var map=kind switch { ActionKind.SmallTransform=>Small,ActionKind.VoicingTransform=>Voicing,ActionKind.CombinedTransform=>Combined,_=>null };
        return map?.GetValueOrDefault(actionId);
    }
    public static bool CanTrack(string actionId)=>Small.ContainsKey(actionId)||Voicing.ContainsKey(actionId)||Combined.ContainsKey(actionId);

    private static Dictionary<string,string> Pairs(string source)=>Cycles(source);
    private static Dictionary<string,string> Cycles(string source)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var cycle in source.Split(' ',StringSplitOptions.RemoveEmptyEntries))
        {
            var chars=cycle.EnumerateRunes().Select(r=>r.ToString()).ToArray();
            for(int i=0;i<chars.Length;i++) result[chars[i]]=chars[(i+1)%chars.Length];
        }
        return result;
    }
}
