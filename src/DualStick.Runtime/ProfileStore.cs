namespace DualStick.Runtime;

public static class ProfileStore
{
    public static Profile Load(string path)=>Profile.FromJson(File.ReadAllText(path));
    public static void Save(string path,Profile profile)
    {
        _=profile.CreateEngine();
        var full=Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary=full+".tmp";
        File.WriteAllText(temporary,profile.ToJson());
        File.Move(temporary,full,true);
        var restored=Load(full);
        if(restored.ToJson()!=profile.ToJson())
            throw new IOException("保存後の設定照合に失敗しました。");
    }
}
