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

public static partial class SmokeTest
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
                    HudStep(false);
                    Require(main.Hud.ConnectionLabel.Text=="USB 接続中","Hidden window HUD refreshed its connection label");
                    main.DetailsHudCheck.IsChecked=true;main.DetailsHudCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Require(main.Hud.IsVisible && main.Hud.ConnectionLabel.Text=="USB 未接続",
                        "Restored window HUD did not show the latest connection on its first refresh");
                    main.DetailsHudCheck.IsChecked=false;main.DetailsHudCheck.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
    private static void RequireSettingsPowerOn(ControllerHost host,string operation)
    {
        var neutral=new InputFrame(0,0,0,0,new HashSet<string>());
        var result=host.ProcessSample(new(neutral,"Synthetic controller","",1),()=>default,1);
        Require(result.Running,operation+" disabled controller input");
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
