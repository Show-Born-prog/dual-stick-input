namespace DualStick.Runtime;

public readonly record struct KeyStroke(ushort VirtualKey, bool Extended = false, char? Unicode = null);
public static class KeyCatalog
{
    private static readonly Dictionary<string, KeyStroke> Keys = Build();
    public static IEnumerable<string> Names => Keys.Keys;
    public static KeyStroke Resolve(string name) => name is not null && Keys.TryGetValue(name, out var key)
        ? key : throw new ArgumentException($"未対応キー：{name}");
    private static Dictionary<string, KeyStroke> Build()
    {
        var keys = new Dictionary<string, KeyStroke>(StringComparer.Ordinal);
        for (char c = 'A'; c <= 'Z'; c++) keys.Add(c.ToString(), new(c));
        for (char c = '0'; c <= '9'; c++) keys.Add(c.ToString(), new(c));
        for (int i = 1; i <= 24; i++) keys.Add("F" + i, new((ushort)(0x6f + i)));
        foreach (var item in new (string, ushort)[] { ("Space",0x20),("Enter",0x0d),("Backspace",8),("Escape",0x1b),("Tab",9),("Shift",0x10),
            ("ImeToggle",0x19),("Minus",0xbd),("Comma",0xbc),("Period",0xbe),("OpenBracket",0xdb),("CloseBracket",0xdd),
            ("Slash",0xbf),("Semicolon",0xbb),("Colon",0xba) }) keys.Add(item.Item1, new(item.Item2));
        foreach (var item in new (string, ushort)[] { ("Left",0x25),("Up",0x26),("Right",0x27),("Down",0x28),
            ("Home",0x24),("End",0x23),("PageUp",0x21),("PageDown",0x22),("Delete",0x2e),("Insert",0x2d) }) keys.Add(item.Item1,new(item.Item2,true));
        return keys;
    }
}
