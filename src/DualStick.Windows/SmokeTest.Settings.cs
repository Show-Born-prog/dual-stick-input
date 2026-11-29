using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public static partial class SmokeTest
{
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
}
