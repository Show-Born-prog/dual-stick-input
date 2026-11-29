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
            bool sawFade = false;
            var opacityDescriptor = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(
                UIElement.OpacityProperty, typeof(TextBlock));
            void ObserveFade(object? sender, EventArgs e) => sawFade |= window.ErrorText.Opacity is > 0 and < 1;
            opacityDescriptor.AddValueChanged(window.ErrorText, ObserveFade);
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
            while (window.ErrorText.Text.Length > 0 && noticeWatch.Elapsed.TotalSeconds < 5)
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                window.Refresh();
                System.Threading.Thread.Sleep(15);
            }
            opacityDescriptor.RemoveValueChanged(window.ErrorText, ObserveFade);
            Require(window.ErrorText.Text.Length == 0 && (!SystemParameters.ClientAreaAnimation || sawFade)
                && FooterPosition()==footer, $"Footer notice did not fade out in place: text='{window.ErrorText.Text}', sawFade={sawFade}, animations={SystemParameters.ClientAreaAnimation}, position={FooterPosition()}, expected={footer}, elapsed={noticeWatch.Elapsed}");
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
}
