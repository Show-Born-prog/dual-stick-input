namespace DualStick.Runtime;

public static class ProfileStore
{
    public static Profile Load(string path)=>Profile.FromJson(File.ReadAllText(path));
    public static void Save(string path,Profile profile)
    {
        _=profile.CreateEngine();
        var full=Path.GetFullPath(path);
        var directory=Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temporary=Path.Combine(directory.FullName,Path.GetRandomFileName());
        var json=profile.ToJson();
        var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try
        {
            using (stream)
            using (var writer=new StreamWriter(stream)) writer.Write(json);
            if (Load(temporary).ToJson()!=json)
                throw new IOException("保存内容の照合に失敗しました。");
            File.Move(temporary,full,true);
        }
        finally { File.Delete(temporary); }
    }
}
