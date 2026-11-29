using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public partial class MainWindow
{
    private Button? monitorOpener;
    private Point monitorSheetOrigin;
    private bool closingMonitorSheet;
    private Profile? guideProfile;
    private InputLayer guideLayer;

    private void OpenMonitorSheet(object sender, RoutedEventArgs e)
    {
        if (monitorOpener != null) return;
        monitorOpener = (Button)sender;
        MonitorDetails.Visibility = sender == ConnectionButton ? Visibility.Visible : Visibility.Collapsed;
        MonitorGuide.Visibility = sender == GuideButton ? Visibility.Visible : Visibility.Collapsed;
        MonitorBehavior.Visibility = sender == BehaviorButton ? Visibility.Visible : Visibility.Collapsed;
        MonitorHeading.Text = monitorOpener.Content.ToString();
        MonitorSheet.MaxHeight = sender == ConnectionButton && host.Snapshot.Sample?.Devices?.Count==1 ? 225 : sender == GuideButton ? 454 : 370;
        MonitorScroll.ScrollToTop();
        BehaviorError.Text = "";
        MonitorOverlay.Visibility = Visibility.Visible;
        MonitorPage.IsEnabled = false;
        RefreshMonitor(host.Snapshot, host.DisplayProfile);
        MonitorOverlay.UpdateLayout();
        monitorSheetOrigin = SheetZoom.CenterOf(monitorOpener, MonitorSheet);
        SheetZoom.Play(MonitorSheet, monitorSheetOrigin, opening: true);
        MonitorClose.Focus();
    }

    private void CloseMonitorSheet(object sender, RoutedEventArgs e)
    {
        if (closingMonitorSheet || monitorOpener == null) return;
        closingMonitorSheet = true;
        MonitorSheet.IsHitTestVisible = false;
        SheetZoom.Play(MonitorSheet, monitorSheetOrigin, opening: false, FinishMonitorClose);
    }

    private void FinishMonitorClose()
    {
        MonitorPage.IsEnabled = true;
        if (IsActive && MonitorOverlay.IsVisible &&
            (MonitorOverlay.IsKeyboardFocusWithin || Keyboard.FocusedElement is null or Window))
            monitorOpener?.Focus();
        MonitorOverlay.Visibility = Visibility.Collapsed;
        MonitorSheet.RenderTransform = Transform.Identity;
        MonitorSheet.IsHitTestVisible = true;
        monitorOpener = null;
        closingMonitorSheet = false;
    }

    private void MonitorBackdrop_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == MonitorOverlay) CloseMonitorSheet(sender, e);
    }

    private void Monitor_KeyDown(object sender, KeyEventArgs e)
    {
        if (closingMonitorSheet) { e.Handled = true; return; }
        if (e.Key != Key.Escape || monitorOpener == null || HoldCombo.IsDropDownOpen || BehaviorLayerCombo.IsDropDownOpen) return;
        CloseMonitorSheet(sender, e);
        e.Handled = true;
    }

    internal void RefreshMonitor(HostSnapshot snapshot, Profile profile)
    {
        var sample = snapshot.Sample;
        var frame = sample?.Frame is { Connected: true } connected ? connected : null;
        var layer = snapshot.Result?.InputLayer ?? InputLayer.Kana;
        var engine = frame != null && snapshot.Running ? snapshot.Result?.Engine : null;
        var title=sample?.Active is {} device && device.Model==host.Model && (device.Model.Vendor!=0 || device.Model.ReportedName!=null)
            ? device.Name : host.Model.Title;
        ModelHeading.Text=title;ModelHeading.ToolTip=title;
        MonitorDot.Fill = frame != null ? OrbitDial.Signal : Brushes.Gray;
        MonitorConnection.Text = frame != null ? sample?.Active?.Connection??"USB接続" : sample != null ? "USB未接続" : snapshot.Error.Length > 0 ? "接続エラー" : "確認中";
        MonitorDiagram.Opacity = frame != null ? 1 : .4;
        MonitorDiagram.ShowMonitorFrame(frame);
        MonitorLeft.Text = frame == null ? "—" : $"X {frame.LeftX,6:F3}   Y {frame.LeftY,6:F3}";
        MonitorRight.Text = frame == null ? "—" : $"X {frame.RightX,6:F3}   Y {frame.RightY,6:F3}";
        ButtonsText.Text = frame == null ? "—" : frame.Buttons.Count == 0 ? "なし" : string.Join(" ・ ", frame.Buttons.Select(host.Model.Label));
        MonitorLayer.Text = frame == null ? "—" : InputSession.LayerLabel(layer);
        MonitorGroup.Text = engine?.GroupId is {} group ? profile.GroupLabel(group,layer) : "—";
        MonitorCandidate.Text = engine?.Candidate is {} candidate ? profile.Label(candidate) : "—";
        var previousOutput = snapshot.LastOutput.Length == 0 ? "送出なし" : snapshot.LastOutput;
        bool choosing = engine is { Status: InputStatus.Ready, Candidate: not null, RightDirection: not Direction.Center };
        OutputText.Text = choosing ? "送出待ち" : ShortOutput(previousOutput);
        OutputCount.Text = $"{snapshot.Result?.SentActions ?? 0}件";
        OutputText.ToolTip = $"{(choosing ? "送出待ち　直前の結果：" : "")}{previousOutput}　累計 {OutputCount.Text}";

        if (monitorOpener == ConnectionButton)
        {
            RefreshModelPicker(sample);
            DeviceText.Text = sample?.Device ?? MonitorConnection.Text;
            DetectedDevices.Text = sample?.DetectedCount is {} count ? $"{count}台" : "—";
            TriggerValues.Text = sample is { LeftTrigger: {} zl, RightTrigger: {} zr } && frame != null ? $"{zl:F2} ／ {zr:F2}" : "—";
            DeviceDetails.Text = sample?.DetectedCount == 0 ? "" : sample?.ScanDescription ?? "";
        }
        else if (monitorOpener == GuideButton)
        {
            MonitorHeading.Text = "割当て一覧 · " + InputSession.LayerLabel(layer);
            if (!ReferenceEquals(guideProfile, profile) || guideLayer != layer)
            {
                var controls = profile.ControlsFor(layer);
                var rows = new List<BindingRow>();
                if (controls.CenterButton is {} center) rows.Add(new(center, "中央文字"));
                if (controls.CancelButton is {} cancel) rows.Add(new(cancel, "キャンセル"));
                rows.AddRange(profile.ButtonsFor(layer).Select(b => new BindingRow(b.Key,profile.Label(b.Value))));
                rows.AddRange(profile.LayersFor(layer).Select(b => new BindingRow(b.Button,profile.GroupLabel(b.GroupId,layer))));
                MonitorBindings.ItemsSource = rows.Select(row=>new BindingRow(host.Model.Label(row.Name),row.Value)).ToArray();
                guideProfile = profile;
                guideLayer = layer;
            }
        }
        else if (monitorOpener == BehaviorButton)
        {
            BehaviorApply.IsEnabled = HoldCombo.SelectedIndex != (int)profile.Options.GroupMode || layerControls.Any(pair =>
            {
                var saved = profile.ControlsFor(pair.Key);
                var current = pair.Value;
                bool left = pair.Key == behaviorLayer ? LeftOnlyCheck.IsChecked == true : current.OnReturnLeftCenter;
                bool button = pair.Key == behaviorLayer ? GroupButtonCenterCheck.IsChecked == true : current.OnReturnGroupButtonCenter;
                return left != saved.OnReturnLeftCenter || button != saved.OnReturnGroupButtonCenter
                    || current.OnReturnRightOnlyGroup != saved.OnReturnRightOnlyGroup
                    || disabledRightOnly.GetValueOrDefault(pair.Key) != profile.DisabledRightOnlyGroups?.GetValueOrDefault(pair.Key);
            });
        }
    }

    private static string ShortOutput(string message)
    {
        const string sent = " を送出";
        if (message.EndsWith(sent, StringComparison.Ordinal)) return HudLabels.Short(message[..^sent.Length]);
        return message switch
        {
            "まだ送出していません" => "未送出",
            "設定適用：停止中" => "停止中",
            "OS送出済み（IME確定は別）" => "送出済み",
            "キー保持中（ボタンを離すと解放）" => "キー保持中",
            "物理キーボードのキー保持を検出：送出を中止" or "保持中のキーと同じキーは重ねて送出できません" => "キー競合・中止",
            "入力先または状態が変化：送出を破棄" => "送出破棄",
            "未解放キーあり：停止して解放を再試行してください" => "キー未解放",
            _ when message.EndsWith("：変換できる直前文字がありません", StringComparison.Ordinal) => "変換対象なし",
            _ => message
        };
    }
}
