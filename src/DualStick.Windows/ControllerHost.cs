using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

internal sealed record HostSnapshot(DeviceSample? Sample, SessionResult? Result, string State, string LastOutput,
    bool Running, bool Waiting, string Error, IReadOnlySet<string>? VisibleButtons = null,
    string? RecentActionLabel = null, string? RecentActionCause = null, long RecentActionAtMs = 0);
internal sealed class ControllerHost
{
    private readonly object gate = new();
    private Profile profile;
    private readonly InputSession session;
    private bool waiting, previousPause, exit;
    private HashSet<string> previousVisualButtons=[];
    private readonly Dictionary<string,long> recentButtons=new(StringComparer.Ordinal);
    private string? recentActionLabel, recentActionCause;
    private long recentActionAtMs;
    private string lastOutput="まだ送出していません", error="";
    private HostSnapshot snapshot=new(null,null,"起動中","",false,false,"");
    public string ProfilePath { get; }
    public bool ExitRequested { get { lock(gate) return exit; } }
    public HostSnapshot Snapshot { get { lock(gate) return snapshot; } }
    public Profile GetProfile() { lock(gate) return profile.Copy(); }
    // UI reads this snapshot; edits must use GetProfile(). Published profiles are never mutated by the host.
    public Profile DisplayProfile { get { lock(gate) return profile; } }
    public ControllerHost(string? profilePath=null,IKeyboardBackend? keyboard=null,KeyRepeatSettings? repeatSettings=null)
    {
        ProfilePath=profilePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualStick","profile.json");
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
    public void Apply(Profile next, bool save)
    {
        var copy=next.Copy();
        lock(gate)
        {
            waiting=false; session.Pause("設定変更：停止中");
            // Failed persistence must leave the previously active configuration intact.
            if (save) ProfileStore.Save(ProfilePath,copy);
            session.Configure(copy); profile=copy; lastOutput="設定適用：停止中";
            error="";
        }
    }
    public void UpdateHud(HudSettings settings)
    {
        var copy=GetProfile(); copy.Hud=new() { Opacity=settings.Opacity,Left=settings.Left,Top=settings.Top };
        _=copy.CreateEngine(); ProfileStore.Save(ProfilePath,copy);
        lock(gate) { profile=copy; error=""; }
    }
    public void RequestStart() { lock(gate) { session.Pause(); waiting=true; lastOutput="ATCの入力欄へ移動してください"; } }
    public void Pause() { lock(gate) { waiting=false; session.Pause(); } }
    public void Stop() { lock(gate) { waiting=false; session.Pause(); exit=true; } }
    internal HostSnapshot ProcessSample(DeviceSample sample,Func<FocusToken> readFocus,long? now=null)
    {
        lock(gate)
        {
            var current=readFocus();
            var currentTime=now ?? SdlInput.Now;
            foreach(var button in sample.Frame.Buttons.Where(b=>!previousVisualButtons.Contains(b)))
                recentButtons[button]=currentTime+400;
            previousVisualButtons=new(sample.Frame.Buttons,StringComparer.Ordinal);
            foreach(var expired in recentButtons.Where(p=>p.Value<currentTime).Select(p=>p.Key).ToArray()) recentButtons.Remove(expired);
            bool pause=sample.Frame.Buttons.Contains(profile.PauseButton);
            if (pause && !previousPause)
            {
                if (session.Running || waiting) { waiting=false; session.Pause(); }
                else if (current.Valid && sample.Frame.Connected) session.Start(current);
            }
            previousPause=pause;
            var waitingLayerResult=waiting ? session.StepWaitingForTarget(sample.Frame) : null;
            if (waiting && current.Valid && sample.Frame.Connected) { waiting=false; session.Start(current); }
            var result=session.Step(sample.Frame,sample.TimestampMs,currentTime,current,readFocus);
            if(waitingLayerResult is not null && !session.Running) result=waitingLayerResult;
            if (result.Output is { } output) lastOutput=output.Message;
            if(result.PerformedLabel is { } actionLabel)
            { recentActionLabel=actionLabel;recentActionCause=result.PerformedCause;recentActionAtMs=currentTime; }
            var visible=sample.Frame.Buttons.Concat(recentButtons.Keys).ToHashSet(StringComparer.Ordinal);
            snapshot=new(sample,result,waiting ? "開始待ち：ATCの入力欄へ移動" : result.State,lastOutput,
                session.Running,waiting,error,visible,recentActionLabel,recentActionCause,recentActionAtMs);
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
                var sample=input.Read();
                ProcessSample(sample,()=>focus.Read());
                Thread.Sleep(4);
            }
        }
        catch (Exception ex)
        {
            lock(gate)
            {
                session.Pause(); waiting=false; error="入力サービス停止："+ex.Message;
                snapshot=new(null,null,"エラー：出力停止",lastOutput,false,false,error);
            }
            while (!ExitRequested) Thread.Sleep(100);
        }
        finally { lock(gate) session.Pause(); }
    }
}
