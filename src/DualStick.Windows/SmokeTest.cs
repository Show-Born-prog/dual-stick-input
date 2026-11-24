using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Text.Json;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public static class SmokeTest
{
    // Explicit developer-only smoke mode. Sends fixed test keys solely to a window owned by this process.
    public static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var log=new List<string>(); int exit=1;
        try
        {
            using(var sdl=new SdlInput())
            {
                var sample=sdl.Read();log.Add($"PASS SDL initialize/poll/dispose version={sdl.Version}; {sample.Diagnostic}");
            }
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
            var migrationPath=Path.Combine(directory,"migration-profile.json");
            var legacy=Profile.Japanese();legacy.Actions.Remove("key:Shift");legacy.Actions.Remove("symbol:！");legacy.Actions.Remove("symbol:fullwidth-space");legacy.Actions.Remove("symbol:｡");legacy.Actions.Remove("number:0");legacy.Actions.Remove("number:9");
            legacy.Actions.Remove("ゎ");legacy.Actions.Remove("ゔ");legacy.Actions.Remove("ヴ");
            legacy.Actions["symbol:;"]=legacy.Actions["symbol:;"] with {Label=";"};legacy.Actions["。"] = legacy.Actions["。"] with {Label="。"};
            File.WriteAllText(migrationPath,legacy.ToJson());
            var migrationHost=new ControllerHost(migrationPath);var migratedText=File.ReadAllText(migrationPath);
            using var migratedDocument=JsonDocument.Parse(migratedText);var migratedActions=migratedDocument.RootElement.GetProperty("Actions");
            Require(migrationHost.GetProfile().Actions.ContainsKey("key:Shift")
                && migrationHost.GetProfile().Actions["symbol:space"] is {Label:"半角スペース",Text:" "}
                && migrationHost.GetProfile().Actions["symbol:fullwidth-space"] is {Label:"全角スペース",Text:"　"}
                && migrationHost.GetProfile().Actions["symbol:！"] is {Label:"！ (全角)",Text:"！"}
                && migrationHost.GetProfile().Actions["symbol:｡"] is {Label:"｡ (半角)",Text:"｡"}
                && migrationHost.GetProfile().Actions["symbol:;"] is {Label:"; (半角)"}
                && migrationHost.GetProfile().Actions["。"] is {Label:"。 (全角)",Kind:ActionKind.Text,Text:"。"}
                && migrationHost.GetProfile().Actions["number:0"] is {Text:"0"} && migrationHost.GetProfile().Actions["number:9"] is {Text:"9"}
                && migrationHost.GetProfile().Actions["ゎ"] is {Kind:ActionKind.Keys,Keys:["X","W","A"]}
                && migrationHost.GetProfile().Actions["ゔ"] is {Kind:ActionKind.Keys,Keys:["V","U"]}
                && migrationHost.GetProfile().Actions["ヴ"] is {Kind:ActionKind.Text,Text:"ヴ"}
                && migratedActions.TryGetProperty("key:Shift",out _) && migratedActions.TryGetProperty("symbol:！",out _)
                && migratedActions.TryGetProperty("symbol:fullwidth-space",out _) && migratedActions.TryGetProperty("symbol:｡",out _)
                && migratedActions.TryGetProperty("number:0",out _) && migratedActions.TryGetProperty("number:9",out _)
                && migratedActions.TryGetProperty("ゎ",out _) && migratedActions.TryGetProperty("ゔ",out _) && migratedActions.TryGetProperty("ヴ",out _)
                && migratedActions.TryGetProperty("symbol:space",out var savedSpace) && savedSpace.GetProperty("Text").GetString()==" ",
                "Existing profile did not persist newly added built-in actions");
            var orderedChoices=MainWindow.BuildActionChoices(migrationHost.GetProfile());
            int ChoiceIndex(string id)=>Array.FindIndex(orderedChoices,choice=>choice.Id==id);
            Require(orderedChoices[0].Id=="" && ChoiceIndex("あ")<ChoiceIndex("latin:lower:a")
                && ChoiceIndex("latin:lower:z")<ChoiceIndex("latin:upper:A")
                && ChoiceIndex("latin:upper:Z")<ChoiceIndex("number:0")
                && ChoiceIndex("number:9")<ChoiceIndex("symbol:space")
                && ChoiceIndex("symbol:fullwidth-space")==ChoiceIndex("symbol:space")+1
                && ChoiceIndex("symbol:；")==ChoiceIndex("symbol:;")+1
                && ChoiceIndex("。")<ChoiceIndex("transform:small")
                && ChoiceIndex("transform:combined")<ChoiceIndex("key:A")
                && ChoiceIndex("key:Insert")<ChoiceIndex("layer:toggle"),
                "Assignment choices were not grouped in the intended order");
            foreach(var half in Enumerable.Range(0x21,0x0f).Concat(Enumerable.Range(0x3a,0x07))
                .Concat(Enumerable.Range(0x5b,0x06)).Concat(Enumerable.Range(0x7b,0x04)).Select(code=>(char)code))
                Require(ChoiceIndex("symbol:"+(char)(half+0xfee0))==ChoiceIndex("symbol:"+half)+1,"Width pair is not adjacent: "+half);
            log.Add("PASS assignment choices grouped by purpose with adjacent clearly labeled half/full-width symbol pairs");
            var smokeProfilePath=Path.Combine(directory,"smoke-profile.json");
            ProfileStore.Save(smokeProfilePath,Profile.Japanese());
            var host=new ControllerHost(smokeProfilePath);
            var stored=host.GetProfile();
            stored.LatinLayers=[new("L",stored.LatinLeft[Direction.NorthWest])];
            stored.Buttons["Home"]="layer:toggle";stored.LatinButtons["Home"]="layer:toggle";
            host.Apply(stored,true);
            host.UpdateHud(new(){Opacity=0.67,Left=48,Top=52});stored=host.GetProfile();
            var restoredHost=new ControllerHost(host.ProfilePath);
            Require(restoredHost.GetProfile().ToJson()==stored.ToJson(),"Saved host profile was not restored");
            Require(restoredHost.GetProfile().Hud is {Opacity:0.67,Left:48,Top:52},"HUD settings were not restored");
            var changed=stored.Copy();changed.Options=changed.Options with { CommitMode=DualStick.Core.CommitMode.OnDeflect };
            bool saveFailed=false;
            using(var locked=new FileStream(host.ProfilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                try { host.Apply(changed,true); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { saveFailed=true; }
            }
            Require(saveFailed && host.GetProfile().ToJson()==stored.ToJson(),"Failed host save changed the active profile");
            log.Add("PASS host profile/HUD persistence, reload, and old configuration preserved after failed save");
            var lifecycleProfilePath=Path.Combine(directory,"lifecycle-profile.json");
            ProfileStore.Save(lifecycleProfilePath,Profile.Japanese());
            var lifecycleHost=new ControllerHost(lifecycleProfilePath);
            long lifecycleTime=0;
            HostSnapshot LifecycleStep(FocusToken focus,bool connected=true,params string[] buttons)
            {
                lifecycleTime++;
                var frame=new InputFrame(0,0,0,0,buttons.ToHashSet(StringComparer.Ordinal),connected);
                return lifecycleHost.ProcessSample(new(frame,"Synthetic smoke controller","Lifecycle host path",lifecycleTime),()=>focus,lifecycleTime);
            }
            var lifecycleFocus=new FocusToken(11,22,0);
            lifecycleHost.RequestStart();var waitingSnapshot=LifecycleStep(default,true,"Home");LifecycleStep(default);
            var startedSnapshot=LifecycleStep(lifecycleFocus);
            var pausedSnapshot=LifecycleStep(lifecycleFocus,true,"Plus");LifecycleStep(lifecycleFocus);
            var resumedSnapshot=LifecycleStep(lifecycleFocus,true,"Plus");LifecycleStep(lifecycleFocus);
            var disconnectedSnapshot=LifecycleStep(lifecycleFocus,false);
            Require(waitingSnapshot.Waiting && !waitingSnapshot.Running
                && waitingSnapshot.Result is {InputLayer:InputLayer.Latin,PerformedActionId:"layer:toggle",PerformedCause:"waiting-direct-button"}
                && startedSnapshot.Running && startedSnapshot.Result?.InputLayer==InputLayer.Latin
                && !pausedSnapshot.Running && pausedSnapshot.VisibleButtons?.Contains("Plus")==true
                && resumedSnapshot.Running && !disconnectedSnapshot.Running,
                "ControllerHost start/pause/resume/disconnect sample lifecycle changed");
            lifecycleHost.Stop();
            log.Add("PASS production ControllerHost path preserved start-wait layer switch, Plus pause/resume, visibility, and disconnect stop");
            var main=new MainWindow(host);main.Show();
            var kanaCenterBefore=host.GetProfile().Options.OnReturnGroupButtonCenter;
            main.BehaviorLayerCombo.SelectedIndex=(int)InputLayer.Latin;main.GroupButtonCenterCheck.IsChecked=true;main.ApplyModeSettings();
            var uiSaved=ProfileStore.Load(host.ProfilePath);
            Require(uiSaved.LatinControls.OnReturnGroupButtonCenter && uiSaved.Options.OnReturnGroupButtonCenter==kanaCenterBefore,
                "English B-mode checkbox was not persisted independently by the UI path");
            var savedLatinButton=uiSaved.LatinLayers.Single(binding=>binding.Button=="L");
            var savedLatinCenter=uiSaved.LatinGroups.Single(group=>group.Id==savedLatinButton.GroupId).CenterAction;
            Require(savedLatinCenter=="latin:lower:a" && uiSaved.Buttons.GetValueOrDefault("Home")=="layer:toggle",
                "Saved English L group or layer-toggle action was not retained");
            log.Add("PASS existing-profile built-ins and English B-mode UI setting migrated and persisted");
            main.Dispatcher.InvokeAsync(async ()=>
            {
                Window? target=null;
                try
                {
                    await Task.Delay(250);
                    Capture(main,Path.Combine(directory,"main.png"));Capture(main.Hud,Path.Combine(directory,"hud.png"));
                    log.Add("PASS WPF main and HUD rendered");
                    main.Hud.MoveTo(72,76);await Task.Delay(80);
                    Require(host.GetProfile().Hud is {Left:72,Top:76,Opacity:0.67},"HUD move was not persisted");
                    Require(Math.Abs(main.Hud.Opacity-0.67)<0.001,"HUD opacity was not applied");
                    log.Add("PASS HUD position and opacity applied and persisted");
                    var textbox=new TextBox { FontSize=24,Margin=new Thickness(20),AcceptsReturn=true };
                    InputMethod.SetIsInputMethodEnabled(textbox,false);
                    var observed=new List<Key>(); textbox.PreviewKeyDown+=(_,e)=>observed.Add(e.Key);
                    target=new Window { Title="DualStick private output smoke test",Width=520,Height=240,Content=textbox };
                    target.Activated+=(_,_)=>textbox.Focus();
                    target.Show();target.Activate();textbox.Focus();
                    var hwnd=new WindowInteropHelper(target).Handle;Native.SetForegroundWindow(hwnd);
                    await Task.Delay(200);
                    using var focus=new FocusMonitor();
                    var token=focus.Read(true);
                    File.WriteAllText(Path.Combine(directory,"stage.txt"),"Waiting for private smoke textbox focus; no keys sent yet.");
                    var deadline=DateTime.UtcNow.AddSeconds(45);
                    while ((token.Window!=hwnd || !token.Valid) && DateTime.UtcNow<deadline)
                    { await Task.Delay(100);token=focus.Read(true); }
                    Require(token.Window==hwnd && token.Valid,"Private target did not acquire focus; no keys sent");
                    main.Hud.Hide();main.Hud.Show();await Task.Delay(50);
                    Require(Native.GetForegroundWindow()==hwnd,"HUD show stole foreground");
                    var hudStyle=Native.GetWindowLongPtr(new WindowInteropHelper(main.Hud).Handle,-20).ToInt64();
                    Require((hudStyle&0x08000000)!=0,"HUD NOACTIVATE missing");
                    Require((hudStyle&0x20)==0,"HUD is still mouse-transparent and cannot be dragged");
                    log.Add("PASS HUD show preserved private target foreground; NOACTIVATE present and mouse input enabled");
                    var writer=new OutputWriter(new WindowsKeyboard());
                    void SendAction(ActionBinding action)
                    {
                        var now=focus.Read(true);
                        Require(now.Window==hwnd,"Private target lost foreground; aborting smoke");
                        var result=writer.Send(action,()=>focus.Read(true)==now && Native.GetForegroundWindow()==hwnd);
                        Require(result.Success,result.Message);
                    }
                    void Send(params string[] keys)=>SendAction(new("fixed smoke",keys));
                    Send("K","A");await Task.Delay(120);Require(textbox.Text=="ka","Romaji key batch not received as ka");
                    Send("Backspace");await Task.Delay(100);Require(textbox.Text=="k","Backspace did not delete");
                    SendAction(Profile.Japanese().Actions["symbol:space"]);await Task.Delay(100);Require(textbox.Text=="k ","Unicode half-width space was not received exactly");
                    Send("Backspace");await Task.Delay(100);Require(textbox.Text=="k","Unicode half-width space cleanup failed");
                    SendAction(Profile.Japanese().Actions["number:7"]);await Task.Delay(100);Require(textbox.Text=="k7","Unicode half-width number was not received exactly");
                    Send("Backspace");await Task.Delay(100);Require(textbox.Text=="k","Unicode half-width number cleanup failed");
                    Send("Space","Enter");await Task.Delay(100);Require(textbox.Text=="k \r\n","Space/Enter not received");
                    Send("Down");await Task.Delay(100);Require(observed.Contains(Key.Down),"Extended Down key not received");
                    SendAction(new("fixed Unicode symbols",[],ActionKind.Text,"（）：；"));await Task.Delay(100);
                    Require(textbox.Text=="k \r\n（）：；","Unicode full-width symbols were not received exactly");
                    SendAction(Profile.Japanese().Actions["ヴ"]);await Task.Delay(100);
                    Require(textbox.Text=="k \r\n（）：；ヴ","Unicode katakana vu was not received exactly");
                    textbox.Clear();
                    var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
                    HostSnapshot HostStep(InputFrame frame)
                    {
                        var time=SdlInput.Now;
                        return host.ProcessSample(new(frame,"Synthetic smoke controller","Saved-profile host path",time),()=>focus.Read(true),time);
                    }
                    HostSnapshot TraceHostStep(string stage,InputFrame frame)
                    {
                        var trace=HostStep(frame);var value=trace.Result;
                        log.Add($"TRACE {stage} running={trace.Running} layer={value?.InputLayer} status={value?.Engine.Status} " +
                            $"emissions={string.Join(',',value?.Engine.Emissions.Select(emission=>emission.ActionId) ?? [])} performed={value?.PerformedActionId ?? "<none>"}");
                        return trace;
                    }
                    host.RequestStart();TraceHostStep("start-neutral",neutral);
                    TraceHostStep("toggle-down",neutral with {Buttons=new HashSet<string>{"Home"}});TraceHostStep("toggle-up",neutral);
                    TraceHostStep("group-down",neutral with {Buttons=new HashSet<string>{"L"}});var groupCenter=TraceHostStep("group-up",neutral);await Task.Delay(100);
                    var groupResult=groupCenter.Result;
                    log.Add($"TRACE saved-host English center layer={groupResult?.InputLayer} status={groupResult?.Engine.Status} " +
                        $"group={groupResult?.Engine.GroupId ?? "<none>"} candidate={groupResult?.Engine.Candidate ?? "<none>"} " +
                        $"emissions={string.Join(',',groupResult?.Engine.Emissions.Select(emission=>emission.ActionId) ?? [])} " +
                        $"performed={groupResult?.PerformedActionId ?? "<none>"} output={groupResult?.Output?.Success.ToString() ?? "<none>"} textLength={textbox.Text.Length}");
                    Require(groupCenter.Result?.PerformedActionId=="latin:lower:a" && textbox.Text=="a",
                        "Saved English UI profile did not reach the native target through ControllerHost");
                    host.Pause();
                    log.Add("PASS saved English UI profile reached native textbox through the production ControllerHost sample path");
                    textbox.Text="0123456789abcdef";textbox.CaretIndex=textbox.Text.Length;
                    var repeatProfile=Profile.Japanese();repeatProfile.Buttons["Capture"]="key:Backspace";
                    var repeatWriter=new OutputWriter(new WindowsKeyboard());var repeatSession=new InputSession(repeatProfile,repeatWriter,Native.GetKeyboardRepeatSettings());
                    token=focus.Read(true);
                    repeatSession.Start(token);var frameTime=SdlInput.Now;
                    repeatSession.Step(neutral,frameTime,frameTime,token,()=>focus.Read(true));
                    var heldFrame=neutral with {Buttons=new HashSet<string>{"Capture"}};var until=DateTime.UtcNow.AddMilliseconds(1600);
                    while(DateTime.UtcNow<until)
                    {
                        frameTime=SdlInput.Now;repeatSession.Step(heldFrame,frameTime,frameTime,focus.Read(true),()=>focus.Read(true));
                        await Task.Delay(10);
                    }
                    frameTime=SdlInput.Now;repeatSession.Step(neutral,frameTime,frameTime,focus.Read(true),()=>focus.Read(true));
                    await Task.Delay(100);Require(textbox.Text.Length<=13,"Backspace hold did not produce keyboard repeat");
                    var afterRelease=textbox.Text;await Task.Delay(150);Require(textbox.Text==afterRelease && repeatWriter.HeldCount==0,"Backspace continued after release");
                    log.Add("PASS held Backspace followed Windows repeat settings and stopped on release");
                    textbox.Clear();
                    var shiftProfile=Profile.Japanese();shiftProfile.LatinButtons["Capture"]="key:Shift";
                    var shiftWriter=new OutputWriter(new WindowsKeyboard());var shiftSession=new InputSession(shiftProfile,shiftWriter);
                    token=focus.Read(true);long FrameTime()=>SdlInput.Now;
                    SessionResult Step(DualStick.Core.InputFrame frame)
                    {var time=FrameTime();return shiftSession.Step(frame,time,time,focus.Read(true),()=>focus.Read(true));}
                    shiftSession.Start(token);Step(neutral);
                    Step(neutral with {Buttons=new HashSet<string>{"Home"}});Step(neutral);
                    Step(neutral with {Buttons=new HashSet<string>{"Capture"}});
                    Step(new(-1,-1,-1,0,new HashSet<string>{"Capture"}));
                    var upper=Step(new(-1,-1,0,0,new HashSet<string>{"Capture"}));Step(neutral);await Task.Delay(100);
                    Require(upper.PerformedActionId=="latin:upper:B" && textbox.Text=="B","Held Shift did not capitalize English Unicode");
                    shiftSession.Pause();Require(shiftWriter.HeldCount==0,"Shift remained held after session pause");
                    log.Add("PASS held Shift capitalized English text and released cleanly");
                    Require(writer.HeldCount==0,"Output left owned key down");
                    Require(!new ushort[]{0x4b,0x41,8,0x10,0x20,0x0d,0x28}.Any(k=>(Native.GetAsyncKeyState(k)&0x8000)!=0),"OS key remained down");
                    log.Add("PASS actual SendInput to private textbox: romaji, deletion, Space, Enter, extended Down, Unicode, holds, no stuck keys");
                    log.Add("NOT TESTED physical USB input, Google Japanese Input, ATC, actual HUD clicks, performance/DPI");
                    exit=0;
                }
                catch(Exception ex) { log.Add("FAIL "+ex); }
                finally { target?.Close();main.Close();app.Shutdown(); }
            });
            app.Run();
        }
        catch(Exception ex) { log.Add("FAIL "+ex); }
        File.WriteAllLines(Path.Combine(directory,"smoke.log"),log);
        File.WriteAllText(Path.Combine(directory,"stage.txt"),$"Completed exit={exit}");return exit;
    }
    private static void Require(bool condition,string message) { if(!condition) throw new InvalidOperationException(message); }
    private static void Capture(Window window,string path)
    {
        window.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);encoder.Save(file);
    }
}
