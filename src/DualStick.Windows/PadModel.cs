using DualStick.Runtime;

namespace DualStick.Windows;

internal enum PadFamily { SwitchPro, DualShock4, DualSense, DualSenseEdge, XboxOne, XboxSeries }

internal sealed record PadModel(PadFamily Family, ushort Vendor = 0, ushort Product = 0, string? ReportedName = null)
{
    internal static readonly PadModel Switch = new(PadFamily.SwitchPro);
    internal string Key => ReportedName!=null
        ? $"{Family}-pc-{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ReportedName)))[..16]}"
        : Vendor == 0 && Product == 0 ? Family.ToString() : $"{Family}-{Vendor:x4}-{Product:x4}";
    internal string Title => Family switch
    {
        PadFamily.SwitchPro => "Pro Controller", PadFamily.DualShock4 => "DUALSHOCK 4",
        PadFamily.DualSenseEdge => "DualSense Edge", PadFamily.XboxOne => "Xbox One",
        PadFamily.XboxSeries => "Xbox Series X|S", _ => "DualSense"
    };
    internal bool PlayStation => Family is PadFamily.DualShock4 or PadFamily.DualSense or PadFamily.DualSenseEdge;
    internal bool Xbox => Family is PadFamily.XboxOne or PadFamily.XboxSeries;
    internal IEnumerable<string> Buttons => Profile.PhysicalButtons.Where(id =>
        id != "Capture" || Family is not (PadFamily.XboxOne or PadFamily.DualShock4))
        .Concat(PlayStation ? ["Touchpad"] : Array.Empty<string>())
        .Concat(Family==PadFamily.DualSenseEdge ? ["FnLeft","FnRight"] : Array.Empty<string>());

    // Saved button IDs denote physical positions, as in the original Switch profile.
    internal string Label(string id) => id switch
    {
        "B" when Xbox => "A", "A" when Xbox => "B", "X" when Xbox => "Y", "Y" when Xbox => "X",
        "B" when PlayStation => "×", "A" when PlayStation => "○", "X" when PlayStation => "△", "Y" when PlayStation => "□",
        "Plus" when Xbox => "メニュー", "Minus" when Xbox => "ビュー", "Home" when Xbox => "Xbox",
        "Plus" when PlayStation => "OPTIONS", "Minus" when Family == PadFamily.DualShock4 => "SHARE",
        "Minus" when PlayStation => "クリエイト", "Home" when PlayStation => "PS",
        "Capture" when Xbox => "シェア", "Capture" when PlayStation => "マイク", "Touchpad" => "タッチパッド",
        "FnLeft"=>"左Fn","FnRight"=>"右Fn",
        "L" when Xbox => "LB", "R" when Xbox => "RB", "ZL" when Xbox => "LT", "ZR" when Xbox => "RT",
        "L" when PlayStation => "L1", "R" when PlayStation => "R1", "ZL" when PlayStation => "L2", "ZR" when PlayStation => "R2",
        _ => id
    };

    internal static PadModel? Identify(int type, ushort vendor, ushort product, bool share,string? name=null)
    {
        PadFamily? family = type switch
        {
            _ when vendor == 0x057e && product == 0x2009 => PadFamily.SwitchPro,
            7 => PadFamily.SwitchPro, 5 => PadFamily.DualShock4,
            6 when vendor == 0x054c && product == 0x0df2 => PadFamily.DualSenseEdge, 6 => PadFamily.DualSense,
            3 when share || vendor == 0x045e && product is 0x0b12 or 0x0b13 => PadFamily.XboxSeries,
            1 or 2 or 3 => PadFamily.XboxOne, _ => null
        };
        if (family == null) return null;
        bool standard = (vendor,product) switch
        {
            (0x057e,0x2009) or (0x054c,0x05c4 or 0x09cc or 0x0ba0 or 0x0ce6 or 0x0df2)
                or (0x045e,0x02d1 or 0x02dd or 0x02ea or 0x0b12 or 0x0b13) => true, _ => false
        };
        return standard ? new(family.Value) : new(family.Value,vendor,product,vendor==0 && product==0 ? name??"PC Gamepad" : null);
    }
}

internal sealed record PadDevice(uint Id, PadModel Model, string Name, string Connection)
{
    public override string ToString() => $"{Name} · {Connection} (#{Id})";
}
