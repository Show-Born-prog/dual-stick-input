using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.Json;
using System.Runtime.InteropServices;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public static class SmokeTest
{
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
    private static extern nint SendWindowMessage(nint hwnd,uint message,nint wParam,nint lParam);
    [DllImport("user32.dll", EntryPoint="PostMessageW")]
    private static extern bool PostWindowMessage(nint hwnd, uint message, nint wParam, nint lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out System.Drawing.Point point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32.dll", EntryPoint="mouse_event")]
    private static extern void MouseEvent(uint flags, uint x, uint y, uint data, nuint extra);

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
            var changed=stored.Copy();changed.Options=changed.Options with { GroupMode=GroupMode.Latched };
            bool saveFailed=false;
            using(var locked=new FileStream(host.ProfilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                try { host.Apply(changed,true); }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { saveFailed=true; }
            }
            Require(saveFailed && host.GetProfile().ToJson()==stored.ToJson(),"Failed host save changed the active profile");
            log.Add("PASS host profile/HUD persistence, reload, and old configuration preserved after failed save");
            var lifecycleProfilePath=Path.Combine(directory,"lifecycle-profile.json");
            var lifecycleProfile=Profile.Japanese();
            lifecycleProfile.Buttons.Remove("Plus");
            lifecycleProfile.Buttons["Capture"]="input:toggle";
            lifecycleProfile.LatinButtons["Home"]="input:toggle";
            ProfileStore.Save(lifecycleProfilePath,lifecycleProfile);
            var lifecycleHost=new ControllerHost(lifecycleProfilePath);
            long lifecycleTime=0;
            HostSnapshot LifecycleStep(FocusToken focus,bool connected=true,params string[] buttons)
            {
                lifecycleTime++;
                var frame=new InputFrame(0,0,0,0,buttons.ToHashSet(StringComparer.Ordinal),connected);
                return lifecycleHost.ProcessSample(new(frame,"Synthetic smoke controller","Lifecycle host path",lifecycleTime),()=>focus,lifecycleTime);
            }
            var lifecycleFocus=new FocusToken(11,22,0);
            Require(!LifecycleStep(default,true,"Plus").Running,"Old toggle assignment remained active");
            LifecycleStep(default);
            var enabledSnapshot=LifecycleStep(default,true,"Capture");
            var heldToggle=LifecycleStep(default,true,"Capture");
            LifecycleStep(default);
            var layerSnapshot=LifecycleStep(default,true,"Home");
            Require(LifecycleStep(default,true,"Home").Running,"Holding the layer button toggled input in the new layer");
            LifecycleStep(default);
            var startedSnapshot=LifecycleStep(lifecycleFocus);
            Require(LifecycleStep(lifecycleFocus,true,"Capture").Running,"Kana toggle remained active in English");
            LifecycleStep(lifecycleFocus);
            var pausedSnapshot=LifecycleStep(lifecycleFocus,true,"Plus","Home");LifecycleStep(lifecycleFocus);
            var resumedSnapshot=LifecycleStep(lifecycleFocus,true,"Home");LifecycleStep(lifecycleFocus);
            var disconnectedSnapshot=LifecycleStep(lifecycleFocus,false);
            Require(enabledSnapshot.Running && heldToggle.Running && layerSnapshot.Running
                && layerSnapshot.Result is {InputLayer:InputLayer.Latin,PerformedActionId:"layer:toggle",Output:{Inserted:0}}
                && startedSnapshot.Running && startedSnapshot.Result?.InputLayer==InputLayer.Latin
                && !pausedSnapshot.Running && pausedSnapshot.VisibleButtons?.Contains("Plus")==true
                && resumedSnapshot.Running && !disconnectedSnapshot.Running,
                "ControllerHost input toggle, focus, or disconnect behavior failed");
            lifecycleHost.Stop();
            log.Add("PASS saved per-layer power bindings: enable without focus, held layer switch, inactive-layer button, simultaneous toggles, resume and disconnect");
            CheckModelSwitch(directory);
            log.Add("PASS model identification, model-specific controls, rendered artwork, independent profiles, draft restoration and restart");
            CheckAssignmentEditor(directory);
            log.Add("PASS rendered assignment editor: search, custom actions, cancellation, saved assignments and layer switching");
            CheckTitleBar(directory);
            log.Add("PASS integrated title bar: spacing, right edge, tab and switch stability, USB states and caption commands");
            CheckRelayDetails(directory);
            log.Add("PASS Relay details: calibration draft, validation, undo, save, aligned reset buttons, live HUD and JSON");
            CheckInputMonitor(directory);
            log.Add("PASS input monitor: live stick travel, simultaneous presses, candidate, output, disconnect, fixed positions, details, layer bindings and settings retry");
            var main=new MainWindow(host);main.Show();
            var kanaCenterBefore=host.GetProfile().Options.OnReturnGroupButtonCenter;
            main.BehaviorLayerCombo.SelectedIndex=(int)InputLayer.Latin;main.GroupButtonCenterCheck.IsChecked=true;main.ApplyBehaviorSettings();
            main.InputToggleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(host.Snapshot.Running && Equals(main.InputToggleButton.DataContext,true),"Window switch did not enable immediately");
            main.InputToggleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!host.Snapshot.Running && Equals(main.InputToggleButton.DataContext,false),"Window switch did not disable");
            log.Add("PASS main window input toggle updates enable/disable state immediately");
            main.LayoutTab.IsSelected=true;
            void ClearCancelBinding()
            {
                ClickPhysicalButton(main.VisualEditor,"Minus");
                Require(main.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"role:Cancel"},"Expected the saved cancel button");
                main.VisualEditor.AssignmentPicker.SelectedItem=main.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.MenuLabel=="割当てを解除");
                main.SaveLayoutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            ClearCancelBinding();
            var cleared=ProfileStore.Load(host.ProfilePath);
            Require(cleared.Options.CancelButton==null && cleared.LatinControls.CancelButton=="Minus","Clearing kana cancel changed the English binding");
            main.VisualEditor.Latin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClearCancelBinding();
            cleared=ProfileStore.Load(host.ProfilePath);
            Require(cleared.Options.CancelButton==null && cleared.LatinControls.CancelButton==null,"Unassigned cancel buttons did not survive reload");
            log.Add("PASS clear cancel independently in the editor and persist both layers without a cancel button");
            void ClearStickCenter()
            {
                var editor=main.VisualEditor;
                ClickPhysicalButton(editor,"LS");
                Require(editor.ActionPicker.SelectedItem is Choice {Id:"role:Center"},"Expected the saved center binding");
                editor.ActionPicker.SelectedItem=editor.ActionPicker.Items.Cast<Choice>().Single(c=>c.MenuLabel=="割当てを解除");
                editor.CloseSheet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForSheetMotion(main,()=>!editor.Overlay.IsVisible);
                main.SaveLayoutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            ClearStickCenter();
            cleared=ProfileStore.Load(host.ProfilePath);
            Require(cleared.LatinControls.CenterButton==null && cleared.Options.CenterButton=="LS","Clearing English center changed the kana binding");
            main.VisualEditor.Kana.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClearStickCenter();
            cleared=ProfileStore.Load(host.ProfilePath);
            Require(cleared.Options.CenterButton==null && cleared.LatinControls.CenterButton==null,"Unassigned center buttons did not survive reload");
            log.Add("PASS clear center independently through the stick-press editor and save both layers without a center button");
            ClickPhysicalButton(main.VisualEditor,"Plus");
            main.VisualEditor.AssignmentPicker.SelectedItem=main.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.MenuLabel=="割当てを解除");
            ClickPhysicalButton(main.VisualEditor, "Capture");
            main.VisualEditor.AssignmentPicker.SelectedItem=main.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id=="hud:toggle");
            main.VisualEditor.Latin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClickPhysicalButton(main.VisualEditor,"X");
            main.VisualEditor.AssignmentPicker.SelectedItem=main.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id=="input:toggle");
            ClickPhysicalButton(main.VisualEditor, "ZR");
            main.VisualEditor.AssignmentPicker.SelectedItem=main.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id=="hud:toggle");
            main.SaveLayoutButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var uiSaved=ProfileStore.Load(host.ProfilePath);
            Require(!uiSaved.Buttons.Values.Contains("input:toggle") && uiSaved.LatinButtons["Plus"]=="input:toggle"
                && uiSaved.LatinButtons["X"]=="input:toggle","Saving zero kana and multiple English power bindings failed");
            Require(uiSaved.Buttons.GetValueOrDefault("Capture")=="hud:toggle"
                && uiSaved.LatinButtons.GetValueOrDefault("ZR")=="hud:toggle"
                && !uiSaved.Buttons.ContainsKey("ZR") && !uiSaved.LatinButtons.ContainsKey("Capture"),
                "Layer-specific HUD toggle assignments were not saved");
            Require(main.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"} && !main.SaveLayoutButton.IsEnabled,
                "Saving the English layer did not preserve its selected binding or clear the draft");
            main.VisualEditor.Kana.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClickPhysicalButton(main.VisualEditor, "Capture");
            Require(main.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"},"HUD assignment was not reloaded in the editor");
            main.VisualEditor.Latin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            ClickPhysicalButton(main.VisualEditor, "ZR");
            Require(main.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"},
                "English HUD assignment did not reopen in the visual editor");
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
                    CheckOrbit(main.Hud,uiSaved,directory);
                    log.Add("PASS Orbit HUD: selected group and candidate, live layer and buttons, center action, details, disconnect");
                    async Task SelectHudMenu(MenuItem item)
                    {
                        var menu=main.Hud.ContextMenu;
                        // WPF hit-tests right clicks at the mouse position. Dispatch only to the private HUD.
                        var surface=main.Hud.FloatingDials.IsVisible ? main.Hud.FloatingDials.BackDial : main.Hud.GroupDial;
                        var screen=surface.PointToScreen(new Point(surface.Width/2,surface.Height/2));
                        var pt=main.Hud.PointFromScreen(screen);
                        var client=VisualTreeHelper.GetDpi(main.Hud);
                        nint position=(int)(pt.X*client.DpiScaleX) | ((int)(pt.Y*client.DpiScaleY)<<16);
                        var handle=new WindowInteropHelper(main.Hud).Handle;
                        Require(GetCursorPos(out var previous),"Could not read cursor");
                        try
                        {
                            Require(SetCursorPos((int)screen.X,(int)screen.Y),"Could not point at private HUD");
                            await Task.Delay(60);
                            SendWindowMessage(handle,0x0200,0,position); // WM_MOUSEMOVE
                            SendWindowMessage(handle,0x0204,2,position); // WM_RBUTTONDOWN
                            SendWindowMessage(handle,0x0205,0,position); // WM_RBUTTONUP
                            await Task.Delay(80);
                            Require(menu.IsVisible && item.IsVisible && item.IsEnabled,"HUD menu item unavailable: "+item.Header);
                            var peer=new System.Windows.Automation.Peers.MenuItemAutomationPeer(item);
                            ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
                            await Task.Delay(80);
                            Require(!menu.IsOpen,"HUD menu stayed open after selection");
                        }
                        finally { SetCursorPos(previous.X,previous.Y); }
                    }
                    main.WindowState=WindowState.Minimized;
                    await SelectHudMenu(main.Hud.OpenSettingsItem);
                    Require(main.IsVisible && main.WindowState!=WindowState.Minimized && main.IsActive,"HUD menu did not restore settings");
                    var textbox=new TextBox { FontSize=24,Margin=new Thickness(20),AcceptsReturn=true };
                    InputMethod.SetIsInputMethodEnabled(textbox,false);
                    var observed=new List<Key>(); textbox.PreviewKeyDown+=(_,e)=>observed.Add(e.Key);
                    target=new Window { Title="DualStickInput private output smoke test",Width=520,Height=240,Content=textbox };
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
                    main.SimpleFormat.IsChecked=true;
                    main.Hud.MoveTo(75,78);
                    var dialProfile=ProfileStore.Load(host.ProfilePath);
                    Require(main.Hud.FloatingDials.IsVisible && dialProfile.Hud is {DialsOnly:true,Left:75,Top:78,Opacity:.67},
                        "HUD mode was not applied and preserved across position save");
                    await CheckFloatingDials(dialProfile,hwnd,directory);
                    Require(Equals(main.Hud.SwitchModeItem.Header,"表示形式切替"),"Wrong display format menu label");
                    main.HudOpacitySlider.Value=90;
                    await SelectHudMenu(main.Hud.SwitchModeItem);
                    Require(main.Hud.OrbitPanel.IsVisible && main.WindowFormat.IsChecked==true &&
                        ProfileStore.Load(host.ProfilePath).Hud is {DialsOnly:false,Opacity:.90,Left:75,Top:78}
                        && main.HudOpacitySlider.Value==90,"Menu failed to retain immediately applied opacity");
                    await SelectHudMenu(main.Hud.SwitchModeItem);
                    Require(main.Hud.FloatingDials.IsVisible && main.SimpleFormat.IsChecked==true
                        && ProfileStore.Load(host.ProfilePath).Hud.DialsOnly,"Menu failed to return to dials");
                    await SelectHudMenu(main.Hud.HideHudItem);
                    Require(!main.Hud.IsVisible && main.DetailsHudCheck.IsChecked==false && !host.Snapshot.HudVisible,"Menu hide failed");
                    main.DetailsHudCheck.IsChecked=true;main.DetailsHudCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    main.HudOpacitySlider.Value=67;main.WindowFormat.IsChecked=true;
                    Require(main.Hud.OrbitPanel.IsVisible && !ProfileStore.Load(host.ProfilePath).Hud.DialsOnly &&
                        Native.GetForegroundWindow()==hwnd,"Could not restore Orbit HUD or menu stole foreground");
                    log.Add("PASS HUD context menu: settings restore, both display modes, saved mode and opacity, hide and resume");
                    log.Add("PASS floating HUD: transparent idle dial, selected source origin, candidate focus, latched idle, interruption, position, mode persistence and foreground");
                    HostSnapshot HudStep(bool connected=true,params string[] buttons)
                    {
                        var time=SdlInput.Now;
                        var frame=new InputFrame(0,0,0,0,buttons.ToHashSet(StringComparer.Ordinal),connected);
                        var next=host.ProcessSample(new(frame,"Synthetic smoke controller","HUD toggle",time),()=>default,time);
                        main.Refresh();
                        return next;
                    }
                    HudStep();
                    var hidden=HudStep(true,"Capture");
                    Require(!hidden.Running && hidden.Result?.Output is null && !hidden.HudVisible
                        && !main.Hud.IsVisible && main.DetailsHudCheck.IsChecked==false,"HUD toggle failed with input disabled");
                    Require(!HudStep(true,"Capture").HudVisible,"Held HUD button repeated");
                    HudStep(false);
                    Require(!HudStep(true,"Capture").HudVisible,"Reconnect with HUD button held toggled visibility");
                    HudStep();HudStep(true,"Capture");
                    Require(main.Hud.IsVisible && main.DetailsHudCheck.IsChecked==true,"HUD button did not restore visibility");
                    main.DetailsHudCheck.IsChecked=false;main.DetailsHudCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(!host.Snapshot.HudVisible && !main.Hud.IsVisible,"Checkbox did not hide HUD");
                    HudStep();HudStep(true,"Capture");
                    await Task.Delay(50);
                    Require(Native.GetForegroundWindow()==hwnd,"HUD show stole foreground");
                    var hudStyle=Native.GetWindowLongPtr(new WindowInteropHelper(main.Hud).Handle,-20).ToInt64();
                    Require((hudStyle&0x08000000)!=0,"HUD NOACTIVATE missing");
                    Require((hudStyle&0x20)==0,"HUD is still mouse-transparent and cannot be dragged");
                    log.Add("PASS saved HUD toggle works with input disabled, tracks presses and reconnect, synchronizes the checkbox, and preserves foreground");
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
                    host.ToggleInput();TraceHostStep("enable-neutral",neutral);
                    TraceHostStep("toggle-down",neutral with {Buttons=new HashSet<string>{"Home"}});TraceHostStep("toggle-up",neutral);
                    var kanaHudInLatin=TraceHostStep("kana-hud-in-latin",neutral with {Buttons=new HashSet<string>{"Capture"}});
                    TraceHostStep("kana-hud-up",neutral);
                    Require(kanaHudInLatin.HudVisible,"Kana HUD button acted in the English layer");
                    var hudDuringInput=TraceHostStep("latin-hud-down",neutral with {Buttons=new HashSet<string>{"ZR"}});
                    TraceHostStep("hud-up",neutral);
                    Require(hudDuringInput.Running && !hudDuringInput.HudVisible && hudDuringInput.Result is {InputLayer:InputLayer.Latin,Output:null}
                        && textbox.Text.Length==0,"HUD toggle interfered with enabled input or sent keys");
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

    private static void CheckModelSwitch(string directory)
    {
        var root=Path.Combine(directory,"models-"+Guid.NewGuid().ToString("N"));
        var path=Path.Combine(root,"profile.json");
        var original=Profile.Japanese();original.Name="Switch profile";
        ProfileStore.Save(path,original);
        var host=new ControllerHost(path,new DeviceTrace.RecordingKeyboard());
        var w=new MainWindow(host);w.Show();
        try
        {
            var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
            long time=0;
            void Connect(PadModel model,uint id)
            {
                var d=new PadDevice(id,model,model.Title,"USB接続");
                host.ProcessSample(new(neutral,d.Name,"",++time,1,0,0,d,[d]),()=>default,time);
                w.Refresh();
                host.ProcessSample(new(neutral,d.Name,"",++time,1,0,0,d,[d]),()=>default,time);
                w.Refresh();w.UpdateLayout();
                Require(host.Model==model && w.ModelHeading.Text==model.Title && w.MonitorDiagram.Model==model &&
                    w.VisualEditor.Controller.Model==model && w.Hud.ButtonDiagram.Model==model && !host.Snapshot.Running,
                    "Model switch did not update every surface and pause input: "+model);
            }
            w.EngageBox.Text="0.83";
            w.LayoutTab.IsSelected=true;w.UpdateLayout();
            ClickPhysicalButton(w.VisualEditor,"Capture");
            w.VisualEditor.AssignmentPicker.SelectedItem=w.VisualEditor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id=="hud:toggle");
            w.DiagnosticTab.IsSelected=true;
            var one=PadModel.Identify(3,0x045e,0x02ea,false)!;
            var series=PadModel.Identify(3,0x045e,0x0b12,true)!;
            Require(one.Family==PadFamily.XboxOne && series.Family==PadFamily.XboxSeries && one.Key!=series.Key &&
                PadModel.Identify(5,0x054c,0x05c4,false)?.Family==PadFamily.DualShock4 &&
                PadModel.Identify(6,0x054c,0x0df2,false)?.Family==PadFamily.DualSenseEdge,"SDL model classification");
            foreach(var family in Enum.GetValues<PadFamily>().Where(f=>f!=PadFamily.SwitchPro))
            {
                var model=new PadModel(family);
                Connect(model,(uint)family+1);
                Require(w.MonitorDiagram.Regions.Keys.ToHashSet().SetEquals(model.Buttons),model.Title+" diagram hit map disagrees with its buttons");
                var region=w.VisualEditor.Controller.Regions["B"];
                var click=w.VisualEditor.Controller.Children.OfType<Button>().Single(b=>Equals(b.ToolTip,model.Label("B")));
                Require(Math.Abs(Canvas.GetLeft(region)-Canvas.GetLeft(click))<.01,"Artwork and hit target misaligned");
                click.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Require(w.VisualEditor.SelectedButtonName.Text==model.Label("B"),"Physical label mismatch");
                w.MonitorDiagram.ShowMonitorFrame(neutral with {Buttons=new HashSet<string>{"B"},LeftX=1});
                Require(w.MonitorDiagram.Regions["B"].Background!=null,"Live button did not light");
                Capture(w,Path.Combine(directory,family+".png"));
            }
            Connect(one,42);
            host.RenameProfile("One profile");host.UpdateHud(new HudSettings{Opacity=.72});
            w.EngageBox.Text="0.74";
            Connect(PadModel.Switch,71);
            Require(w.EngageBox.Text=="0.83" && w.SaveLayoutButton.IsEnabled &&
                w.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"} &&
                host.DisplayProfile.Name=="Switch profile" && !host.DisplayProfile.Buttons.ContainsKey("Capture") &&
                host.DisplayProfile.Hud.Opacity==.72,"Switch draft, saved profile or shared HUD did not return intact");
            Connect(one,72);
            Require(w.EngageBox.Text=="0.74" && !w.SaveLayoutButton.IsEnabled &&
                host.DisplayProfile.Name=="One profile","Xbox One draft or independent profile was lost");
            var restarted=new ControllerHost(path,new DeviceTrace.RecordingKeyboard());
            Require(restarted.Model==one && restarted.DisplayProfile.Name=="One profile" && restarted.DisplayProfile.Hud.Opacity==.72,
                "Last model and profile not restored on restart");
            PadDevice first=new(72,one,"Xbox One","USB接続"), second=new(73,series,"Xbox Series","専用レシーバー");
            PadDevice[] pair=[first,second];
            Require(SdlInput.ChooseDevice(pair,null,null)==null && SdlInput.ChooseDevice(pair,null,72)==first &&
                SdlInput.ChooseDevice([second],72,72)==second,"Ambiguous selection or unplug fallback");
            host.ProcessSample(new(neutral,first.Name,"",++time,2,0,0,first,pair),()=>default,time);
            w.ConnectionButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            w.ModelPicker.SelectedIndex=1;
            Require(w.ModelPicker.Items.Count==2 && host.RequestedDevice==second.Id &&
                SdlInput.ChooseDevice(pair,host.RequestedDevice,72)==second,"Multiple-device picker did not select the requested SDL instance");
            host.ToggleInput();
            var held=neutral with {Buttons=new HashSet<string>{"Plus","ZL"}};
            var arrival=host.ProcessSample(new(held,second.Name,"",++time,2,0,0,second,pair),()=>default,time);
            Require(!arrival.Running && arrival.Result?.PerformedActionId==null && !arrival.Sample!.Frame.Connected,
                "New device processed input under old profile");
            w.Refresh();
            var stillHeld=host.ProcessSample(new(held,second.Name,"",++time,2,0,0,second,pair),()=>default,time);
            Require(!stillHeld.Running && host.Model==series,"Held toggle re-enabled input after model switch");
            host.ProcessSample(new(neutral with {Connected=false},"未接続","",++time,0,Devices:[]),()=>default,time);
            w.Refresh();
            Require(host.Model==series && w.ModelPicker.Items.Count>=6,"Offline preview or last model missing");
            w.ModelPicker.SelectedIndex=0;
            Require(host.Model==PadModel.Switch && w.VisualEditor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"},
                "Offline preview failed to restore the Switch draft");
        }
        finally { w.Close(); }
    }

    private static void ClickPhysicalButton(AssignmentEditor editor, string id)
    {
        editor.UpdateLayout();
        var label = new BindingRow(id, "").Label;
        var targetName = id switch { "LS" => "左スティックの割り当て", "RS" => "右スティック単独入力", _ => label };
        var target = editor.Controller.Children.OfType<Button>().Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == targetName);
        var center = target.TranslatePoint(new Point(target.ActualWidth / 2, target.ActualHeight / 2), editor.Controller);
        var hit = editor.Controller.InputHitTest(center) as DependencyObject;
        while (hit != null && hit is not Button) hit = VisualTreeHelper.GetParent(hit);
        Require(hit == target && target.Focusable, $"Diagram button {id} is inaccessible");
        target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (id is "LS" or "RS")
        {
            var wheel = id == "LS" ? editor.LeftWheel : editor.Wheel;
            var press = wheel.Children.OfType<Button>().Single(b => Equals(b.Tag, Direction.Center));
            var centerText=((TextBlock)press.Content).Text;
            Require(centerText.Length>0 && System.Windows.Automation.AutomationProperties.GetName(press)==label+"　"+centerText
                && Equals(press.ToolTip,label+"　"+centerText), "Wrong stick press target or assignment description");
            press.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(editor.Overlay.IsVisible && editor.ActionPicker.IsKeyboardFocused && editor.ActionCaption.IsVisible &&
                Equals(editor.ActionCaption.Content, id+"押し込み"), "Stick press must use the inline picker");
            return;
        }
        Require(editor.SelectedButtonName.Text == label && editor.AssignmentPicker.IsEnabled, $"Diagram failed to select {id}");
    }
    private static async Task CheckFloatingDials(Profile profile,nint target,string directory)
    {
        var hud=new HudWindow();
        try
        {
            hud.ApplySettings(profile.Hud);hud.Show();hud.UpdateLayout();
            profile.Options=profile.Options with {GroupMode=GroupMode.Latched,OnReturnRightOnlyGroup=profile.Left[Direction.North]};
            var engine=profile.CreateEngine();
            var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
            void Step(InputFrame frame,string? label=null,string? cause=null,int age=0)
            {
                var result=engine.Step(frame);
                hud.Update(new(new(frame,"Pro Controller","",0),new(result,"入力中",null,0),"入力中","",true,"",
                    RecentActionLabel:label,RecentActionCause:cause,RecentActionAtMs:SdlInput.Now-age),profile);
                hud.UpdateLayout();
            }
            var dials=hud.FloatingDials;
            bool ShowsGroup(string id)
            {
                var group=profile.Groups.Single(g=>g.Id==id);
                return Enum.GetValues<Direction>().Zip(dials.FrontDial.Children.OfType<Border>()).All(pair=>
                {
                    var action=pair.First==Direction.Center ? group.CenterAction : group.Slots.GetValueOrDefault(pair.First);
                    return (pair.Second.ToolTip as string)==(action==null ? null : profile.Label(action).Replace(" (半角)","").Replace(" (全角)",""));
                });
            }
            Step(neutral);
            var anchor=dials.BackDial.PointToScreen(new Point());
            var size=hud.RenderSize;
            Require(dials.BackDial.IsVisible && !dials.Front.IsVisible && !hud.OrbitPanel.IsVisible,"Idle floating HUD chrome");
            Capture(hud,Path.Combine(directory,"floating-hud-idle.png"));
            Step(neutral,profile.Label("key:Enter"),"direct-button");
            Require(dials.ActionPlate.IsVisible && dials.DirectAction.Text=="Enter","Missing single-button Enter");
            Step(neutral,profile.Label("key:Backspace"),"hold-button");
            Require(dials.DirectAction.Text=="BS" && dials.BackDial.PointToScreen(new Point())==anchor,"Backspace label or left dial moved");
            foreach (var (fullLabel,expected) in new[]{
                (profile.Label("key:Backspace")+"（長押し）","BS長押"),(profile.Label("key:Shift")+"（保持）","Shift中"),
                (profile.Label("key:PageDown"),"PgDn"),(profile.Label("layer:toggle"),"英⇄かな"),
                (profile.Label("transform:combined"),"小゛゜"),(profile.Label("transform:combined")+" → ぱ","小濁→ぱ")})
            {
                Step(neutral,fullLabel,"direct-button");
                Require(dials.DirectAction.Text==expected && Equals(dials.ActionPlate.ToolTip,fullLabel),"HUD alias or full tooltip: "+fullLabel);
            }
            Capture(hud,Path.Combine(directory,"floating-hud-direct.png"));
            var measure=new TextBlock {FontFamily=dials.DirectAction.FontFamily,FontWeight=dials.DirectAction.FontWeight,FontSize=dials.DirectAction.FontSize};
            foreach (string label in Profile.Japanese().Actions.Values.Select(a=>a.Label).Append("キー Backspace（長押し）")
                .Append("キー Shift（保持）").Append("直前文字の小文字・濁点・半濁点 → ぱ").Distinct())
            {
                measure.Text=HudLabels.Short(label);
                measure.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
                Require(measure.DesiredSize.Width<=dials.DirectAction.ActualWidth,"HUD abbreviation does not fit at full size: "+label);
            }
            string custom=new string('長',40);
            Step(neutral,custom,"direct-button");
            Require(dials.DirectAction.FontSize==16 && dials.DirectAction.TextTrimming==TextTrimming.CharacterEllipsis
                && Equals(dials.ActionPlate.ToolTip,custom) && dials.BackDial.PointToScreen(new Point())==anchor,"Custom action feedback shrank or moved");
            Step(neutral,"Backspace","hold-button",700);
            Require(!dials.ActionPlate.IsVisible,"Expired single-button feedback");
            Step(neutral,"し","right-return");
            Require(!dials.ActionPlate.IsVisible,"Stick output displayed as a direct button");
            var gesture=neutral with {LeftX=1,LeftY=-1,RightX=-1};
            Step(gesture with {RightX=0});
            var centerCell=Enum.GetValues<Direction>().Zip(dials.FrontDial.Children.OfType<Border>()).Single(p=>p.First==Direction.Center).Second;
            var centerPosition=centerCell.PointToScreen(new Point());
            var initialScale=centerCell.TransformToAncestor(hud).Transform(new Point(10,0))-centerCell.TransformToAncestor(hud).Transform(new Point());
            await Task.Delay(340);
            Require(centerPosition==centerCell.PointToScreen(new Point()) && Math.Abs(initialScale.X-10)<.01
                && dials.FrontDial.Expansion==1,"Group center moved or scaled during expansion");
            var centerBrush=centerCell.Background;
            Require(centerCell.IsVisible && centerCell.BorderBrush!=null && centerBrush!=null && ((TextBlock)centerCell.Child).Text=="さ",
                "Group center not rendered on foreground dial");
            Step(gesture);
            Require(centerCell.Background==centerBrush && centerCell.PointToScreen(new Point())==centerPosition,
                "Center emphasis or position changed during candidate selection");
            var offset=OrbitDial.SlotOffset(Direction.NorthEast);
            Require(dials.Front.IsVisible && ShowsGroup(profile.Left[Direction.NorthEast])
                && dials.FrontDial.ActiveDirection==Direction.West && Math.Abs(dials.Offset.X-offset.X)<.01
                && Math.Abs(dials.Offset.Y-offset.Y)<.01 && Math.Abs(dials.Zoom.ScaleX-1)<.01
                && dials.BackDial.Opacity<dials.Front.Opacity,"Floating candidate dial or origin mismatch");
            var selectedImage=Path.Combine(directory,"floating-hud-selected.png");
            Capture(hud,selectedImage);
            using (var selectedStream=File.OpenRead(selectedImage))
            {
                var selectedBitmap=new FormatConvertedBitmap(BitmapFrame.Create(selectedStream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),PixelFormats.Bgra32,null,0);
                var origin=dials.FrontDial.TranslatePoint(new Point(86,86),hud);
                int Alpha(int dx,int dy)
                {
                    var rgba=new byte[4];
                    selectedBitmap.CopyPixels(new Int32Rect((int)origin.X+dx,(int)origin.Y+dy,1,1),rgba,4,0);
                    return rgba[3];
                }
                int solid=(int)Math.Round(255*hud.Opacity);
                Require(Alpha(-28,-10)>solid*.65 && Alpha(-28,-10)<solid*.9 && Math.Abs(Alpha(28,-10)-solid)<=1
                    && Math.Abs(Alpha(0,0)-solid)<=1 && Math.Abs(Alpha(-12,75)-solid)<=1,
                    "Reveal must affect only the overlapping face near the center, preserving the label and rim");
            }
            Step(neutral);Step(neutral with {Buttons=new HashSet<string>{"L"}});
            await Task.Delay(210);
            Require(dials.Front.IsVisible && ShowsGroup(profile.Layers.Single(b=>b.Button=="L").GroupId)
                && Math.Abs(dials.Offset.X)<.01 && Math.Abs(dials.Offset.Y)<.01,
                "Quick reopen lost button group");
            var buttonImage=Path.Combine(directory,"floating-hud-button-group.png");
            Capture(hud,buttonImage);
            using var image=File.OpenRead(buttonImage);
            var disc=new FormatConvertedBitmap(BitmapFrame.Create(image,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad),
                PixelFormats.Bgra32,null,0);
            var center=dials.Front.TranslatePoint(new Point(dials.Front.ActualWidth/2,dials.Front.ActualHeight/2),hud);
            var pixel=new byte[4];
            // Sample the face between the spokes, rings and labels.
            foreach (var offsetPoint in new[]{new Point(28,10),new Point(24,-73)})
            {
                disc.CopyPixels(new Int32Rect((int)(center.X+offsetPoint.X),(int)(center.Y+offsetPoint.Y),1,1),pixel,4,0);
                // The saved HUD opacity is applied when WPF composites the window.
                Require(Math.Abs(pixel[0]-0x2F)<=1 && Math.Abs(pixel[1]-0x31)<=1 && Math.Abs(pixel[2]-0x22)<=1
                    && Math.Abs(pixel[3]-Math.Round(255*hud.Opacity))<=1,"Floating dial lost the flat Orbit face or HUD opacity");
            }
            Step(neutral);await Task.Delay(220);
            Require(!dials.Front.IsVisible && dials.BackDial.Opacity==1,"Latched group kept the dial open at rest");
            Step(neutral with {Connected=false});Step(neutral);Step(neutral with {RightX=-1});
            Require(dials.Front.IsVisible && ShowsGroup(profile.Left[Direction.North]),
                "Standalone right stick did not show its candidates");
            Step(neutral with {Connected=false});
            Require(!dials.Front.IsVisible && anchor==dials.BackDial.PointToScreen(new Point()) && size==hud.RenderSize
                && Native.GetForegroundWindow()==target,"Floating HUD moved, retained stale input or stole focus");
        }
        finally {hud.Close();}
    }
    private static void CheckOrbit(HudWindow hud,Profile profile,string directory)
    {
        var engine=profile.CreateEngine();
        var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
        engine.Step(neutral);
        var frame=neutral with {LeftY=-1,RightX=-1};
        var result=engine.Step(frame);
        var state=new HostSnapshot(new(frame,"Pro Controller","",0),new(result,"入力中",null,0),"入力中","",true,"");
        var idle=state with {Sample=state.Sample! with {Frame=neutral},
            Result=new(profile.CreateEngine().Step(neutral),"入力中",null,0)};
        foreach (bool detailsOpen in new[]{false,true})
        {
            hud.DetailsToggle.IsChecked=detailsOpen;
            Point[] LayoutPoints()
            {
                hud.UpdateLayout();
                var points=new List<Point>
                {
                    hud.PointToScreen(new Point(hud.ActualWidth,hud.ActualHeight)),
                    hud.GroupDial.PointToScreen(new Point()), hud.CandidateDial.PointToScreen(new Point()),
                    hud.ConnectionDot.PointToScreen(new Point()), hud.LayerLabel.PointToScreen(new Point()),
                    hud.DetailsToggle.PointToScreen(new Point()), hud.StateLabel.PointToScreen(new Point()),
                    hud.ButtonFeedback.PointToScreen(new Point())
                };
                if (detailsOpen) points.Add(hud.ButtonDiagram.PointToScreen(new Point()));
                return points.ToArray();
            }
            hud.Update(idle,profile);
            var before=LayoutPoints();
            foreach (var snapshot in new[]{state, idle with {RecentActionLabel=new string('あ',80),RecentActionAtMs=SdlInput.Now,
                         VisibleButtons=Profile.PhysicalButtons.ToHashSet()},idle})
            {
                hud.Update(snapshot,profile);
                Require(before.SequenceEqual(LayoutPoints()),"Input feedback shifted the HUD or its controls");
                Require(hud.Reading.IsVisible==(snapshot!=idle),"Idle/active HUD feedback visibility");
            }
        }
        hud.DetailsToggle.IsChecked=false;
        hud.Update(state,profile);
        Require(hud.GroupDial.ActiveDirection==Direction.North && hud.CandidateDial.ActiveDirection==Direction.West
            && hud.Reading.IsVisible && hud.Reading.Text=="か行　←　き" && hud.LayerLabel.Text=="かな" && hud.ConnectionLabel.Text=="USB 接続中","Orbit kana candidate");
        Capture(hud,Path.Combine(directory,"hud-orbit.png"));
        var symbols=profile.Copy();
        var groupIndex=symbols.Groups.FindIndex(g=>g.Id==result.GroupId);
        var source=symbols.Groups[groupIndex];
        foreach (var (id,expected) in new[]{("symbol:!","!"),("symbol:！","！"),("symbol:space","スペース"),("symbol:fullwidth-space","スペース")})
        {
            symbols.Groups[groupIndex]=source with {CenterAction=id, Slots=new Dictionary<Direction,string>(source.Slots){[Direction.West]=id}};
            var symbolEngine=symbols.CreateEngine();
            symbolEngine.Step(neutral);
            var symbolResult=symbolEngine.Step(frame);
            hud.Update(state with {Result=new(symbolResult,"入力中",null,0)},symbols);
            var matches=hud.CandidateDial.Children.OfType<Border>().Count(cell=>
                cell.Child is TextBlock label && label.Text==expected && Equals(cell.ToolTip,expected));
            Require(matches>=2 && hud.Reading.Text=="か行　←　"+expected,"HUD candidate width annotation: "+id);
            hud.Update(idle with {RecentActionLabel=symbols.Label(id),RecentActionAtMs=SdlInput.Now},symbols);
            Require(hud.Reading.Text=="入力："+expected,"HUD recent action width annotation: "+id);
        }
        engine=profile.CreateEngine(InputLayer.Latin);
        engine.Step(neutral);
        var buttonFrame=neutral with {Buttons=new HashSet<string>{"L"}};
        var buttonState=state with {Sample=state.Sample! with {Frame=buttonFrame},Result=new(engine.Step(buttonFrame),"入力中",null,0,InputLayer:InputLayer.Latin),
            VisibleButtons=buttonFrame.Buttons,LastOutput="テスト送出結果"};
        hud.DetailsToggle.IsChecked=true; hud.Update(buttonState,profile); hud.UpdateLayout();
        var indicators=hud.ButtonDiagram.Children.OfType<Border>().ToDictionary(cell=>(string)cell.Tag);
        Require(hud.ButtonDiagram.IsVisible && indicators.Keys.ToHashSet().SetEquals(Profile.PhysicalButtons)
            && hud.ButtonFeedback.Text=="L" && indicators["L"].Background==OrbitDial.Signal
            && hud.GroupDial.ActiveDirection==null && hud.LayerLabel.Text=="英字" && hud.Reading.Text.StartsWith("L · "),"Orbit button group/details");
        hud.Update(buttonState with {RecentActionAtMs=SdlInput.Now,RecentActionCause="group-button-return",RecentActionLabel="a"},profile);
        Require(hud.CandidateDial.ActiveDirection==Direction.Center && hud.Reading.Text=="入力：a","Orbit center feedback");
        foreach (var held in Profile.PhysicalButtons.Select(id=>new[]{id}).Append(["L","ZR","Down","A"]))
        {
            var pressed=held.ToHashSet();
            var sample=neutral with {Buttons=pressed};
            hud.Update(buttonState with {Sample=state.Sample! with {Frame=sample},VisibleButtons=pressed,
                Result=new(engine.Step(sample),"入力中",null,0,InputLayer:InputLayer.Latin)},profile);
            Require(pressed.SetEquals(indicators.Where(pair=>pair.Value.Background==OrbitDial.Signal).Select(pair=>pair.Key)),
                "Incorrect pressed buttons on the controller diagram");
        }
        Capture(hud,Path.Combine(directory,"hud-controller-details.png"));
        hud.Update(state with {Sample=state.Sample! with {Frame=neutral},Result=new(profile.CreateEngine().Step(neutral),"入力中",null,0),
            VisibleButtons=Profile.PhysicalButtons.ToHashSet()},profile);
        Require(!hud.Reading.IsVisible && indicators.Values.All(cell=>cell.Background==null),"Idle HUD retained a reading or released button");
        hud.DetailsToggle.IsChecked=false;
        hud.Update(state with {Sample=new(neutral with {Connected=false},"","",0),Result=null,Running=false,State="切断"},profile);
        Require(hud.GroupDial.ActiveDirection==null && hud.CandidateDial.ActiveDirection==null && hud.ConnectionLabel.Text=="USB 未接続"
            && !hud.Reading.IsVisible && !hud.ButtonDiagram.IsVisible && hud.ButtonFeedback.Text=="" && hud.StateLabel.Text=="切断","Orbit disconnect left stale feedback");
    }
    private static void CheckRailDragging(MainWindow window, ControllerHost host)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var dpi = VisualTreeHelper.GetDpi(window);
        Require(GetCursorPos(out var original), "Cannot locate pointer for slider check");
        try
        {
            foreach (var slider in new[] { window.EngageSlider, window.ReleaseSlider, window.AngleSlider, window.HudOpacitySlider })
            {
                var track = (System.Windows.Controls.Primitives.Track)slider.Template.FindName("PART_Track", slider);
                void Pointer(double fraction, uint message, int buttons)
                {
                    var screen = slider.PointToScreen(new Point(slider.ActualWidth * fraction, slider.ActualHeight / 2));
                    Require(SetCursorPos((int)screen.X, (int)screen.Y), "Cannot position pointer for slider check");
                    var pt = window.PointFromScreen(screen);
                    int xy = ((int)Math.Round(pt.X * dpi.DpiScaleX) & 0xffff) | ((int)Math.Round(pt.Y * dpi.DpiScaleY) << 16);
                    SendWindowMessage(hwnd, message, buttons, xy);
                }
                bool isOpacity = slider == window.HudOpacitySlider;
                double before = slider.Value, range = slider.Maximum - slider.Minimum;
                void CheckThumbAtPointer(string stage)
                {
                    window.UpdateLayout();
                    Require(GetCursorPos(out var cursor), "Cannot read pointer after slider gesture");
                    var thumb = track.Thumb;
                    double center = thumb.PointToScreen(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2)).X;
                    double tickPixels = (track.ActualWidth - thumb.ActualWidth) * dpi.DpiScaleX * slider.TickFrequency / range;
                    double error = Math.Abs(center - cursor.X);
                    Require(error <= 1 + tickPixels / 2, $"{slider.Name}: {stage}, thumb {center:F1}, cursor {cursor}, error {error:F1}px");
                }
                Pointer(.18, 0x0200, 0);
                Pointer(.18, 0x0201, 1);
                Pointer(.18, 0x0202, 0);
                CheckThumbAtPointer("quick click");
                if (isOpacity) slider.Value = before;
                else window.CalibrationUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                window.UpdateLayout();
                Pointer(.78, 0x0200, 0);
                Pointer(.78, 0x0201, 1);
                // Input can arrive several times between WPF arrange passes, even at a stationary pointer.
                Pointer(.78, 0x0200, 1);
                CheckThumbAtPointer("press and stationary move");
                Require(slider.IsMouseCaptureWithin && slider.Value > slider.Minimum + .70 * range,
                    $"{slider.Name}: rail press value={slider.Value}, captured={Mouse.Captured}, hit={Mouse.DirectlyOver}, pointer={Mouse.GetPosition(slider)}, width={slider.ActualWidth}");
                Pointer(.34, 0x0200, 1);
                Pointer(.38, 0x0200, 1);
                Pointer(.34, 0x0200, 1);
                CheckThumbAtPointer("drag reversal before render");
                Require(Math.Abs((slider.Value - slider.Minimum) / range - .34) < .07, slider.Name + ": held drag");
                Pointer(-.08, 0x0200, 1);
                Require(slider.Value == slider.Minimum, slider.Name + ": outside rail");
                Pointer(.65, 0x0200, 1);
                if (isOpacity)
                    Require(Math.Abs(window.Hud.Opacity - slider.Value / 100) < .00001 && host.DisplayProfile.Hud.Opacity == before / 100,
                        "Opacity should preview during drag");
                Pointer(.65, 0x0202, 0);
                CheckThumbAtPointer("release before render");
                var released = slider.Value;
                Pointer(.18, 0x0200, 0);
                Require(!slider.IsMouseCaptureWithin && slider.Value == released && Math.Abs((released - slider.Minimum) / range - .65) < .07,
                    slider.Name + ": release did not end drag");
                if (isOpacity)
                {
                    Require(ProfileStore.Load(host.ProfilePath).Hud.Opacity == released / 100, "Released opacity not saved");
                    slider.Value = before;
                }
                else
                {
                    window.CalibrationUndo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(slider.Value == before && !window.CalibrationUndo.IsEnabled, slider.Name + ": gesture was not one undo");
                }
            }
        }
        finally
        {
            if (Mouse.Captured is RailSlider captured) captured.ReleaseMouseCapture();
            SetCursorPos(original.X, original.Y);
        }
    }

    private static void CheckTitleBar(string directory)
    {
        var host = new ControllerHost(Path.Combine(directory, "titlebar-test.json"));
        var window = new MainWindow(host);
        host.SetHudVisible(false);
        void Settle() => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        try
        {
            window.Topmost = true;
            window.Show(); window.Activate(); Settle();
            var root = (FrameworkElement)window.Content;
            void CheckScale()
            {
                window.UpdateLayout();
                var surface=window.DesignSurface;
                var box=new Rect(surface.TranslatePoint(new Point(),root),surface.TranslatePoint(new Point(640,423),root));
                double scale=Math.Min(root.ActualWidth/640,root.ActualHeight/423);
                Require(surface.RenderSize==new Size(640,423) && Math.Abs(box.Width-640*scale)<1
                    && Math.Abs(box.Height-423*scale)<1
                    && Math.Abs(box.Left*2+box.Width-root.ActualWidth)<1.5 && Math.Abs(box.Top*2+box.Height-root.ActualHeight)<1.5,
                    $"Unexpected proportional layout: viewport={root.RenderSize} content={box}");
            }
            CheckNativeSizing(window);
            double Left(FrameworkElement e) => e.TranslatePoint(new Point(), root).X;
            Point[] Anchors() => new FrameworkElement[] {window.BrandIcon, window.BrandName, window.DiagnosticTab, window.LayoutTab, window.DetailsTab,
                window.UsbStatus, window.InputToggleButton, window.MinimizeButton, window.MaximizeButton, window.CloseButton}
                .Select(e => e.TranslatePoint(new Point(), root)).ToArray();
            foreach (double width in new[] { 900d, window.MinWidth })
            {
                window.Width=width; window.Height=width*423/640; window.UpdateLayout(); Settle();
                CheckScale();
                var original=Anchors();
                var scale=Math.Min(root.ActualWidth/640,root.ActualHeight/423);
                var left=window.DesignSurface.TranslatePoint(new Point(),root).X;
                double[] expected = [16, 40, 146, 220, 298, 454, 480, 536, 570, 604];
                Require(window.BrandName.Text == "DualStickInput"
                    && original.Select(p => p.X).Zip(expected).All(pair => Math.Abs(pair.First-left-pair.Second*scale)<.01)
                    && Math.Abs(640*scale+left-Left(window.CloseButton)-(window.CloseButton.ActualWidth+8)*scale)<.01
                    && Left(window.DetailsTab)+window.DetailsTab.ActualWidth*scale<=Left(window.UsbStatus),
                    $"Unexpected title bar positions at width {root.ActualWidth}: {string.Join(", ", original.Select(p => p.X))}");
                foreach (double fraction in new[] { .05, .5, .95 })
                foreach (var tab in new[] { window.LayoutTab, window.DetailsTab, window.DiagnosticTab })
                {
                    ClickTitleTab(window, tab, fraction);
                    Require(original.SequenceEqual(Anchors()), "Switching pages moved the title bar");
                }
                if (width > window.MinWidth)
                {
                    void CheckPopupWidth(FrameworkElement element)
                    {
                        var start = element.PointToScreen(new Point());
                        var end = element.PointToScreen(new Point(element.ActualWidth, 0));
                        var expectedWidth = element.ActualWidth * scale * VisualTreeHelper.GetDpi(window).DpiScaleX;
                        Require(element.IsVisible && Math.Abs(end.X - start.X - expectedWidth) < 2,
                            $"Unexpected popup scale for {element.Name}: {end.X-start.X} vs {expectedWidth}");
                    }
                    window.LayoutTab.IsSelected = true;
                    Settle();
                    window.LayoutMenuButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Settle();
                    CheckPopupWidth(window.LoadPresetButton);
                    window.LayoutMenuButton.ContextMenu!.IsOpen = false;
                    ClickPhysicalButton(window.VisualEditor, "A");
                    var picker = window.VisualEditor.AssignmentPicker;
                    picker.IsDropDownOpen = true;
                    Settle();
                    CheckPopupWidth(AssignmentSearch.GetPanel(picker)!.Query);
                    picker.IsDropDownOpen = false;
                    window.DiagnosticTab.IsSelected = true;
                    Settle();
                }
                foreach (bool connected in new[] { true,false })
                {
                    var frame=new InputFrame(0,0,0,0,new HashSet<string>(),connected);
                    host.ProcessSample(new(frame,"Synthetic controller","",1),()=>default,1);
                    host.SetHudVisible(connected); host.ToggleInput(); window.Refresh(); window.UpdateLayout(); Settle();
                    Require(window.DetailsHudCheck.IsChecked==connected && Equals(window.InputToggleButton.DataContext,host.Snapshot.Running)
                        && Equals(window.UsbStatus.ToolTip,connected?"USB接続中":"USB未接続")
                        && Equals(window.InputToggleButton.ToolTip,host.Snapshot.Running?"入力はオン · クリックでオフ":"入力はオフ · クリックでオン")
                        && window.UsbGlyph.HasAnimatedProperties==(!connected && SystemParameters.ClientAreaAnimation)
                        && original.SequenceEqual(Anchors()), $"Title bar on connected={connected}: HUD={window.DetailsHudCheck.IsChecked}, input={window.InputToggleButton.DataContext}/{host.Snapshot.Running}, USB={window.UsbStatus.ToolTip}, animated={window.UsbGlyph.HasAnimatedProperties}/{SystemParameters.ClientAreaAnimation}, fixed={original.SequenceEqual(Anchors())}");
                    if (width == window.MinWidth)
                    {
                        CheckHeaderHover(window, window.UsbStatus);
                        CheckHeaderHover(window, window.InputToggleButton);
                    }
                }
            }
            for (int i = 0; i < 2; i++)
            {
                bool wasRunning = host.Snapshot.Running;
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(window.InputToggleButton);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke(); Settle();
                Require(host.Snapshot.Running != wasRunning && Equals(window.InputToggleButton.DataContext,host.Snapshot.Running),
                    "Activating the power icon did not toggle input");
                Capture(window,Path.Combine(directory,host.Snapshot.Running ? "input-power-on.png" : "input-power-off.png"));
            }
            Capture(window,Path.Combine(directory,"integrated-titlebar.png"));
            var maxCenter=window.MaximizeButton.PointToScreen(new Point(window.MaximizeButton.ActualWidth/2,window.MaximizeButton.ActualHeight/2));
            nint maxPoint=((int)maxCenter.X & 0xffff) | ((int)maxCenter.Y << 16);
            Require(SendWindowMessage(new WindowInteropHelper(window).Handle,0x84,0,maxPoint)==9,
                "Windows could not identify the maximize button for Snap Layouts");
            void Caption(Button button, WindowState state)
            {
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
                Require(window.WindowState==state,"Caption command failed: "+button.Name);
            }
            void ClickMaximize(WindowState expected)
            {
                var button = window.MaximizeButton;
                var center = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                var target = new System.Drawing.Point((int)Math.Round(center.X), (int)Math.Round(center.Y));
                var hwnd = new WindowInteropHelper(window).Handle;
                window.Activate();
                Settle();
                Require(GetCursorPos(out var previous), "Cannot read pointer for maximize test");
                try
                {
                    Require(SetCursorPos(target.X, target.Y), "Cannot position pointer for maximize test");
                    Settle();
                    var hitWindow = WindowFromPoint(target);
                    Require(Native.GetAncestor(hitWindow, 2) == hwnd,
                        $"Maximize test window {hwnd:X} is obscured at {target} by {hitWindow:X} (foreground {Native.GetForegroundWindow():X})");
                    MouseEvent(2, 0, 0, 0, 0);
                    MouseEvent(4, 0, 0, 0, 0);
                    var deadline = DateTime.UtcNow.AddSeconds(2);
                    do { Settle(); System.Threading.Thread.Sleep(10); }
                    while (window.WindowState != expected && DateTime.UtcNow < deadline);
                    Require(window.WindowState == expected, $"Pointer click failed to set window state to {expected}");
                }
                finally { SetCursorPos(previous.X, previous.Y); }
            }
            ClickMaximize(WindowState.Maximized);
            CheckScale();
            Capture(window,Path.Combine(directory,"maximized-proportional.png"));
            ClickMaximize(WindowState.Normal);
            CheckScale();
            Caption(window.MinimizeButton,WindowState.Minimized);
            SystemCommands.RestoreWindow(window); Settle();
            window.CloseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Settle();
            Require(!window.IsVisible && host.ExitRequested,"Caption close did not shut down");
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    private static void CheckNativeSizing(MainWindow window)
    {
        var dpi=VisualTreeHelper.GetDpi(window);
        double minWidth=640*dpi.DpiScaleX, minHeight=423*dpi.DpiScaleY;
        var hwnd=new WindowInteropHelper(window).Handle;
        var data=Marshal.AllocHGlobal(Marshal.SizeOf<Native.WindowRect>());
        try
        {
            foreach (int edge in Enumerable.Range(1,8))
            foreach (double factor in new[]{.75,1.4})
            {
                var before=new Native.WindowRect { Left=-200, Top=20, Right=-200+(int)(minWidth*factor), Bottom=20+(int)(minHeight*factor*.92) };
                Marshal.StructureToPtr(before,data,false);
                Require(SendWindowMessage(hwnd,0x0214,edge,data)==1,"Windows sizing message not handled");
                var after=Marshal.PtrToStructure<Native.WindowRect>(data);
                int width=after.Right-after.Left,height=after.Bottom-after.Top;
                Require(Math.Abs(width*minHeight/minWidth-height)<=1 && width>=Math.Round(minWidth) && height>=Math.Round(minHeight)
                    && (edge is 1 or 4 or 7 ? before.Right==after.Right : before.Left==after.Left)
                    && (edge is 3 or 4 or 5 ? before.Bottom==after.Bottom : before.Top==after.Top)
                    && (factor<1 ? width==Math.Round(minWidth) : edge is 1 or 2 ? width==before.Right-before.Left :
                        edge is 3 or 6 ? height==before.Bottom-before.Top : width>minWidth),
                    $"Invalid resize at edge {edge}: {width}×{height}");
            }
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void CheckHeaderHover(MainWindow window, FrameworkElement control)
    {
        bool opened = false;
        void OnOpening(object sender, ToolTipEventArgs e) => opened = true;
        var screen = control.PointToScreen(new Point(control.ActualWidth / 2, control.ActualHeight / 2));
        Require(GetCursorPos(out var previous), "Cannot locate the pointer");
        control.ToolTipOpening += OnOpening;
        try
        {
            Require(SetCursorPos((int)screen.X, (int)screen.Y), "Cannot hover " + control.Name);
            var deadline = DateTime.UtcNow.AddMilliseconds(ToolTipService.GetInitialShowDelay(control) + 1500);
            while (!opened && DateTime.UtcNow < deadline)
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                System.Threading.Thread.Sleep(15);
            }
            Require(opened && control.IsMouseOver, "Tooltip did not open on hover: " + control.Name);
        }
        finally
        {
            control.ToolTipOpening -= OnOpening;
            SetCursorPos(previous.X, previous.Y);
        }
    }

    private static void ClickTitleTab(MainWindow window, TabItem control, double fraction)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var point = new Point(control.ActualWidth * fraction, control.ActualHeight / 2);
        var screen = control.PointToScreen(point);
        static nint Pack(Point p) => ((int)Math.Round(p.X) & 0xffff) | ((int)Math.Round(p.Y) << 16);
        var hit = SendWindowMessage(hwnd, 0x84, 0, Pack(screen));
        Require(hit == 1, $"{control.Name} at {fraction:P0} returned native hit {hit}; expected HTCLIENT");
        Require(GetCursorPos(out var original), "Could not read cursor for title tab test");
        try
        {
            Require(SetCursorPos((int)Math.Round(screen.X), (int)Math.Round(screen.Y)), "Could not place cursor on tab");
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var client = PresentationSource.FromVisual(window)!.CompositionTarget.TransformToDevice.Transform(window.PointFromScreen(screen));
            var xy = Pack(client);
            SendWindowMessage(hwnd, 0x0200, 0, xy);
            SendWindowMessage(hwnd, 0x0201, 1, xy);
            SendWindowMessage(hwnd, 0x0202, 0, xy);
            window.UpdateLayout();
            Require(control.IsSelected, $"Click did not select {control.Name} at {fraction:P0}");
        }
        finally { SetCursorPos(original.X, original.Y); }
    }

    private static void RequireSettingsPowerOn(ControllerHost host,string operation)
    {
        var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
        var result=host.ProcessSample(new(neutral,"Synthetic controller","",1),()=>default,1);
        Require(result.Running,operation+" disabled controller input");
    }
    private static void CheckRelayDetails(string directory)
    {
        var path = Path.Combine(directory, "detail-settings.json");
        var original = Profile.Japanese();
        Require(original.Hud.DialsOnly, "New profile must use simple HUD");
        original.Hud.DialsOnly = false;
        original.Hud.Left = 50;
        original.Hud.Top = 70;
        ProfileStore.Save(path, original);
        var host = new ControllerHost(path);
        var w = new MainWindow(host);
        void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Point Position(UIElement element) { w.UpdateLayout(); return element.TranslatePoint(new Point(), w); }
        void CheckInactiveSave(Button button)
        {
            w.UpdateLayout();
            var glyph = (System.Windows.Shapes.Path)button.Content;
            Require(!button.IsEnabled && glyph.IsVisible && glyph.ActualWidth >= 16
                && glyph.Stroke is SolidColorBrush ink && ink.Color.R >= 120 && ink.Color.G >= 120 && ink.Color.B >= 120,
                button.Name + ": inactive save outline should remain legible on the dark panel");
        }
        try
        {
            w.Show();
            w.DetailsTab.IsSelected = true;
            w.UpdateLayout();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            w.EngageBox.Focus();
            w.LayoutTab.Focus();
            Require(w.LayoutTab.IsSelected,"Calibration focus check must leave the tab before returning");
            w.DetailsTab.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=Mouse.MouseDownEvent});
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(w.DetailsTab.IsSelected && Keyboard.FocusedElement is not TextBox, "Clicking the calibration tab entered a numeric field");
            w.LayoutTab.Focus();
            w.DetailsTab.Focus();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(w.DetailsTab.IsSelected && Keyboard.FocusedElement is not TextBox, "Opening calibration focused a numeric field");
            Require(w.EngageBox.Focus() && w.EngageBox.IsKeyboardFocused, "Intentional numeric editing must still work");
            w.DetailsSurface.Focus();
            Require(w.WindowFormat.IsChecked == true && !w.CalibrationSave.IsEnabled, "Existing window preference or initial state lost");
            CheckInactiveSave(w.CalibrationSave);
            Capture(w, Path.Combine(directory, "relay-saved.png"));
            // The pointer-based checks must hit this private window even when another app is open.
            w.Topmost = true;
            w.Activate();
            w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            try { CheckRailDragging(w, host); }
            finally { w.Topmost = false; }
            var footer = Position(w.CalibrationReset);
            Require(footer.Y == Position(w.HudReset).Y, "Reset buttons are misaligned");
            w.EngageSlider.Value = .73;
            Require(w.CalibrationSave.IsEnabled && w.CalibrationUndo.IsEnabled && w.CalibrationStatus.Text.Contains("1件")
                && host.DisplayProfile.Options.EngageRadius == .55, "Calibration draft applied prematurely");
            Click(w.CalibrationReset);
            w.ReleaseBox.Text = "0.34";
            Click(w.CalibrationUndo);
            Require(w.EngageSlider.Value == .55 && w.ReleaseSlider.Value == .30, "Calibration undo failed");
            w.AngleBox.Text = "10";
            Capture(w, Path.Combine(directory, "relay-details.png"));
            Click(w.CalibrationReset);
            // A reset that lands on the saved settings disables undo/save per the chosen design.
            Require(!w.CalibrationSave.IsEnabled, "Reset kept draft dirty");
            w.EngageBox.Text = "0.2";
            host.ToggleInput();
            Click(w.CalibrationSave);
            Require(w.CalibrationStatus.Text.Contains("中央復帰半径") && host.DisplayProfile.Options.EngageRadius == .55,
                "Invalid thresholds were accepted");
            w.EngageBox.Text = "0.61";
            Click(w.CalibrationSave);
            RequireSettingsPowerOn(host,"Calibration save");
            Require(!w.CalibrationSave.IsEnabled && ProfileStore.Load(path).Options.EngageRadius == .61, "Threshold save failed");
            Require(footer == Position(w.CalibrationReset) && footer.Y == Position(w.HudReset).Y, "Feedback shifted footer");
            Click(w.OpenJson);
            Require(!w.JsonSave.IsEnabled && w.JsonPage.IsVisible, "JSON not opened with clean baseline");
            w.UpdateLayout();
            var backFace=(Border)w.CloseJson.Template.FindName("BackFace",w.CloseJson);
            Require(GetCursorPos(out var previousPointer),"Cannot read pointer for JSON back check");
            w.Topmost=true;
            try
            {
                w.Activate();
                w.CloseJson.Focus();
                void CheckBackHover(FrameworkElement target,bool over)
                {
                    var center=target.PointToScreen(new Point(target.ActualWidth/2,target.ActualHeight/2));
                    Require(SetCursorPos((int)center.X,(int)center.Y),"Cannot move pointer for JSON back check");
                    WaitForSheetMotion(w,()=>w.CloseJson.IsMouseOver==over);
                    Require(w.CloseJson.IsKeyboardFocused && backFace.BorderBrush is SolidColorBrush brush &&
                        (brush.Color.A!=0)==over,"JSON back outline must follow hover while the button has focus");
                }
                CheckBackHover(w.JsonProfileName,false);
                CheckBackHover(w.CloseJson,true);
                CheckBackHover(w.JsonProfileName,false);
                // Deliver Tab only to this smoke window, through the native WPF keyboard-navigation path.
                var handle = new WindowInteropHelper(w).Handle;
                Require(PostWindowMessage(handle, 0x0100, 9, 0x000F0001) &&
                    PostWindowMessage(handle, 0x0101, 9, unchecked((int)0xC00F0001)), "Cannot post Tab");
                var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(w.RenameProfile);
                WaitForSheetMotion(w, () => w.RenameProfile.IsKeyboardFocused && layer?.GetAdorners(w.RenameProfile)?.Length > 0);
                CheckMouseClick(w.RenameProfile);
                WaitForSheetMotion(w, () => w.ProfileNameBox.IsKeyboardFocused);
                CheckMouseClick(w.CancelProfileName);
                WaitForSheetMotion(w, () => w.RenameProfile.IsKeyboardFocused);
                w.UpdateLayout();
                Require(layer!.GetAdorners(w.RenameProfile) is not { Length: > 0 },
                    "Mouse cancellation retained the keyboard navigation cue on the pencil");
                void CheckMouseClick(Button button)
                {
                    var screen = button.PointToScreen(new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    var point = new System.Drawing.Point((int)screen.X, (int)screen.Y);
                    w.UpdateLayout();
                    Require(SetCursorPos(point.X, point.Y), "Cannot position mouse on JSON control");
                    WaitForSheetMotion(w, () => button.IsMouseOver);
                    Require(WindowFromPoint(point) == handle && Native.GetForegroundWindow() == handle, "Private JSON control is obscured");
                    MouseEvent(2, 0, 0, 0, 0);
                    MouseEvent(4, 0, 0, 0, 0);
                }
                var pencilFace = (Border)w.RenameProfile.Template.FindName("Face", w.RenameProfile);
                Require(w.RenameProfile.IsKeyboardFocused && !w.RenameProfile.IsMouseOver &&
                    Equals(pencilFace.BorderBrush, w.RenameProfile.BorderBrush),
                    "Returning from profile rename left a selection outline on the pencil");
                foreach (var action in new[] { w.JsonExport, w.JsonImport, w.JsonEdit })
                {
                    action.Focus();
                    var face = (Border)action.Template.FindName("ActionFace", action);
                    Require(action.IsKeyboardFocused && !action.IsMouseOver && face.Background is SolidColorBrush fill &&
                        fill.Color.A == 0, "Returning focus must not leave the JSON action highlighted");
                }
                w.CloseJson.Focus();
            }
            finally { SetCursorPos(previousPointer.X,previousPointer.Y); w.Topmost=false; }
            Require(!w.JsonBox.IsVisible && w.JsonExport.IsVisible && w.JsonImport.IsVisible,"JSON file actions should open with the editor folded");
            var exportPosition = Position(w.JsonExport);
            foreach (var button in new[] { w.RenameProfile, w.JsonExport, w.JsonImport, w.JsonEdit })
            {
                var point = button.TranslatePoint(new Point(button.ActualWidth / 2, 2), w);
                var hit = w.InputHitTest(point) as DependencyObject;
                Require(hit != null && (hit == button || button.IsAncestorOf(hit)), "Moved JSON control must receive clicks at its visible top edge");
            }
            Require(Position(w.JsonProfileName).X<exportPosition.X && exportPosition.X==Position(w.JsonImport).X &&
                exportPosition.Y<Position(w.JsonImport).Y && Position(w.JsonImport).Y<Position(w.JsonEdit).Y &&
                w.ProfileFileLabel.Text == $"{new DirectoryInfo(directory).Name}/{Path.GetFileName(path)}" &&
                Equals(w.PathText.ToolTip,Path.GetFullPath(path)), "JSON overview must show the profile beside three ordered actions");
            Capture(w,Path.Combine(directory,"json-files.png"));
            var expectedAfterRename=host.GetProfile();
            expectedAfterRename.Name="日本語入力配列試験用ひらがな版";
            var pathPosition=Position(w.PathText);
            var originalPencilPosition=Position(w.RenameProfile);
            Click(w.RenameProfile);
            Require(w.ProfileNameBox.IsKeyboardFocused && w.ProfileNameBox.SelectedText==host.DisplayProfile.Name &&
                Position(w.PathText)==pathPosition && Position(w.JsonExport)==exportPosition,"Rename moved the overview or failed to select the current name");
            w.ProfileNameBox.Text=" ";
            Click(w.SaveProfileName);
            Require(w.ProfileNameEditor.IsVisible && w.JsonStatus.Text.Contains("入力してください"),"Empty profile name was accepted");
            w.ProfileNameBox.Text=expectedAfterRename.Name;
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) Click(w.SaveProfileName);
            Require(w.ProfileNameEditor.IsVisible && w.JsonStatus.Text.Contains("保存できません") && host.DisplayProfile.Name!=expectedAfterRename.Name,
                "A failed rename was applied or discarded the draft");
            Click(w.CancelProfileName);
            Require(!w.ProfileNameEditor.IsVisible && w.RenameProfile.IsKeyboardFocused,"Cancelling rename lost focus");
            Click(w.RenameProfile);
            w.ProfileNameBox.Text=expectedAfterRename.Name;
            Click(w.SaveProfileName);
            Require(!w.ProfileNameEditor.IsVisible && w.JsonProfileName.Text==expectedAfterRename.Name &&
                host.DisplayProfile.ToJson()==expectedAfterRename.ToJson() && Profile.FromJson(w.JsonBox.Text).Name==expectedAfterRename.Name &&
                new ControllerHost(path).DisplayProfile.Name==expectedAfterRename.Name && !w.SaveLayoutButton.IsEnabled &&
                Position(w.PathText)==pathPosition,"Rename did not persist independently of layout and JSON edits");
            void CheckNameFits()
            {
                w.UpdateLayout();
                var right = w.JsonProfileName.TranslatePoint(new Point(w.JsonProfileName.ActualWidth, 0), w);
                var pencil = Position(w.RenameProfile);
                Require(Math.Abs(pencil.X - right.X - 4) < .01 && pencil.Y == originalPencilPosition.Y &&
                    Position(w.PathText)==pathPosition && Position(w.JsonExport)==exportPosition,
                    "Pencil did not follow the name or moved the overview");
            }
            CheckNameFits();
            Click(w.RenameProfile);
            w.ProfileNameBox.Text="日本語入力配列設定";
            Click(w.SaveProfileName);
            CheckNameFits();
            Require(w.JsonProfileName.ActualWidth >= 179.9 && w.JsonProfileName.FontSize == 20 &&
                Position(w.RenameProfile).X > originalPencilPosition.X, "Nine kanji must fit at full size");
            Capture(w,Path.Combine(directory,"json-nine-kanji.png"));
            const string fifteenCharacters = "日本語入力配列名ひらがな版👩🏽‍💻か\u3099";
            var fullName = fifteenCharacters + "改";
            Click(w.RenameProfile);
            w.ProfileNameBox.Text=fullName;
            Click(w.SaveProfileName);
            Require(w.JsonProfileName.Text==fifteenCharacters+"…" && Equals(w.JsonProfileName.ToolTip,fullName) &&
                ProfileStore.Load(path).Name==fullName && Profile.FromJson(w.JsonBox.Text).Name==fullName,
                "Long profile name lost characters in the preview or the stored profile");
            CheckNameFits();
            Capture(w,Path.Combine(directory,"json-long-name.png"));
            Click(w.RenameProfile);
            Require(w.ProfileNameBox.SelectedText==fullName,"Rename must offer the full profile name");
            Click(w.CancelProfileName);
            Click(w.JsonEdit);
            w.UpdateLayout();
            var bottom = w.JsonSave.TranslatePoint(new Point(0,w.JsonSave.ActualHeight),w.DesignSurface).Y;
            Require(w.JsonBox.IsVisible && w.JsonBox.ActualHeight>180 && bottom<=423 && !w.JsonOverview.IsVisible && w.JsonEditorClose.IsVisible,
                "JSON editor or fixed actions do not fit the main window");
            CheckInactiveSave(w.JsonSave);
            w.JsonBox.AppendText(" ");
            Require(w.JsonSave.IsEnabled && w.JsonUndo.IsEnabled, "JSON change or undo not detected");
            Click(w.JsonUndo);
            Require(!w.JsonSave.IsEnabled, "JSON undo did not restore the baseline");
            w.JsonBox.AppendText(" ");
            var draft = w.JsonBox.Text;
            Click(w.CloseJson);
            w.DetailsHudCheck.IsChecked = false;
            w.DetailsHudCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!host.Snapshot.HudVisible && !w.Hud.IsVisible, "HUD visibility not shared");
            w.SimpleFormat.IsChecked = true;
            w.HudOpacitySlider.Value = 56;
            Require(ProfileStore.Load(path).Hud is { DialsOnly: true, Opacity: .56, Left: 50, Top: 70 }, "Immediate settings did not persist");
            Click(w.HudReset);
            Require(host.Snapshot.HudVisible && w.DetailsHudCheck.IsChecked == true && w.Hud.IsVisible && ProfileStore.Load(path).Hud is { DialsOnly: true, Opacity: .92, Left: 50, Top: 70 },
                "HUD reset did not restore visibility and display defaults");
            Click(w.OpenJson);
            Require(w.JsonBox.Text == draft, "Updating HUD discarded JSON edits");
            Click(w.JsonEdit);
            var exported=Path.Combine(directory,"exported-profile.json");
            File.WriteAllText(exported+".tmp","existing file");
            w.ExportJson(exported);
            var active=host.GetProfile().ToJson();
            Require(File.ReadAllText(exported)==active && w.JsonBox.Text==draft && w.JsonSave.IsEnabled &&
                File.ReadAllText(exported+".tmp")=="existing file","Export changed the draft or wrote something other than the applied settings");
            var incoming=host.GetProfile();
            incoming.Name="取り込みテスト";
            incoming.Hud.Opacity=.69;
            incoming.Options=incoming.Options with {EngageRadius=.67};
            incoming.Actions["custom:json"]=new("JSONテスト",[],ActionKind.Text,"☆");
            incoming.LatinButtons["X"]="custom:json";
            var importFile=Path.Combine(directory,"incoming-profile.json");
            File.WriteAllText(importFile,"{ broken");
            w.ImportJson(importFile);
            Require(w.JsonStatus.Text.StartsWith("取り込めません") && w.JsonBox.Text==draft && host.DisplayProfile.ToJson()==active &&
                ProfileStore.Load(path).ToJson()==active,"Invalid import changed the active profile or editor");
            ProfileStore.Save(importFile,incoming);
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) w.ImportJson(importFile);
            RequireSettingsPowerOn(host,"Failed JSON import");
            Require(w.JsonStatus.Text.StartsWith("取り込めません") && host.DisplayProfile.ToJson()==active && w.JsonBox.Text==draft,
                "Failed import persistence replaced the running profile");
            Click(w.JsonEditorClose);
            Require(w.JsonEdit.IsKeyboardFocused && w.JsonBox.Text==draft && exportPosition==Position(w.JsonExport),"Closing the editor lost the draft or shifted the overview");
            w.ImportJson(importFile);
            Require(!w.JsonBox.IsVisible && w.JsonProfileName.Text==incoming.Name && !w.JsonSave.IsEnabled &&
                host.DisplayProfile.ToJson()==incoming.ToJson() && ProfileStore.Load(path).ToJson()==incoming.ToJson() &&
                w.EngageSlider.Value==.67 && w.Hud.Opacity==.69 && Profile.FromJson(w.JsonBox.Text).ToJson()==incoming.ToJson(),
                "File import was not applied and saved across all settings");
            RequireSettingsPowerOn(host,"JSON import");
            Click(w.JsonEdit);
            Capture(w,Path.Combine(directory,"json-editor.png"));
            var saved = host.GetProfile();
            saved.Hud.Opacity = .78;
            w.JsonBox.Text = saved.ToJson();
            Click(w.JsonSave);
            RequireSettingsPowerOn(host,"JSON editor save");
            Require(!w.JsonSave.IsEnabled && Math.Abs(w.Hud.Opacity - .78) < .001 && ProfileStore.Load(path).Hud.Opacity == .78,
                "JSON save did not update the HUD and clear the draft");
        }
        finally { w.Close(); }
    }

    private static void CheckInputMonitor(string directory)
    {
        var path = Path.Combine(directory, "monitor-profile.json");
        var profile = Profile.Japanese();
        string longLabel=string.Concat(Enumerable.Repeat("長いカスタム割当名",6));
        profile.Actions["custom:guide"]=new(longLabel,[],ActionKind.Text,"☆");
        profile.Buttons["Capture"]="custom:guide";
        ProfileStore.Save(path, profile);
        var host = new ControllerHost(path,new DeviceTrace.RecordingKeyboard());
        var window = new MainWindow(host);
        var neutral = new InputFrame(0,0,0,0,new HashSet<string>());
        var selection = neutral with { LeftX=.71, LeftY=-.72, RightX=-.91 };
        long time=0;
        HostSnapshot Step(InputFrame input)
        {
            ++time;
            return host.ProcessSample(new(input,"Pro Controller / USB","Pro Controller VID:057E PID:2009",time,1,0,.85),
                ()=>new FocusToken(11,22,0),time);
        }
        void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        void WaitForOpen(Button opener)
        {
            if (!SheetZoom.IsEnabled(window.MonitorSheet)) return;
            var zoom=(ScaleTransform)window.MonitorSheet.RenderTransform;
            var pivot=window.MonitorSheet.TranslatePoint(new Point(zoom.CenterX,zoom.CenterY),window);
            Require((pivot-SheetZoom.CenterOf(opener,window)).Length<1, $"Incorrect zoom anchor for {opener.Name}");
            WaitForSheetMotion(window,()=>zoom.ScaleX==1);
        }
        void CheckReturn(Button opener,Action close)
        {
            var back = window.MonitorClose.TranslatePoint(new Point(), window.MonitorSheet);
            var heading = window.MonitorHeading.TranslatePoint(new Point(), window.MonitorSheet);
            var hitPoint = window.MonitorClose.TranslatePoint(new Point(2,16),window);
            var hit = window.InputHitTest(hitPoint) as DependencyObject;
            Require(Math.Abs(back.X-13)<.1 && Math.Abs(heading.X-41)<.1 &&
                hit!=null && (hit==window.MonitorClose || window.MonitorClose.IsAncestorOf(hit)),
                $"Incorrect monitor header placement or back hit area for {opener.Name}");
            var opening=window.MonitorSheet.RenderTransform as ScaleTransform;
            close();
            if (opening!=null)
            {
                var closing=(ScaleTransform)window.MonitorSheet.RenderTransform;
                Require(!ReferenceEquals(opening,closing) && closing.CenterX==opening.CenterX && closing.CenterY==opening.CenterY,
                    $"Unexpected return anchor for {opener.Name}");
                Click(window.MonitorClose);
                Require(ReferenceEquals(closing,window.MonitorSheet.RenderTransform),"Repeated close restarted the animation");
                WaitForSheetMotion(window,()=>closing.ScaleX is >.2 and <.95);
                Capture(window,Path.Combine(directory,"return-"+opener.Name+".png"));
            }
            WaitForSheetMotion(window,()=>!window.MonitorOverlay.IsVisible);
            Require(window.MonitorPage.IsEnabled && opener.IsKeyboardFocused,$"Focus did not return to {opener.Name}");
        }
        Point[] Positions()
        {
            window.UpdateLayout();
            return new FrameworkElement[]{window.MonitorDiagram,window.MonitorGroup,window.MonitorCandidate,window.OutputText,
                window.GuideButton,window.BehaviorButton,window.ConnectionButton}.Select(el=>el.PointToScreen(new Point())).ToArray();
        }
        try
        {
            window.Show(); window.DiagnosticTab.IsSelected = true;
            var anchors = Positions();
            host.ToggleInput();Step(neutral);
            var selected=Step(selection);
            window.Refresh();
            var left=(TranslateTransform)window.MonitorDiagram.LeftStickRing.RenderTransform;
            var right=(TranslateTransform)window.MonitorDiagram.RightStickRing.RenderTransform;
            Require(window.MonitorGroup.Text=="さ行" && window.MonitorCandidate.Text=="し" && left.X>0 && left.Y<0 && right.X<0
                && window.MonitorLeft.Text.Contains("0.710") && anchors.SequenceEqual(Positions()), "Monitor did not render the selected kana and stick positions");
            Capture(window,Path.Combine(directory,"input-monitor.png"));
            Step(selection with {RightX=0});window.Refresh();
            Require(window.OutputText.Text=="し" && window.OutputCount.Text=="1件" && window.OutputText.ToolTip.ToString()!.Contains("し を送出") && anchors.SequenceEqual(Positions()),
                "Returned stick did not show the completed action and OS send count at a fixed position");
            var pressed = new HashSet<string>{"A","ZL","Down","RS"};
            var held = selected with {Sample=selected.Sample! with {Frame=neutral with {Buttons=pressed}},
                Result=null,Running=false,LastOutput=new string('あ',160)};
            window.RefreshMonitor(held,profile);
            Require(window.OutputText.ToolTip.ToString()!.Contains(held.LastOutput) && window.OutputCount.IsVisible
                && window.OutputCount.TranslatePoint(new Point(),window).X >= window.OutputText.TranslatePoint(new Point(window.OutputText.ActualWidth,0),window).X,
                "Long output hid the count or the full message");
            window.RefreshMonitor(held with {LastOutput="キー Backspace（長押し） を送出"},profile);
            Require(window.OutputText.Text=="BS長押", "Held Backspace was not abbreviated");
            var lights=window.MonitorDiagram.Children.OfType<Border>().Where(b=>b.Background==OrbitDial.Signal).Select(b=>(string)b.Tag);
            Require(pressed.SetEquals(lights) && left.X==0 && right.X==0 && window.MonitorCandidate.Text=="—"
                && anchors.SequenceEqual(Positions()), "Raw presses while disabled or long output changed monitor layout");
            window.RefreshMonitor(held with {Sample=held.Sample! with {Frame=neutral with {Connected=false}}},profile);
            Require(!lights.Any() && window.MonitorLeft.Text=="—" && window.ButtonsText.Text=="—" && window.MonitorConnection.Text=="USB未接続"
                && anchors.SequenceEqual(Positions()), "Disconnect retained raw readings or moved monitor controls");
            Click(window.ConnectionButton); window.UpdateLayout(); window.RefreshMonitor(selected,profile);
            WaitForOpen(window.ConnectionButton);
            Require(window.MonitorDetails.IsVisible && window.TriggerValues.Text.Contains("0.85") && window.DetectedDevices.Text=="1台"
                && window.DeviceDetails.Text.Contains("057E"), $"Connection details missing: visible={window.MonitorDetails.IsVisible}, triggers={window.TriggerValues.Text}, devices={window.DetectedDevices.Text}, scan={window.DeviceDetails.Text}");
            CheckReturn(window.ConnectionButton,()=>Click(window.MonitorClose));
            Click(window.GuideButton); window.UpdateLayout();
            WaitForOpen(window.GuideButton);
            var list=window.MonitorBindings;
            var custom=list.Items.Cast<BindingRow>().Single(binding=>binding.Value==longLabel);
            var row=(ContentPresenter)list.ItemContainerGenerator.ContainerFromItem(custom);
            var border=(Border)VisualTreeHelper.GetChild(row,0);
            var actionName=(TextBlock)((DockPanel)border.Child).Children[1];
            Require(actionName.Foreground is SolidColorBrush ink && ink.Color==Color.FromRgb(0xEA,0xF1,0xEA)
                && actionName.ActualHeight>actionName.FontSize*2 && actionName.ActualWidth<list.ActualWidth,
                "Long guide action name did not wrap with the light foreground inside the item template");
            var scroll=window.MonitorScroll;
            var scrollbar=(System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar",scroll);
            var track=(System.Windows.Controls.Primitives.Track)scrollbar.Template.FindName("PART_Track",scrollbar);
            Require(scroll.ScrollableHeight>0 && track.Thumb.Template.FindName("Grip",track.Thumb) is Border {Width:5}
                && track.Thumb.ActualWidth>=16, "Guide needs a slim thumb with a full-width drag target");
            Capture(window,Path.Combine(directory,"input-monitor-bindings.png"));
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120)
                {RoutedEvent=Mouse.MouseWheelEvent});
            window.UpdateLayout();
            Require(scroll.VerticalOffset>0, "Guide did not respond to scrolling");
            double beforePage=scroll.VerticalOffset;
            ((RoutedCommand)track.IncreaseRepeatButton.Command).Execute(null,track.IncreaseRepeatButton);
            window.UpdateLayout();
            Require(scroll.VerticalOffset>beforePage,"Scrollbar track did not page down");
            scroll.ScrollToEnd();window.UpdateLayout();
            var last=(ContentPresenter)list.ItemContainerGenerator.ContainerFromIndex(list.Items.Count-1);
            double bottom=last.TranslatePoint(new Point(0,last.ActualHeight),scroll).Y;
            Require(bottom<=scroll.ViewportHeight+1 && bottom>0 && scroll.VerticalOffset==scroll.ScrollableHeight,
                "Last assignment is outside the scroll viewport");
            window.RefreshMonitor(selected with {Result=selected.Result! with {InputLayer=InputLayer.Latin}},profile);
            Require(window.MonitorGuide.IsVisible && window.MonitorHeading.Text.Contains("英字")
                && window.MonitorBindings.Items.Cast<BindingRow>().Any(row=>row.Name=="Plus" && row.Value.Contains("有効")),
                "Guide did not follow the live layer or show the common controls");
            CheckReturn(window.GuideButton,()=>window.MonitorClose.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(window),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent}));
            window.Width=window.MinWidth; window.Height=window.MinHeight;
            Click(window.BehaviorButton); window.UpdateLayout();
            WaitForOpen(window.BehaviorButton);
            Require(!window.BehaviorApply.IsEnabled && !window.MonitorPage.IsEnabled && window.BehaviorApply.IsVisible,"Behavior sheet initial state");
            window.BehaviorLayerCombo.SelectedIndex=1;
            window.GroupButtonCenterCheck.IsChecked=!profile.LatinControls.OnReturnGroupButtonCenter;
            window.Refresh();
            Require(window.BehaviorApply.IsEnabled,"Edited layer settings should be applicable");
            window.UpdateLayout();
            var applyPosition=window.BehaviorApply.PointToScreen(new Point());
            Capture(window,Path.Combine(directory,"input-monitor-settings.png"));
            using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
                Click(window.BehaviorApply);
            window.UpdateLayout();
            Require(window.MonitorBehavior.IsVisible && window.BehaviorError.Text.Contains("適用できません") && applyPosition==window.BehaviorApply.PointToScreen(new Point())
                && window.BehaviorApply.IsEnabled, "Failed apply lost the editable sheet");
            CheckReturn(window.BehaviorButton,()=>Click(window.BehaviorApply));window.UpdateLayout();
            var saved=ProfileStore.Load(path);
            Require(!window.MonitorOverlay.IsVisible && window.MonitorPage.IsEnabled && window.BehaviorButton.IsKeyboardFocused
                && saved.LatinControls.OnReturnGroupButtonCenter!=profile.LatinControls.OnReturnGroupButtonCenter
                && saved.Options.OnReturnGroupButtonCenter==profile.Options.OnReturnGroupButtonCenter, "Layer settings or focus lost on apply");
            Click(window.BehaviorButton);
            window.GroupButtonCenterCheck.IsChecked=profile.LatinControls.OnReturnGroupButtonCenter;
            window.MonitorOverlay.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                { RoutedEvent=UIElement.MouseLeftButtonDownEvent });
            WaitForSheetMotion(window,()=>!window.MonitorOverlay.IsVisible);
            Require(window.BehaviorButton.IsKeyboardFocused && ProfileStore.Load(path).LatinControls.OnReturnGroupButtonCenter==
                saved.LatinControls.OnReturnGroupButtonCenter,"Closing from the backdrop applied unsaved behavior settings");
        }
        finally { window.Close(); }
    }

    private static void WaitForSheetMotion(Window window,Func<bool> ready)
    {
        var deadline = DateTime.UtcNow.AddSeconds(2);
        while (!ready() && DateTime.UtcNow < deadline)
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            System.Threading.Thread.Sleep(5);
        }
        Require(ready(), "Sheet transition did not reach the expected state");
    }

    private static void CheckAssignmentEditor(string directory)
    {
        var profile = Profile.Japanese();
        profile.Buttons["Capture"] = "hud:toggle";
        profile.Actions["custom:letter"] = new("独自の文字", [], ActionKind.Text, "☆");
        profile.Left.Remove(Direction.SouthEast);
        string originalGroup = profile.Left[Direction.North];
        profile.Layers.Insert(0, new("ZR", originalGroup));
        profile.LatinControls.OnReturnRightOnlyGroup=originalGroup;
        string path = Path.Combine(directory, "assignment-editor.json");
        ProfileStore.Save(path, profile);
        var host = new ControllerHost(path);
        host.SetHudVisible(false);
        var window = new MainWindow(host);
        var editor = window.VisualEditor;
        void WaitForMotion(Func<bool> ready) => WaitForSheetMotion(window,ready);
        void Click(Button b)
        {
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (b==editor.CloseSheet) WaitForMotion(()=>editor.Sheet.IsHitTestVisible);
        }
        void CheckReverseZoom(string screenshot,bool nested)
        {
            if (!SystemParameters.ClientAreaAnimation || SystemParameters.HighContrast) { Click(editor.CloseSheet); return; }
            var opening=(ScaleTransform)editor.Sheet.RenderTransform;
            WaitForMotion(()=>opening.ScaleX==1);
            editor.CloseSheet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var closing=(ScaleTransform)editor.Sheet.RenderTransform;
            Require(!ReferenceEquals(opening,closing) && opening.CenterX==closing.CenterX && opening.CenterY==closing.CenterY
                && !editor.Sheet.IsHitTestVisible && editor.Overlay.IsVisible,"Return did not start at the opening anchor");
            if (nested) Require(editor.PressParentPreview.IsVisible && editor.PressParentPreview.Source!=null,"Missing parent behind the shrinking group");
            editor.CloseSheet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(ReferenceEquals(editor.Sheet.RenderTransform,closing),"Repeated Back restarted the return");
            WaitForMotion(()=>closing.ScaleX is >.2 and <.95);
            Capture(window,Path.Combine(directory,screenshot));
            WaitForMotion(()=>editor.Sheet.IsHitTestVisible);
            Require(editor.Overlay.IsVisible==nested && editor.PressParentPreview.Source==null,"Return ended on the wrong level");
        }
        AssignmentSearch OpenSearch(ComboBox picker)
        {
            window.Activate();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            picker.Focus();
            picker.IsDropDownOpen = true;
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            var search = AssignmentSearch.GetPanel(picker)!;
            Require(search.IsVisible && search.Query.IsKeyboardFocused && search.Query.Text == ""
                && search.Results.Items.Count == picker.Items.Count,
                $"Assignment search failed to open: {picker.Name} open={picker.IsDropDownOpen} visible={search.IsVisible} focus={Keyboard.FocusedElement} query={search.Query.Text} results={search.Results.Items.Count}/{picker.Items.Count}");
            var item = search.Results.ItemContainerGenerator.ContainerFromItem(search.Results.SelectedItem);
            while (item != null && item is not ScrollViewer) item = VisualTreeHelper.GetParent(item);
            var scroll = (ScrollViewer)item!;
            var bar = (System.Windows.Controls.Primitives.ScrollBar)scroll.Template.FindName("PART_VerticalScrollBar", scroll);
            var track = (System.Windows.Controls.Primitives.Track)bar.Template.FindName("PART_Track", bar);
            Require(bar.IsVisible && track.Thumb.Template.FindName("Grip", track.Thumb) is Border { Width: 5 }
                && track.Thumb.ActualWidth >= 16 && track.Thumb.ActualHeight >= 28, "Assignment results should have a slim, grabbable scrollbar thumb");
            scroll.ScrollToTop();
            search.UpdateLayout();
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = Mouse.MouseWheelEvent });
            search.UpdateLayout();
            Require(scroll.VerticalOffset > 0 && picker.IsDropDownOpen, "Assignment results did not scroll");
            return search;
        }
        static void SearchKey(AssignmentSearch search, Key key)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(search), Environment.TickCount, key)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            search.Query.RaiseEvent(args);
        }
        static string DisplayedAssignment(ComboBox picker)
        {
            picker.UpdateLayout();
            var content = (ContentPresenter)picker.Template.FindName("SelectedContent", picker);
            return ((TextBlock)VisualTreeHelper.GetChild(content, 0)).Text;
        }
        void SelectLayoutCommand(MenuItem item)
        {
            var button = window.LayoutMenuButton;
            var menu = button.ContextMenu!;
            Click(button);
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(menu.IsOpen && item.IsVisible && menu.PointToScreen(new Point(0, menu.ActualHeight)).Y <= button.PointToScreen(new Point()).Y + 1,
                "Layout commands must open above the footer");
            var peer = new System.Windows.Automation.Peers.MenuItemAutomationPeer(item);
            ((System.Windows.Automation.Provider.IInvokeProvider)peer).Invoke();
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Require(!menu.IsOpen, "Layout command did not dismiss the menu");
        }
        void Pick(Canvas surface, string name) => Click(surface.Children.OfType<Button>().Single(b =>
            System.Windows.Automation.AutomationProperties.GetName(b).Split('　')[0] == name));
        try
        {
            window.Show(); window.LayoutTab.IsSelected = true; window.UpdateLayout();
            var initialSize = new Size(window.Width, window.Height);
            static Rect ScreenBounds(FrameworkElement diagram) => new(
                diagram.PointToScreen(new Point()), diagram.PointToScreen(new Point(diagram.ActualWidth, diagram.ActualHeight)));
            foreach (var size in new[] { new Size(window.MinWidth, window.MinHeight), new Size(900,550), new Size(800,760), initialSize })
            {
                window.Width = size.Width; window.Height = size.Height;
                window.DiagnosticTab.IsSelected = true; window.UpdateLayout();
                var monitorBounds = ScreenBounds(window.MonitorDiagram);
                window.LayoutTab.IsSelected = true; window.UpdateLayout();
                var editorBounds = ScreenBounds(editor.Controller);
                Require(monitorBounds.Width > 0 && monitorBounds == editorBounds,
                    $"Controller diagram moved across tabs at {size}: monitor={monitorBounds}, editor={editorBounds}");
            }
            foreach (var layerButton in new[]{editor.Kana,editor.Latin})
            {
                layerButton.Focus(); window.UpdateLayout();
                var surface=(Border)layerButton.Template.FindName("Surface",layerButton);
                var presenter=(ContentPresenter)surface.Child;
                Require(presenter.ActualHeight+surface.Padding.Top+surface.Padding.Bottom
                    +surface.BorderThickness.Top+surface.BorderThickness.Bottom <= surface.ActualHeight+1,
                    "Focused layer button clips its content: "+layerButton.Content);
            }
            Point FooterPosition() { window.UpdateLayout(); return window.SaveLayoutButton.PointToScreen(new Point()); }
            var footer = FooterPosition();
            var client = (FrameworkElement)window.Content;
            void CheckCompassGeometry()
            {
                window.UpdateLayout();
                // Measure the final layout independently of the sheet's opening animation.
                var origin=editor.Overlay.TranslatePoint((Point)VisualTreeHelper.GetOffset(editor.Sheet),client);
                Point At(FrameworkElement element, Point local) => origin + (Vector)element.TranslatePoint(local,editor.Sheet);
                var caption=At(editor.ActionCaption,new Point());
                var picker=At(editor.ActionPicker,new Point());
                var rs=At(editor.RightStickLabel,new Point());
                if (editor.Heading.Text=="右スティック単独入力")
                    Require(Math.Abs(rs.X-232)<1,"Standalone RS label should be shifted right by 201 DIP");
                if (editor.NamePanel.IsVisible)
                    Require(Math.Abs(At(editor.GroupNameBox,new Point()).Y-76)<1, "Group name field differs from the chosen vertical position");
                Require(client.RenderSize==new Size(640,423) && Math.Abs(caption.X-235)<1 && Math.Abs(picker.X-314)<1
                    && editor.ActionPicker.ActualWidth==295 && Math.Abs(picker.Y-306)<1,
                    $"Compass layout: window={client.RenderSize}, caption={caption}, field={picker} width={editor.ActionPicker.ActualWidth}");
                foreach (var wheel in new[]{editor.LeftWheel,editor.Wheel}.Where(e=>e.IsVisible))
                {
                    var rect=new Rect(At(wheel,new Point()),At(wheel,new Point(wheel.ActualWidth,wheel.ActualHeight)));
                    Require(Math.Abs(rect.Width-180)<.1 && Math.Abs(rect.Height-180)<.1 && Math.Abs(rect.Bottom-300)<1.5,
                        $"Compass size or position differs from preview: {rect}");
                }
            }
            var menuPosition = window.LayoutMenuButton.TranslatePoint(new Point(), client);
            var savePosition = window.SaveLayoutButton.TranslatePoint(new Point(), client);
            Capture(window, Path.Combine(directory, "assignment-controller.png"));
            Point[] AssignmentPositions() => new FrameworkElement[] {editor.Kana,editor.Latin,editor.Controller,editor.SelectedButtonName,editor.AssignmentPicker}
                .Select(element=>element.TranslatePoint(new Point(),client)).ToArray();
            var idlePositions=AssignmentPositions();
            var hintOpacity=editor.SelectedButtonName.Opacity;
            Require(editor.SelectedButtonName.Text=="図から選択" && hintOpacity<1,"Missing diagram selection hint");
            ClickPhysicalButton(editor,"A");
            window.UpdateLayout();
            Require(editor.SelectedButtonName.Text=="A" && editor.SelectedButtonName.Opacity==1 && idlePositions.SequenceEqual(AssignmentPositions()),"Selecting A did not replace the hint in place");
            Capture(window,Path.Combine(directory,"assignment-selected-a.png"));
            Click(editor.Back);
            window.UpdateLayout();
            Require(editor.SelectedButtonName.Text=="図から選択" && editor.SelectedButtonName.Opacity==hintOpacity && idlePositions.SequenceEqual(AssignmentPositions()),
                $"Clearing A: name='{editor.SelectedButtonName.Text}', before={string.Join(" / ",idlePositions)}, after={string.Join(" / ",AssignmentPositions())}");
            Require(Math.Abs(menuPosition.Y - savePosition.Y) < 1 && menuPosition.X is >= 20 and < 26
                && Math.Abs(client.ActualWidth - savePosition.X - window.SaveLayoutButton.ActualWidth - menuPosition.X) < 1
                && client.ActualHeight - savePosition.Y - window.SaveLayoutButton.ActualHeight is >= 8 and < 14 && !editor.Back.IsVisible,
                $"Expected one bottom-aligned action bar: menu={menuPosition} save={savePosition} client={client.RenderSize} clear={editor.Back.IsVisible}");
            Require(!window.LayoutUndo.IsEnabled && !window.SaveLayoutButton.IsEnabled && window.LayoutStatus.Text=="",
                "Clean layout should show inactive controls");
            Click(window.SaveLayoutButton);
            Require(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(profile.ToJson()),
                System.Text.Json.Nodes.JsonNode.Parse(ProfileStore.Load(path).ToJson())), "Opening and saving changed the profile");
            foreach (string id in Profile.PhysicalButtons)
            {
                ClickPhysicalButton(editor,id);
                if (id is not ("LS" or "RS")) continue;
                var originalChoice = (Choice)editor.ActionPicker.SelectedItem;
                CheckCompassGeometry();
                var wheel=id=="LS" ? editor.LeftWheel : editor.Wheel;
                Require(CenterText(wheel)==originalChoice.Label, "Initial press label differs from its binding");
                var search = OpenSearch(editor.ActionPicker);
                search.Query.Text="key:Space";
                SearchKey(search,Key.Enter);
                Require(editor.Overlay.IsVisible && Equals(editor.ActionPicker.SelectedValue,"key:Space")
                    && CenterText(wheel)==((Choice)editor.ActionPicker.SelectedItem).Label
                    && window.LayoutStatus.Text=="未保存 1件", "Inline press assignment or center label was not updated");
                Click(window.LayoutUndo);
                Require(editor.Overlay.IsVisible && Equals(editor.ActionPicker.SelectedItem,originalChoice) && CenterText(wheel)==originalChoice.Label,
                    "Undo lost the stick press or the current editor");
                Capture(window,Path.Combine(directory,"inline-press-"+id+".png"));
                Click(editor.CloseSheet);
            }
            Require(!window.SaveLayoutButton.IsEnabled, "Selecting diagram buttons edited the draft");
            ClickPhysicalButton(editor, "A");
            var currentAssignment = editor.AssignmentPicker.SelectedItem;
            var directSearch = OpenSearch(editor.AssignmentPicker);
            directSearch.Query.Text = "ｂＡＣＫ";
            Require(directSearch.Results.Items.Cast<Choice>().Any(c => c.Id == "key:Backspace"), "Partial full-width search missed Backspace");
            Capture(directSearch, Path.Combine(directory, "assignment-search.png"));
            directSearch.Query.Text = "グループ割当";
            Require(directSearch.Results.Items.Cast<Choice>().Single().Label == "グループ割当て", "Group binding missing from search");
            directSearch.Query.Text = "no-such-assignment";
            SearchKey(directSearch, Key.Enter);
            Require(!directSearch.Results.HasItems && editor.AssignmentPicker.IsDropDownOpen, "Empty search committed a choice");
            SearchKey(directSearch, Key.Escape);
            Require(!editor.AssignmentPicker.IsDropDownOpen && Equals(currentAssignment, editor.AssignmentPicker.SelectedItem)
                && !window.SaveLayoutButton.IsEnabled, "Searching or cancelling changed the draft");
            OpenSearch(editor.AssignmentPicker);
            directSearch.Query.Text = "中央の文字";
            directSearch.UpdateLayout();
            var searchRow = (ListBoxItem)directSearch.Results.ItemContainerGenerator.ContainerFromIndex(0);
            var rowCenter = searchRow.PointToScreen(new Point(searchRow.ActualWidth / 2, searchRow.ActualHeight / 2));
            var popup = (HwndSource)PresentationSource.FromVisual(searchRow);
            var clientPoint = popup.CompositionTarget.TransformToDevice.Transform(popup.RootVisual.PointFromScreen(rowCenter));
            nint coords = ((int)clientPoint.X & 0xffff) | ((int)clientPoint.Y << 16);
            Require(GetCursorPos(out var previous), "Cannot locate pointer for assignment search");
            try
            {
                SetCursorPos((int)rowCenter.X, (int)rowCenter.Y);
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                SendWindowMessage(popup.Handle, 0x0200, 0, coords);
                SendWindowMessage(popup.Handle, 0x0201, 1, coords);
                SendWindowMessage(popup.Handle, 0x0202, 0, coords);
            }
            finally { SetCursorPos(previous.X, previous.Y); }
            Require(!editor.AssignmentPicker.IsDropDownOpen && editor.AssignmentPicker.SelectedItem is Choice { Id: "role:Center" },
                "Clicking a search result did not apply its assignment");
            Require(window.LayoutStatus.Text=="未保存 1件" && window.LayoutUndo.IsEnabled, "Invalid intermediate binding missing from history");
            Capture(window, Path.Combine(directory, "assignment-footer-edited.png"));
            SelectLayoutCommand(window.LoadPresetButton);
            Click(window.LayoutUndo);
            ClickPhysicalButton(editor, "A");
            Require(editor.AssignmentPicker.SelectedItem is Choice {Id:"role:Center"} && window.LayoutStatus.Text=="未保存 1件",
                "Preset undo did not restore the previous unvalidated draft");
            Click(editor.Latin);
            ClickPhysicalButton(editor, "A");
            editor.AssignmentPicker.SelectedItem=editor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id=="key:Space");
            Require(window.LayoutStatus.Text=="未保存 2件" && FooterPosition()==footer,"Cross-layer footer count or position changed");
            Click(window.LayoutUndo); Click(window.LayoutUndo);
            Require(editor.AssignmentPicker.SelectedItem is Choice {Id:"key:Enter"} && !window.SaveLayoutButton.IsEnabled,
                "Undo across layers did not restore both drafts");
            host.ToggleInput();
            SelectLayoutCommand(window.LoadPresetButton);
            RequireSettingsPowerOn(host,"Preset draft");
            SelectLayoutCommand(window.RevertLayoutButton);
            RequireSettingsPowerOn(host,"Revert all edits");
            window.Refresh();
            void CheckNotice(TabItem tab,TextBlock notice,Button neighbor)
            {
                tab.IsSelected=true;
                window.UpdateLayout();
                var top=notice.TranslatePoint(new Point(),neighbor);
                Require(notice.IsVisible && notice.Text=="未適用の変更を取り消しました。" && notice.ActualWidth>100
                    && notice.TextAlignment==TextAlignment.Center
                    && Math.Abs(notice.TranslatePoint(new Point(notice.ActualWidth/2,0),window).X-window.ActualWidth/2)<4
                    && top.Y>=-1 && top.Y+notice.ActualHeight<=neighbor.ActualHeight+1
                    && Equals(notice.ToolTip,notice.Text),"Missing or misplaced footer notice: "+tab.Header);
            }
            CheckNotice(window.DiagnosticTab,window.MonitorNotice,window.GuideButton);
            CheckNotice(window.DetailsTab,window.DetailsNotice,window.OpenJson);
            CheckNotice(window.LayoutTab,window.ErrorText,window.SaveLayoutButton);
            Require(FooterPosition()==footer,"Footer notice moved the save action");
            Capture(window,Path.Combine(directory,"layout-footer-notice.png"));
            var noticeWatch = System.Diagnostics.Stopwatch.StartNew();
            bool sawFade = false;
            while (window.ErrorText.Text.Length > 0 && noticeWatch.Elapsed.TotalSeconds < 5)
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.Refresh();
                sawFade |= window.ErrorText.Opacity is > 0 and < 1;
                System.Threading.Thread.Sleep(15);
            }
            Require(window.ErrorText.Text.Length == 0 && (!SystemParameters.ClientAreaAnimation || sawFade)
                && FooterPosition()==footer, "Footer notice did not fade out in place");
            Require(!window.SaveLayoutButton.IsEnabled && !window.LayoutUndo.IsEnabled
                && ProfileStore.Load(path).Actions.ContainsKey("custom:letter"), "Reverting preset changed the saved profile or left history");
            Click(editor.Kana);
            Pick(editor.Controller,"右スティック単独入力");
            Require(editor.Wheel.IsVisible && editor.ActionPicker.IsVisible && !editor.LeftPane.IsVisible
                && !editor.NamePanel.IsVisible && window.RightOnlyCheck.IsChecked==false, "Opening an empty standalone sheet must show the compass and keep input disabled");
            Pick(editor.Wheel,"右 上");
            CheckCompassGeometry();
            Require(!editor.ActionCaption.IsVisible && Equals(editor.ActionCaption.Content,"右↑") && editor.ActionPicker.SelectedItem is Choice { Label: "", MenuLabel:"割当てを解除" }
                && editor.Wheel.Children.OfType<Button>().Where(b=>!Equals(b.Tag,Direction.Center)).All(b=>((TextBlock)b.Content).Text==""),
                "Empty standalone slots should be blank and show only the right direction in the caption");
            Click(editor.CloseSheet); Click(window.SaveLayoutButton);
            Require(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(profile.ToJson()),
                System.Text.Json.Nodes.JsonNode.Parse(ProfileStore.Load(path).ToJson())), "Browsing the standalone compass changed the profile");
            Pick(editor.Controller,"右スティック単独入力");
            var slotSearch = OpenSearch(editor.ActionPicker);
            slotSearch.Query.Text = "独自";
            Require(slotSearch.Results.Items.Cast<Choice>().Single().Id == "custom:letter" && !window.SaveLayoutButton.IsEnabled,
                "Searching custom actions modified the empty standalone group");
            SearchKey(slotSearch, Key.Enter);
            Require(!editor.ActionPicker.IsDropDownOpen && Equals(editor.ActionPicker.SelectedValue, "custom:letter"), "Search did not commit the slot");
            Require(window.LayoutStatus.Text=="未保存 1件" && FooterPosition()==footer,"First standalone edit should count as one input");
            Click(window.LayoutUndo);
            Require(editor.Overlay.IsVisible && !editor.NamePanel.IsVisible && window.RightOnlyCheck.IsChecked==false
                && !window.SaveLayoutButton.IsEnabled, "Undo did not remove both newly created group rows and the standalone binding");
            editor.ActionPicker.SelectedValue="custom:letter";
            editor.GroupNameBox.Text="試し";
            Require(window.LayoutStatus.Text=="未保存 1件", "Name input counted the same standalone binding twice");
            Click(window.LayoutUndo);
            Require(editor.GroupNameBox.Text!="試し" && Equals(editor.ActionPicker.SelectedValue,"custom:letter"),
                "Undoing uncommitted name changed the slot assignment");
            editor.GroupNameBox.Text="単独入力用";
            Require(window.RightOnlyCheck.IsChecked==true && host.GetProfile().Options.OnReturnRightOnlyGroup==null,
                "First standalone assignment should enable the draft only");
            window.RightOnlyCheck.IsChecked=false;
            Click(editor.CloseSheet); Click(window.SaveLayoutButton);
            var disabled=ProfileStore.Load(path);
            string standalone=disabled.DisabledRightOnlyGroups![InputLayer.Kana];
            Require(disabled.Options.OnReturnRightOnlyGroup==null && disabled.GroupNames[standalone]=="単独入力用"
                && disabled.Groups.Single(g=>g.Id==standalone).Slots[Direction.West]=="custom:letter",
                "Disabling and saving lost the edited assignment");
            Pick(editor.Controller,"右スティック単独入力");
            Require(window.RightOnlyCheck.IsChecked==false && Equals(editor.ActionPicker.SelectedValue,"custom:letter"),
                "Disabled standalone slots did not reopen after reload");
            window.RightOnlyCheck.IsChecked=true;
            window.ApplyBehaviorSettings();
            RequireSettingsPowerOn(host,"Behavior apply");
            Require(ProfileStore.Load(path).Options.OnReturnRightOnlyGroup==standalone,
                "Saving behavior settings did not restore the standalone binding");
            Require(Equals(editor.ActionPicker.SelectedValue,"custom:letter"),"Re-enabling standalone input lost its group");
            Capture(window,Path.Combine(directory,"assignment-standalone.png"));
            Click(editor.CloseSheet);ClickPhysicalButton(editor, "RS");
            Require(editor.ActionPicker.IsEnabled && editor.Overlay.IsVisible,"RS click binding is inaccessible");
            Click(editor.CloseSheet);

            Pick(editor.Controller,"ZL");
            Require(Equals(editor.SelectedButtonName.Text,"ZL"),"ZL diagram target is disconnected");
            Pick(editor.Controller,"ZR");
            Require(Equals(editor.SelectedButtonName.Text,"ZR") && editor.EditGroup.IsVisible,"ZR group missing");
            Pick(editor.Controller,"左スティックの割り当て");
            Require(editor.LeftWheel.IsVisible && editor.Wheel.IsVisible && editor.Heading.Text=="スティックの割り当て"
                && !editor.ActionCaption.IsVisible && Equals(editor.ActionCaption.Content,"左↑ 右←") && Equals(editor.ActionPicker.SelectedValue,"き"),
                "Direct dual compass or selected source is ambiguous");
            var north=editor.LeftWheel.Children.OfType<Button>().Single(b=>Equals(b.Tag,Direction.North));
            Require(north.IsKeyboardFocused && System.Windows.Automation.AutomationProperties.GetItemStatus(north)=="選択中",
                "Focus or selected direction did not follow the stick into the sheet");
            Require(editor.GroupNameBox.Text==profile.GroupNames[originalGroup],"Existing name missing from the group sheet");
            void CheckLeftNames(InputLayer inputLayer)
            {
                foreach (var button in editor.LeftWheel.Children.OfType<Button>().Where(b=>!Equals(b.Tag,Direction.Center)))
                {
                    var direction=(Direction)button.Tag;
                    var expected=profile.LeftFor(inputLayer).TryGetValue(direction,out var id)
                        ? profile.GroupLabel(id,inputLayer) : "";
                    Require(((TextBlock)button.Content).Text==expected && button.ToolTip is string tip
                        && (expected=="" ? !tip.Contains('　') : tip.EndsWith("　"+expected)),
                        $"Missing {inputLayer} {direction} group name: {expected}");
                }
            }
            CheckLeftNames(InputLayer.Kana);
            editor.GroupNameBox.Text="あ行";
            Click(window.SaveLayoutButton);
            Require(editor.NameError.IsVisible && editor.Overlay.IsVisible
                && ProfileStore.Load(path).Left[Direction.North]==originalGroup,"Duplicate rename modified the saved binding");
            editor.GroupNameBox.Text="濁音";
            Pick(editor.Wheel,"右 中央");
            Require(!editor.ActionCaption.IsVisible && Equals(editor.ActionCaption.Content,"左↑ 右中央") && Equals(editor.ActionPicker.SelectedValue,"か")
                && ((TextBlock)editor.LeftWheel.Children.OfType<Button>().Single(b=>Equals(b.Tag,Direction.North)).Content).Text=="濁音"
                && CenterText(editor.Wheel)=="か" && CenterText(editor.LeftWheel)=="中央の文字",
                "Center label or assignment differs from the selected action");
            Pick(editor.Wheel,"右 左"); editor.ActionPicker.SelectedValue = "custom:letter";
            CheckCompassGeometry();
            Capture(window, Path.Combine(directory, "assignment-compass.png"));
            Pick(editor.LeftWheel,"左 右下");
            Require(Equals(editor.ActionCaption.Content,"左↘ 右←"), "Diagonal direction was not updated in the caption");
            editor.ActionPicker.SelectedValue = "key:Backspace";
            CheckReverseZoom("stick-return.png",false);
            Require(!editor.Overlay.IsVisible && Equals(editor.SelectedButtonName.Text,"ZR")
                && editor.Controller.Children.OfType<Button>().Any(b=>b.IsKeyboardFocused),
                $"Returning lost focus or source selection: visible={editor.Overlay.IsVisible}, source={editor.SelectedButtonName.Text}, active={window.IsActive}, focus={Keyboard.FocusedElement}");
            ClickPhysicalButton(editor, "A");
            void Assign(string id) => editor.AssignmentPicker.SelectedItem=editor.AssignmentPicker.Items.Cast<Choice>().Single(c=>c.Id==id);
            Assign("role:Center");
            Click(window.SaveLayoutButton);
            Require(window.ErrorText.Text.Contains("適用できません") && ProfileStore.Load(path).Buttons["A"] == "key:Enter",
                "Invalid duplicate button role overwrote the saved profile");
            Require(window.LayoutUndo.IsEnabled && window.SaveLayoutButton.IsEnabled && FooterPosition()==footer,
                "Validation error cleared or moved layout actions");
            Assign("key:Backspace");
            Click(editor.Back); ClickPhysicalButton(editor, "Capture");
            Require(editor.AssignmentPicker.IsEnabled && editor.AssignmentPicker.SelectedItem is Choice {Id:"hud:toggle"},
                "HUD is not an editable button assignment");
            Click(editor.Back);
            Click(editor.Latin);
            ClickPhysicalButton(editor, "Capture");
            Require(editor.AssignmentPicker.SelectedItem is Choice {Id:""}, "Inline layer switch failed");
            Pick(editor.Controller,"左スティックの割り当て");
            CheckLeftNames(InputLayer.Latin);
            Click(editor.CloseSheet);
            Pick(editor.Controller,"右スティック単独入力");
            var oldLatinWest=profile.LatinGroups.Single(g=>g.Id==originalGroup).Slots.GetValueOrDefault(Direction.West,"");
            Require(Equals(editor.ActionPicker.SelectedValue,oldLatinWest),"Legacy standalone did not show its saved assignment");
            editor.ActionPicker.SelectedValue="custom:letter";
            Click(editor.CloseSheet);
            ClickPhysicalButton(editor, "A");
            window.UpdateLayout();
            var before=editor.AssignmentPicker.TranslatePoint(new Point(),window);
            editor.AssignmentPicker.SelectedIndex=1;
            window.UpdateLayout();
            Require(editor.EditGroup.IsVisible && before==editor.AssignmentPicker.TranslatePoint(new Point(),window),"Group button shifted the picker");
            Require(DisplayedAssignment(editor.AssignmentPicker)=="A ボタン","New group name missing from the selected assignment");
            Capture(window,Path.Combine(directory,"assignment-group-button.png"));
            Click(editor.EditGroup); Pick(editor.Wheel,"右 左");
            Require(!editor.LeftPane.IsVisible && editor.Heading.Text.Contains("A"),"Button group shows the wrong input");
            editor.ActionPicker.SelectedValue = "latin:lower:q";
            editor.GroupNameBox.Text="文字キー";
            Require(host.GetProfile().LatinButtons["A"] == "key:Enter", "Draft leaked before save");
            Click(editor.CloseSheet);
            Require(DisplayedAssignment(editor.AssignmentPicker)=="文字キー","Rename left a stale group caption");
            Click(editor.Kana); Click(editor.Latin);
            ClickPhysicalButton(editor, "A");
            Require(editor.EditGroup.IsVisible && DisplayedAssignment(editor.AssignmentPicker)=="文字キー", "Layer navigation lost the named button group");
            Click(editor.EditGroup);
            Require(Equals(editor.ActionPicker.SelectedValue,"latin:lower:q") && editor.GroupNameBox.Text=="文字キー", "Layer navigation lost the group draft");
            editor.GroupNameBox.Text="英字キー";
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Click(window.SaveLayoutButton);
                RequireSettingsPowerOn(host,"Failed layout save");
                Require(window.LayoutUndo.IsEnabled && window.SaveLayoutButton.IsEnabled && editor.Overlay.IsVisible
                    && ProfileStore.Load(path).LatinButtons["A"]=="key:Enter", "Failed layout save lost edits or replaced the stored profile");
            }
            Click(window.SaveLayoutButton);
            var saved = new ControllerHost(path).GetProfile();
            RequireSettingsPowerOn(host,"Layout save");
            string copy = saved.Left[Direction.North];
            string english = saved.LatinLayers.Single(b => b.Button == "A").GroupId;
            Require(editor.Overlay.IsVisible && editor.GroupNameBox.Text=="英字キー" && !window.LayoutUndo.IsEnabled
                && !window.SaveLayoutButton.IsEnabled && FooterPosition()==footer, "Saving closed the sheet or moved its actions");
            Require(copy != originalGroup && saved.Groups.Single(g=>g.Id==copy).Slots[Direction.West] == "custom:letter"
                && saved.GroupNames[copy]=="濁音" && saved.GroupNames[originalGroup]==profile.GroupNames[originalGroup]
                && saved.LatinGroupNames[english]=="英字キー"
                && saved.Options.OnReturnRightOnlyGroup==standalone && saved.DisabledRightOnlyGroups==null
                && saved.Groups.Single(g=>g.Id==standalone).Slots[Direction.West]=="custom:letter"
                && saved.LatinControls.OnReturnRightOnlyGroup is {} latinStandalone && latinStandalone!=originalGroup
                && saved.LatinGroups.Single(g=>g.Id==latinStandalone).Slots[Direction.West]=="custom:letter"
                && saved.LatinGroups.Single(g=>g.Id==originalGroup).Slots.GetValueOrDefault(Direction.West,"")==oldLatinWest
                && saved.Groups.Single(g=>g.Id==originalGroup).Slots[Direction.West] == "き"
                && saved.Layers.Single(b=>b.Button=="ZR").GroupId == originalGroup
                && saved.Groups.Single(g=>g.Id==saved.Left[Direction.SouthEast]).Slots[Direction.West] == "key:Backspace"
                && saved.Buttons["A"] == "key:Backspace" && saved.LatinLeft[Direction.North] == originalGroup
                && saved.LatinGroups.Single(g=>g.Id==english).Slots[Direction.West] == "latin:lower:q"
                && saved.Buttons["Capture"] == "hud:toggle" && !saved.LatinButtons.ContainsKey("Capture")
                && saved.Buttons["Plus"] == "input:toggle" && saved.LatinButtons["Plus"] == "input:toggle",
                "Visual editor save/reload or layer isolation failed: "+window.ErrorText.Text);
            var engine = saved.CreateEngine(InputLayer.Latin);
            var neutral = new InputFrame(0,0,0,0,new HashSet<string>());
            var kana=saved.CreateEngine();
            kana.Step(neutral);
            var selected=kana.Step(neutral with { LeftY=-1,RightX=-1 });
            window.WindowFormat.IsChecked=true;
            window.Hud.Update(new(new(neutral,"Pro Controller","",0),new(selected,"入力中",null,0),"入力中","",true,""),saved);
            Require(window.Hud.Reading.Text.StartsWith("濁音",StringComparison.Ordinal),"Orbit HUD did not use the saved name");
            foreach (var (configuration, enabled) in new[]{(disabled,false),(saved,true)})
            {
                var singleStick=configuration.CreateEngine(InputLayer.Kana);
                singleStick.Step(neutral);
                singleStick.Step(neutral with {RightX=-1});
                var actions=singleStick.Step(neutral).Emissions.Select(item=>item.ActionId);
                Require(actions.SequenceEqual(enabled ? new[]{"custom:letter"} : Array.Empty<string>()),
                    "Saved standalone enable state or output differs from the compass assignment");
            }
            engine.Step(neutral);
            engine.Step(neutral with { Buttons = new HashSet<string>{"A"}, RightX = -1 });
            var returned = engine.Step(neutral with { Buttons = new HashSet<string>{"A"} });
            Require(returned.Emissions.Any(e=>e.ActionId=="latin:lower:q"), "Saved A group did not emit its assigned right slot");
            Click(editor.CloseSheet);
            Require(DisplayedAssignment(editor.AssignmentPicker)=="英字キー","Saved draft did not restore the group caption");
            ClickPhysicalButton(editor,"RS");
            var pressAnchor=editor.ActionPicker.TranslatePoint(new Point(),window);
            editor.ActionPicker.SelectedItem=editor.ActionPicker.Items.Cast<Choice>().Single(c=>c.Label=="グループ割当て");
            window.UpdateLayout();
            Require(editor.EditPressGroup.IsVisible && editor.ActionPicker.TranslatePoint(new Point(),window)==pressAnchor,
                "Assigning a press group moved the picker or hid group editing");
            Click(editor.EditPressGroup);
            editor.ActionPicker.SelectedValue="key:Backspace";
            editor.GroupNameBox.Text="RS押し込みテスト";
            CheckReverseZoom("press-group-return.png",true);
            Require(editor.Overlay.IsVisible && editor.EditPressGroup.IsVisible && CenterText(editor.Wheel)=="RS押し込みテスト"
                && DisplayedAssignment(editor.ActionPicker)=="RS押し込みテスト"
                && Equals(editor.ActionCaption.Content,"RS押し込み"),
                "Back from press group did not return to the press assignment");
            Click(window.SaveLayoutButton);
            var pressSaved=ProfileStore.Load(path);
            var rsGroup=pressSaved.LatinLayers.Single(b=>b.Button=="RS").GroupId;
            Require(pressSaved.LatinGroups.Single(g=>g.Id==rsGroup).Slots[Direction.West]=="key:Backspace"
                && pressSaved.LatinGroupNames[rsGroup]=="RS押し込みテスト" && pressSaved.LatinControls.OnReturnRightOnlyGroup==saved.LatinControls.OnReturnRightOnlyGroup
                && !window.SaveLayoutButton.IsEnabled, "Saving the press group changed the standalone binding or lost its edits");
        }
        finally { window.Close(); }
    }
    private static void Capture(FrameworkElement window,string path)
    {
        window.UpdateLayout();
        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);
        bitmap.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);encoder.Save(file);
    }

    private static string CenterText(Canvas wheel) =>
        ((TextBlock)wheel.Children.OfType<Button>().Single(b=>Equals(b.Tag,Direction.Center)).Content).Text;
}
