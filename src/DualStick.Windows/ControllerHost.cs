using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed record HostSnapshot(DeviceSample? Sample, SessionResult? Result, string State, string LastOutput,
    bool Running, string Error, IReadOnlySet<string>? VisibleButtons = null,
    string? RecentActionLabel = null, string? RecentActionCause = null, long RecentActionAtMs = 0,
    bool HudVisible = true);
internal sealed class ControllerHost
{
    private readonly object gate = new();
    private Profile profile;
    private readonly InputSession session;
    private bool exit, inputServiceFailed;
    private HashSet<string> previousVisualButtons=[];
    private readonly Dictionary<string,long> recentButtons=new(StringComparer.Ordinal);
    private string? recentActionLabel, recentActionCause;
    private long recentActionAtMs;
    private string lastOutput="まだ送出していません", error="";
    private HostSnapshot snapshot=new(null,null,"起動中","",false,"");
    private readonly string switchPath,modelsDirectory,selectionPath;
    private PadModel model=PadModel.Switch;
    private uint? requestedDevice,previousDevice;
    private bool waitForRelease;
    private int settingsRevision;
    public PadModel Model { get { lock(gate) return model; } }
    public string ProfilePath => PathFor(model);
    private string PathFor(PadModel target) => target==PadModel.Switch ? switchPath : Path.Combine(modelsDirectory,target.Key,"profile.json");
    public void SelectDevice(uint id) { lock(gate) requestedDevice=id; }
    internal uint? RequestedDevice { get { lock(gate) return requestedDevice; } }
    public bool ExitRequested { get { lock(gate) return exit; } }
    public HostSnapshot Snapshot { get { lock(gate) return snapshot; } }
    public Profile GetProfile() { lock(gate) return profile.Copy(); }
    // UI reads this snapshot; edits must use GetProfile(). Published profiles are never mutated by the host.
    public Profile DisplayProfile { get { lock(gate) return profile; } }
    public ControllerHost(string? profilePath=null,IKeyboardBackend? keyboard=null,KeyRepeatSettings? repeatSettings=null)
    {
        switchPath=profilePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualStick","profile.json");
        modelsDirectory=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(switchPath))!,Path.GetFileNameWithoutExtension(switchPath)+".models");
        selectionPath=Path.Combine(modelsDirectory,"last-model.json");
        if(File.Exists(selectionPath))
        {
            try
            {
                var last=System.Text.Json.JsonSerializer.Deserialize<PadModel>(File.ReadAllText(selectionPath));
                if(last!=null && Enum.IsDefined(last.Family) && File.Exists(PathFor(last))) model=last;
            }
            catch(Exception ex) { error="前回の機種を読み込めません："+ex.Message; }
        }
        profile=Profile.Japanese();
        if (File.Exists(ProfilePath))
        {
            try
            {
                var stored=File.ReadAllText(ProfilePath);profile=Profile.FromJson(stored);
                if(profile.ToJson()!=stored)
                {
                    try { ProfileStore.Save(ProfilePath,profile); }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
                    { error="設定を移行しましたが保存できません。今回の起動では利用できます："+ex.Message; }
                }
            }
            catch (Exception ex) { error="保存設定を読み込めません。暫定配列で停止中："+ex.Message; }
        }
        session=new(profile,new OutputWriter(keyboard ?? new WindowsKeyboard()),repeatSettings ?? Native.GetKeyboardRepeatSettings());
    }
    // Called on the UI thread, so changing the storage destination and swapping
    // its editor cannot interleave with a Save/Undo click on the old editor.
    public bool ActivateModel(PadModel target, bool preview=false)
    {
        lock(gate)
        {
            if(target==model) return true;
            var device=snapshot.Sample?.Active;
            if(preview ? device!=null || snapshot.Sample?.Devices?.Count>0 : device?.Model!=target) return false;
            session.Pause();
            var path=PathFor(target);
            try
            {
                var next=File.Exists(path)?ProfileStore.Load(path):Profile.Japanese();
                next.Hud=profile.Copy().Hud;
                next.ControllerModel=target.Key;
                ProfileStore.Save(path,next);
                Directory.CreateDirectory(modelsDirectory);
                var temp=Path.Combine(modelsDirectory,Path.GetRandomFileName());
                try
                {
                    File.WriteAllText(temp,System.Text.Json.JsonSerializer.Serialize(target));
                    File.Move(temp,selectionPath,true);
                }
                finally { File.Delete(temp); }
                session.Configure(next);model=target;profile=next;
                waitForRelease=true;
                recentButtons.Clear();previousVisualButtons.Clear();recentActionLabel=recentActionCause=null;
                error="";lastOutput="設定適用：停止中";
                snapshot=snapshot with {Result=null,Running=false,State=session.State,Error="",RecentActionLabel=null,VisibleButtons=null,LastOutput=lastOutput};
                return true;
            }
            catch(Exception ex)
            {
                error=target.Title+" の設定を読み込めません："+ex.Message;
                snapshot=snapshot with {Error=error,Running=false,Result=null};
                return false;
            }
        }
    }

    public void Apply(Profile next, bool save)
    {
        var copy=next.Copy();
        lock(gate)
        {
            if(copy.ControllerModel!=null && copy.ControllerModel!=model.Key)
                throw new ArgumentException("異なる機種用のプロファイルです。");
            var supported=model.Buttons.ToHashSet(StringComparer.Ordinal);
            if(Enum.GetValues<InputLayer>().SelectMany(copy.AssignedPhysicalButtons).Any(button=>!supported.Contains(button)))
                throw new ArgumentException("この機種にないボタンが割り当てられています。");
            if(model!=PadModel.Switch || profile.ControllerModel!=null) copy.ControllerModel=model.Key;
            session.Configure(copy);
            try
            {
                if (save) ProfileStore.Save(ProfilePath,copy);
                profile=copy;
                lastOutput="設定を適用しました";
                error="";
            }
            catch
            {
                session.Configure(profile);
                throw;
            }
            finally
            {
                settingsRevision++;
                waitForRelease=true;
                recentActionLabel=recentActionCause=null;
                snapshot=snapshot with {Result=null,Running=session.Running,State=session.State,
                    RecentActionLabel=null,RecentActionCause=null,LastOutput=lastOutput,Error=error};
            }
        }
    }
    public void RenameProfile(string name)
    {
        lock(gate)
        {
            var renamed=profile.Copy();
            renamed.Name=name;
            ProfileStore.Save(ProfilePath,renamed);
            profile=renamed;
        }
    }
    public void UpdateHud(HudSettings settings)
    {
        lock(gate)
        {
            var copy=profile.Copy(); copy.Hud=new() { Opacity=settings.Opacity,Left=settings.Left,Top=settings.Top,DialsOnly=settings.DialsOnly };
            ProfileStore.Save(ProfilePath,copy);
            profile=copy;error="";
        }
    }
    public void ToggleInput()
    {
        lock(gate)
        {
            if (exit || inputServiceFailed) return;
            if (session.Running) session.Pause();
            else session.Start(default);
            snapshot=snapshot with {Running=session.Running,State=session.State};
        }
    }
    public void SetHudVisible(bool visible)
    {
        lock(gate) snapshot=snapshot with {HudVisible=visible};
    }
    public void Pause() { lock(gate) session.Pause(); }
    public void Stop() { lock(gate) { session.Pause(); exit=true; } }
    internal HostSnapshot ProcessSample(DeviceSample sample,Func<FocusToken> readFocus,long? now=null)
    {
        lock(gate)
        {
            if(sample.Active?.Id!=previousDevice)
            {
                session.Pause("機器切替：入力無効");waitForRelease=true;
                recentButtons.Clear();previousVisualButtons.Clear();recentActionLabel=recentActionCause=null;
                previousDevice=sample.Active?.Id;
            }
            if(sample.Active is {} pad && pad.Model!=model)
                sample=sample with { Frame=new(0,0,0,0,new HashSet<string>(),Connected:false) };
            if(waitForRelease && sample.Frame.Connected && sample.Frame.Buttons.Count==0 &&
                double.Hypot(sample.Frame.LeftX,sample.Frame.LeftY)<=profile.Options.ReleaseRadius &&
                double.Hypot(sample.Frame.RightX,sample.Frame.RightY)<=profile.Options.ReleaseRadius) waitForRelease=false;
            var current=readFocus();
            var currentTime=now ?? SdlInput.Now;
            var hudVisible=snapshot.HudVisible;
            var directButtons = profile.ButtonsFor(session.InputLayer);
            bool toggleHud = false;
            bool toggleInput = false;
            foreach(var button in sample.Frame.Buttons.Where(b=>!previousVisualButtons.Contains(b)))
            {
                recentButtons[button]=currentTime+400;
                if (!directButtons.TryGetValue(button,out var actionId)) continue;
                var kind=profile.Actions[actionId].Kind;
                toggleHud |= kind==ActionKind.ToggleHud;
                toggleInput |= kind==ActionKind.ToggleInput;
            }
            if (!waitForRelease && toggleHud && sample.Frame.Connected && snapshot.Sample?.Frame.Connected == true)
                hudVisible=!hudVisible;
            if (!waitForRelease && toggleInput && sample.Frame.Connected) ToggleInput();
            previousVisualButtons=new(sample.Frame.Buttons,StringComparer.Ordinal);
            foreach(var expired in recentButtons.Where(p=>p.Value<currentTime).Select(p=>p.Key).ToArray()) recentButtons.Remove(expired);
            var result=session.Step(sample.Frame,sample.TimestampMs,currentTime,current,readFocus);
            if (result.Output is { } output)
                lastOutput=output.Success && output.Inserted>0 && result.PerformedLabel is {} label
                    ? $"{label} を送出" : output.Message;
            if(result.PerformedLabel is { } actionLabel)
            { recentActionLabel=actionLabel;recentActionCause=result.PerformedCause;recentActionAtMs=currentTime; }
            var visible=sample.Frame.Buttons.Concat(recentButtons.Keys).ToHashSet(StringComparer.Ordinal);
            snapshot=new(sample,result,result.State,lastOutput,
                session.Running,error,visible,recentActionLabel,recentActionCause,recentActionAtMs,hudVisible);
            return snapshot;
        }
    }
    public void Run()
    {
        try
        {
            using var focus=new FocusMonitor();
            using var input=new SdlInput();
            while (!ExitRequested)
            {
                Native.PumpMessages();
                var revision=Volatile.Read(ref settingsRevision);
                var sample=input.Read(RequestedDevice);
                lock(gate)
                {
                    // A poll from before a settings save cannot arm the replacement bindings.
                    if(revision==settingsRevision) ProcessSample(sample,()=>focus.Read());
                }
                Thread.Sleep(4);
            }
        }
        catch (Exception ex)
        {
            lock(gate)
            {
                session.Pause(); inputServiceFailed=true; error="入力サービス停止："+ex.Message;
                snapshot=new(null,null,"エラー：出力停止",lastOutput,false,error,HudVisible:snapshot.HudVisible);
            }
            while (!ExitRequested) Thread.Sleep(100);
        }
        finally { lock(gate) session.Pause(); }
    }
}
