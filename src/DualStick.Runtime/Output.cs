namespace DualStick.Runtime;

public readonly record struct KeyEvent(KeyStroke Key, bool Up);
public readonly record struct SendAttempt(int Inserted, int Error);
public interface IKeyboardBackend
{
    SendAttempt Send(IReadOnlyList<KeyEvent> events);
    bool IsPhysicallyDown(ushort key);
}
public enum OutputFailure { None, AuthorizationChanged, PhysicalKeyHeld, IncompleteSend, HeldKeyCleanup }
public sealed record OutputResult(bool Success, string Message, int Requested = 0, int Inserted = 0,
    OutputFailure Failure = OutputFailure.None);

/// <summary>Single-threaded synchronous batches. Never retries text. Owns intentional holds and incomplete downs.</summary>
public sealed class OutputWriter(IKeyboardBackend backend)
{
    private readonly HashSet<KeyStroke> held = [];
    private readonly HashSet<KeyStroke> intentionalHeld = [];
    public int HeldCount => held.Count;
    public OutputResult? SetHeld(IEnumerable<ActionBinding> desiredActions, Func<bool> stillAuthorized)
    {
        var desired=desiredActions.Select(ResolveHeldKey).ToHashSet();
        if(held.Any(key=>!intentionalHeld.Contains(key)))
            return new(false,"未解放キーあり：停止して解放を再試行してください",Failure:OutputFailure.HeldKeyCleanup);
        if(desired.SetEquals(intentionalHeld)) return null;
        var released=intentionalHeld.Except(desired).OrderBy(key=>key.VirtualKey).Select(key=>new KeyEvent(key,true));
        var pressed=desired.Except(intentionalHeld).OrderBy(key=>key.VirtualKey).ToArray();
        if(HasPhysicalConflict(pressed))
            return new(false,"物理キーボードのキー保持を検出：送出を中止",Failure:OutputFailure.PhysicalKeyHeld);
        var events=released.Concat(pressed.Select(key=>new KeyEvent(key,false))).ToArray();
        if(!stillAuthorized()) return new(false,"入力先または状態が変化：送出を破棄",Failure:OutputFailure.AuthorizationChanged);
        var attempt=backend.Send(events);
        if(attempt.Inserted<0 || attempt.Inserted>events.Length) throw new InvalidOperationException("Invalid native send count.");
        foreach(var e in events.Take(attempt.Inserted))
        {
            if(e.Up) { held.Remove(e.Key);intentionalHeld.Remove(e.Key); }
            else { held.Add(e.Key);intentionalHeld.Add(e.Key); }
        }
        if(attempt.Inserted!=events.Length)
        {
            var cleanup=Release();
            return new(false,$"保持キー送出失敗 {attempt.Inserted}/{events.Length}（エラー {attempt.Error}） / {cleanup.Message}",events.Length,attempt.Inserted,
                cleanup.Success?OutputFailure.IncompleteSend:OutputFailure.HeldKeyCleanup);
        }
        return new(true,desired.Count==0?"保持キー解放済み":"キー保持中（ボタンを離すと解放）",events.Length,attempt.Inserted);
    }
    public OutputResult Send(ActionBinding action, Func<bool> stillAuthorized)
    {
        if (held.Any(key=>!intentionalHeld.Contains(key))) return new(false, "未解放キーあり：停止して解放を再試行してください", Failure:OutputFailure.HeldKeyCleanup);
        var keys = action.Kind switch
        {
            ActionKind.Keys => action.Keys.Select(KeyCatalog.Resolve).ToArray(),
            ActionKind.Text => action.Text!.Select(c=>new KeyStroke(0,false,c)).ToArray(),
            _ => throw new ArgumentException("変換アクションは送出前に解決する必要があります。")
        };
        if(keys.Any(intentionalHeld.Contains))
            return new(false,"保持中のキーと同じキーは重ねて送出できません",Failure:OutputFailure.PhysicalKeyHeld);
        // Do not interfere with a physical modifier, or release a key the user is holding.
        if (HasPhysicalConflict(keys))
            return new(false, "物理キーボードのキー保持を検出：送出を中止", Failure:OutputFailure.PhysicalKeyHeld);
        var events = keys.SelectMany(k => new[] { new KeyEvent(k, false), new KeyEvent(k, true) }).ToArray();
        if (!stillAuthorized()) return new(false, "入力先または状態が変化：送出を破棄", Failure:OutputFailure.AuthorizationChanged);
        var attempt = backend.Send(events);
        if (attempt.Inserted < 0 || attempt.Inserted > events.Length)
            throw new InvalidOperationException("Invalid native send count.");
        foreach (var e in events.Take(attempt.Inserted))
            if (e.Up) held.Remove(e.Key); else held.Add(e.Key);
        if (attempt.Inserted != events.Length)
        {
            var cleanup = Release();
            return new(false, $"送出失敗 {attempt.Inserted}/{events.Length}（エラー {attempt.Error}） / {cleanup.Message}", events.Length, attempt.Inserted,
                cleanup.Success ? OutputFailure.IncompleteSend : OutputFailure.HeldKeyCleanup);
        }
        return new(true, "OS送出済み（IME確定は別）", events.Length, attempt.Inserted);
    }
    public OutputResult Release()
    {
        if (held.Count == 0) return new(true, "未解放キーなし");
        var events = held.Select(k => new KeyEvent(k, true)).ToArray();
        var attempt = backend.Send(events);
        foreach (var e in events.Take(Math.Clamp(attempt.Inserted, 0, events.Length))) {held.Remove(e.Key);intentionalHeld.Remove(e.Key);}
        return new(held.Count == 0, held.Count == 0 ? "キー解放済み" : "キー解放失敗：保持キーを物理キーボードで押して離してください", events.Length, attempt.Inserted,
            held.Count == 0 ? OutputFailure.None : OutputFailure.HeldKeyCleanup);
    }
    private bool HasPhysicalConflict(IEnumerable<KeyStroke> keys)
    {
        var owned=intentionalHeld.Where(key=>key.Unicode is null).Select(key=>key.VirtualKey).ToHashSet();
        return new ushort[]{0x10,0x11,0x12,0x5b,0x5c}.Concat(keys.Where(key=>key.Unicode is null).Select(key=>key.VirtualKey))
            .Distinct().Any(key=>!owned.Contains(key) && backend.IsPhysicallyDown(key));
    }
    private static KeyStroke ResolveHeldKey(ActionBinding action)
    {
        if(action.Kind!=ActionKind.Keys || action.Keys.Length!=1)
            throw new ArgumentException("保持アクションは単一キーである必要があります。");
        return KeyCatalog.Resolve(action.Keys[0]);
    }
}
