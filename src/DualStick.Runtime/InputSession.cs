using DualStick.Core;
using System.Text;

namespace DualStick.Runtime;

public readonly record struct FocusToken(nint Window, nint Control, long Revision)
{
    public bool Valid => Window != 0 && Control != 0;
}
public sealed record SessionResult(EngineResult Engine, string State, OutputResult? Output, long SentActions,
    string? PerformedActionId = null, string? PerformedLabel = null, string? PerformedCause = null,
    InputLayer InputLayer = InputLayer.Kana);
public readonly record struct KeyRepeatSettings(long DelayMs = 500, long IntervalMs = 50)
{
    public KeyRepeatSettings Validate()
    {
        if (DelayMs is < 1 or > 5000 || IntervalMs is < 1 or > 1000)
            throw new ArgumentOutOfRangeException(nameof(KeyRepeatSettings));
        return this;
    }
}

/// <summary>Coordinates target, freshness and engine. All calls serialized by the host.</summary>
public sealed class InputSession
{
    private Profile profile;
    private InputEngine engine;
    private readonly OutputWriter writer;
    private FocusToken target;
    private long generation;
    private long? previousTimestamp;
    private bool running;
    private long sent;
    private InputLayer inputLayer=InputLayer.Kana;
    private HashSet<string> heldActionIds=new(StringComparer.Ordinal);
    private HashSet<string>? buttonsWithoutTarget;
    private readonly KeyRepeatSettings repeatSettings;
    private long? nextBackspaceRepeatAtMs;
    private readonly List<string?> composition=[];
    private int compositionCursor;
    public bool Running => running;
    public InputLayer InputLayer => inputLayer;
    public string State { get; private set; } = "入力無効";
    public InputSession(Profile profile, OutputWriter writer, KeyRepeatSettings? repeatSettings = null)
    {
        this.profile = profile.Copy(); engine = this.profile.CreateEngine(); this.writer = writer;
        this.repeatSettings=(repeatSettings ?? new KeyRepeatSettings(500,50)).Validate();
    }
    public void Configure(Profile next)
    {
        var copy = next.Copy(); var nextEngine = copy.CreateEngine(inputLayer);
        // Re-arm active input through the usual key-release and neutral checks.
        if (running) Start(default);
        profile = copy; engine = nextEngine;
    }
    public void Start(FocusToken focus)
    {
        Pause("入力先を確認中");
        if (writer.HeldCount != 0) return;
        target = focus.Valid ? focus : default;
        running = true;
        State = target.Valid ? "左右を中央へ・全ボタンを離してください" : "入力有効：入力先なし";
    }
    public void Pause(string reason = "入力無効")
    {
        running = false; generation++; engine.Reset(); previousTimestamp = null; target = default;
        ClearComposition();
        var cleanup = ReleaseHeldActions();
        buttonsWithoutTarget = null;
        State = cleanup.Success ? reason : cleanup.Message;
    }
    private SessionResult? SwitchLayerWithoutTarget(InputFrame frame, EngineResult engineResult)
    {
        var previous=buttonsWithoutTarget;
        buttonsWithoutTarget=new(frame.Buttons,StringComparer.Ordinal);
        if(previous is null || frame.Buttons.Count!=1) return null;
        var button=frame.Buttons.Single();
        if(previous.Contains(button) || !profile.ButtonsFor(inputLayer).TryGetValue(button,out var actionId)) return null;
        var action=profile.Actions[actionId];
        if(!IsInputLayerAction(action.Kind)) return null;
        SwitchInputLayer(ResolveInputLayer(action.Kind));
        State="入力有効：入力先なし";
        return new(engineResult,State,new(true,$"入力レイヤー：{LayerLabel(inputLayer)}",0,0),sent,
            actionId,action.Label,EmissionCause.DirectButton,inputLayer);
    }
    public SessionResult Step(InputFrame frame, long timestampMs, long nowMs, FocusToken focus, Func<FocusToken> readFocus)
    {
        OutputResult? output = null;
        if (!frame.Connected) Pause("USBコントローラー未接続");
        if (!frame.Enabled && running) Pause("入力を無効化：停止しました");
        if (running && (focus.Valid ? focus : default) != target) Retarget(focus);
        if (running && (timestampMs > nowMs || nowMs - timestampMs > 100
            || (previousTimestamp is { } previous && (timestampMs < previous || timestampMs - previous > 100))))
            Pause("入力の遅延を検出：停止しました（電源アイコンで再開）");
        previousTimestamp = timestampMs;
        var result = engine.Step(frame with { Enabled = running && target.Valid && focus == target && frame.Enabled, ContextId = generation });
        if (running && !target.Valid)
            return SwitchLayerWithoutTarget(frame,result) ?? new(result,State,null,sent,InputLayer:inputLayer);
        string? performedId = null, performedLabel = null, performedCause = null;
        if (running && result.Status == InputStatus.InvalidSample) Pause("軸の異常を検出：停止しました");
        if (running)
        {
            State = result.Status == InputStatus.AwaitNeutral ? "左右を中央へ・全ボタンを離してください" : "入力中";
            var layerEmission=result.Emissions.FirstOrDefault(emission=>IsInputLayerAction(profile.Actions[emission.ActionId].Kind));
            if(layerEmission is not null)
            {
                var cleanup = ReleaseHeldActions();
                if(!cleanup.Success)
                {
                    Pause(cleanup.Message);output=cleanup;
                    return new(result,State,output,sent,null,null,null,inputLayer);
                }
                var requested=profile.Actions[layerEmission.ActionId];
                SwitchInputLayer(ResolveInputLayer(requested.Kind));
                output=new(true,$"入力レイヤー：{LayerLabel(inputLayer)}",0,0);
                performedId=layerEmission.ActionId;performedLabel=requested.Label;performedCause=layerEmission.Cause;
            }
            else
            {
                var desiredHeld=result.HeldActions.ToHashSet(StringComparer.Ordinal);
                var startedHeld=desiredHeld.Except(heldActionIds).Order(StringComparer.Ordinal).ToArray();
                var persistentHeld=desiredHeld.Where(id=>id!="key:Backspace");
                var holdOutput=writer.SetHeld(persistentHeld.Select(id=>profile.Actions[id]),()=>running && readFocus()==target);
                if(holdOutput is not null)
                {
                    output=holdOutput;
                    if(!holdOutput.Success)
                    {
                        HandleOutputFailure(holdOutput, readFocus);
                        return new(result,State,output,sent,null,null,null,inputLayer);
                    }
                    if(startedHeld.Length>0)
                    {
                        var heldId=startedHeld[0];performedId=heldId;performedLabel=profile.Actions[heldId].Label+"（保持）";performedCause=EmissionCause.HoldButton;
                        sent+=startedHeld.Count(id=>id!="key:Backspace");
                    }
                }
                heldActionIds=desiredHeld;
                if(desiredHeld.Contains("key:Backspace"))
                {
                    bool first=startedHeld.Contains("key:Backspace",StringComparer.Ordinal);
                    if(first || nextBackspaceRepeatAtMs is { } due && nowMs>=due)
                    {
                        output=writer.Send(profile.Actions["key:Backspace"],()=>running && readFocus()==target);
                        if(!output.Success)
                        {
                            HandleOutputFailure(output, readFocus);
                            return new(result,State,output,sent,null,null,null,inputLayer);
                        }
                        sent++;ClearComposition();
                        performedId="key:Backspace";
                        performedLabel=profile.Actions[performedId].Label+(first ? "" : "（長押し）");
                        performedCause=EmissionCause.HoldButton;
                        nextBackspaceRepeatAtMs=nowMs+(first?repeatSettings.DelayMs:repeatSettings.IntervalMs);
                    }
                }
                else nextBackspaceRepeatAtMs=null;
                foreach (var emission in result.Emissions)
                {
                    var requested = profile.Actions[emission.ActionId];
                    // The host handles these button presses even while keyboard output is disabled.
                    if (requested.PhysicalButtonOnly) continue;
                    var action = requested;
                    var effectiveId = emission.ActionId;
                    if (requested.Kind is ActionKind.SmallTransform or ActionKind.VoicingTransform or ActionKind.CombinedTransform)
                    {
                        var previousActionId=compositionCursor>0 ? composition[compositionCursor-1] : null;
                        effectiveId = CharacterTransforms.Apply(requested.Kind, previousActionId) ?? "";
                        if (effectiveId.Length == 0)
                        {
                            output = new(true, $"{requested.Label}：変換できる直前文字がありません", 0, 0);
                            performedId = emission.ActionId; performedLabel = requested.Label; performedCause = emission.Cause;
                            continue;
                        }
                        var replacement = profile.Actions[effectiveId];
                        action = new($"{requested.Label} → {replacement.Label}", ["Backspace", .. replacement.Keys]);
                    }
                    else if(requested.Kind==ActionKind.Text && heldActionIds.Contains("key:Shift"))
                    {
                        var shifted=new string(requested.Text!.Select(character=>character is >= 'a' and <= 'z' ? char.ToUpperInvariant(character) : character).ToArray());
                        if(shifted!=requested.Text)
                        {
                            action=requested with {Label=shifted,Text=shifted};
                            if(shifted.Length==1 && profile.Actions.ContainsKey("latin:upper:"+shifted)) effectiveId="latin:upper:"+shifted;
                        }
                    }
                    output = writer.Send(action, () => running && readFocus() == target);
                    if (!output.Success)
                    {
                        HandleOutputFailure(output, readFocus);
                        break;
                    }
                    sent++;
                    if(requested.Kind is ActionKind.SmallTransform or ActionKind.VoicingTransform or ActionKind.CombinedTransform)
                        composition[compositionCursor-1]=effectiveId;
                    else
                        TrackSuccessfulAction(effectiveId,requested);
                    performedId = effectiveId; performedLabel = action.Label; performedCause = emission.Cause;
                }
            }
        }
        return new(result, State, output, sent, performedId, performedLabel, performedCause,inputLayer);
    }

    private void SwitchInputLayer(InputLayer next)
    {
        inputLayer=next;generation++;engine=profile.CreateEngine(inputLayer);previousTimestamp=null;nextBackspaceRepeatAtMs=null;ClearComposition();
        State=$"{LayerLabel(inputLayer)}レイヤー：左右を中央へ・全ボタンを離してください";
    }

    public static string LayerLabel(InputLayer layer)=>layer==InputLayer.Kana ? "かな" : "英字";
    private static bool IsInputLayerAction(ActionKind kind)=>kind is ActionKind.ToggleInputLayer or ActionKind.SetLatinLayer or ActionKind.SetKanaLayer;
    private InputLayer ResolveInputLayer(ActionKind kind)=>kind switch
    {
        ActionKind.ToggleInputLayer=>inputLayer==InputLayer.Kana ? InputLayer.Latin : InputLayer.Kana,
        ActionKind.SetLatinLayer=>InputLayer.Latin,
        ActionKind.SetKanaLayer=>InputLayer.Kana,
        _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private OutputResult ReleaseHeldActions()
    {
        var result = writer.Release();
        heldActionIds.Clear();
        nextBackspaceRepeatAtMs = null;
        return result;
    }

    private void HandleOutputFailure(OutputResult failure, Func<FocusToken> readFocus)
    {
        if (failure.Failure == OutputFailure.AuthorizationChanged && running) Retarget(readFocus());
        else Pause(failure.Message);
    }

    private void Retarget(FocusToken focus)
    {
        generation++; engine.Reset(); previousTimestamp=null; target=focus.Valid ? focus : default; ClearComposition();
        var cleanup = ReleaseHeldActions();
        buttonsWithoutTarget = null;
        if(!cleanup.Success)
        {
            running=false;target=default;State=cleanup.Message;return;
        }
        State=target.Valid ? "入力先変更：左右を中央へ・全ボタンを離してください" : "入力有効：入力先なし";
    }

    private void TrackSuccessfulAction(string actionId,ActionBinding action)
    {
        if(CharacterTransforms.CanTrack(actionId)) { InsertComposition(actionId);return; }
        if(action.Kind==ActionKind.Text) { ClearComposition();return; }
        if(action.Keys.Length==1)
        {
            switch(action.Keys[0])
            {
                case "Left": compositionCursor=Math.Max(0,compositionCursor-1);return;
                case "Right": compositionCursor=Math.Min(composition.Count,compositionCursor+1);return;
                case "Home": compositionCursor=0;return;
                case "End": compositionCursor=composition.Count;return;
                case "Backspace":
                    if(compositionCursor>0) { composition.RemoveAt(--compositionCursor); }
                    return;
                case "Delete":
                    if(compositionCursor<composition.Count) composition.RemoveAt(compositionCursor);
                    return;
            }
        }
        if(!actionId.StartsWith("key:",StringComparison.Ordinal) && action.Label.EnumerateRunes().Count()==1)
            InsertComposition(null);
        else
            ClearComposition();
    }
    private void InsertComposition(string? actionId)
    {
        composition.Insert(compositionCursor,actionId);compositionCursor++;
    }
    private void ClearComposition() { composition.Clear();compositionCursor=0; }
}
