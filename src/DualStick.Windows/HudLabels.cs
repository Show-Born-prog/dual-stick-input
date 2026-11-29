namespace DualStick.Windows;

internal static class HudLabels
{
    internal static string Full(string label)
    {
        if (label is "半角スペース" or "全角スペース") return "スペース";
        const string half=" (半角)", full=" (全角)";
        if (label.EndsWith(half,StringComparison.Ordinal)) return label[..^half.Length];
        if (label.EndsWith(full,StringComparison.Ordinal)) return label[..^full.Length];
        return label;
    }

    internal static string Short(string label)
    {
        int arrow=label.IndexOf(" → ",StringComparison.Ordinal);
        if (arrow>=0)
        {
            string operation=label[..arrow] switch
            {
                "直前文字を小文字化"=>"小",
                "直前文字の濁点・半濁点"=>"濁",
                "直前文字の小文字・濁点・半濁点"=>"小濁",
                _=>""
            };
            if (operation.Length!=0) return operation+"→"+Full(label[(arrow+3)..]);
        }
        return label switch
        {
            "直前文字を小文字化"=>"小文字",
            "直前文字の濁点・半濁点"=>"濁/半濁",
            "直前文字の小文字・濁点・半濁点"=>"小゛゜",
            "英字 / かな切替"=>"英⇄かな",
            "HUDの表示 / 非表示"=>"HUD切替",
            "入力の有効 / 無効"=>"入力切替",
            "キー Backspace" or "Backspace"=>"BS",
            "キー Backspace（長押し）" or "Backspace（長押し）"=>"BS長押",
            "キー Shift（保持）" or "Shift（保持）"=>"Shift中",
            "キー Escape"=>"Esc", "キー Delete"=>"Del", "キー Insert"=>"Ins",
            "キー PageUp"=>"PgUp", "キー PageDown"=>"PgDn", "キー ImeToggle"=>"IME切替",
            "キー Left"=>"←", "キー Right"=>"→", "キー Up"=>"↑", "キー Down"=>"↓",
            "キー OpenBracket"=>"キー [", "キー CloseBracket"=>"キー ]",
            "キー Minus"=>"キー -", "キー Comma"=>"キー ,", "キー Period"=>"キー .",
            "キー Slash"=>"キー /", "キー Semicolon"=>"キー ;", "キー Colon"=>"キー :",
            "キー Enter" or "キー Space" or "キー Tab" or "キー Shift" or "キー Home" or "キー End"=>label[3..],
            _ when label.StartsWith("キー F",StringComparison.Ordinal) && int.TryParse(label.AsSpan(4),out _)=>label[3..],
            _=>Full(label)
        };
    }
}
