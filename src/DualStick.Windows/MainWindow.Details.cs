using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DualStick.Core;
using DualStick.Runtime;
using Microsoft.Win32;

namespace DualStick.Windows;

public partial class MainWindow
{
    private sealed record ThresholdText(string Engage, string Release, string Angle)
    {
        internal static ThresholdText From(EngineOptions options) => new(Format(options.EngageRadius),
            Format(options.ReleaseRadius), Format(options.AngularHysteresisDegrees));
    }

    private readonly Stack<ThresholdText> calibrationHistory = new();
    private ThresholdText previousThresholds = ThresholdText.From(new EngineOptions());
    private bool updatingDetails;
    private bool gestureRecorded;
    private string? jsonBaseline;

    private static string Format(double value) => value.ToString(CultureInfo.InvariantCulture);
    private static bool TryNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    private static bool SameNumber(string text, double saved) => TryNumber(text, out var number) && saved == number;
    private ThresholdText Thresholds => new(EngageBox.Text, ReleaseBox.Text, AngleBox.Text);

    private void OpenProfileFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = new FileInfo(host.ProfilePath).Directory!;
            folder.Create();
            using var explorer = System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo(folder.FullName) { UseShellExecute = true, Verb = "open" });
        }
        catch (Exception ex) { SetJsonStatus("保存先フォルダーを開けません：" + ex.Message); }
    }

    private void InitializeDetails()
    {
        DetailsTab.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && JsonPage.IsVisible)
            {
                if (ProfileNameEditor.IsVisible)
                    EndProfileRename();
                else if (JsonBox.IsVisible)
                {
                    SetJsonEditorVisible(false);
                    JsonEdit.Focus();
                }
                else ShowJson(false);
                e.Handled = true;
            }
        };
        void Connect(TextBox box, Slider slider)
        {
            box.TextChanged += (_, _) => CalibrationChanged(box.IsKeyboardFocused);
            box.GotKeyboardFocus += (_, _) => gestureRecorded = false;
            box.LostKeyboardFocus += (_, _) => gestureRecorded = false;
            slider.GotMouseCapture += (_, _) => gestureRecorded = false;
            slider.LostMouseCapture += (_, _) => gestureRecorded = false;
            slider.ValueChanged += (_, _) =>
            {
                if (updatingDetails) return;
                updatingDetails = true;
                box.Text = Format(Math.Round(slider.Value, 2));
                updatingDetails = false;
                CalibrationChanged(slider.IsMouseCaptureWithin);
            };
        }
        Connect(EngageBox, EngageSlider);
        Connect(ReleaseBox, ReleaseSlider);
        Connect(AngleBox, AngleSlider);
        HudOpacitySlider.ValueChanged += (_, _) =>
        {
            if (updatingDetails) return;
            OpacityValue.Text = $"{HudOpacitySlider.Value:0}%";
            if (HudOpacitySlider.IsMouseCaptureWithin)
                hud.Opacity = HudOpacitySlider.Value / 100;
            else CommitOpacity();
        };
        HudOpacitySlider.LostMouseCapture += (_, _) => CommitOpacity();
        JsonBox.TextChanged += (_, _) => { if (!updatingDetails) UpdateJsonStatus(); };
    }

    private void LoadCalibration(EngineOptions options)
    {
        calibrationHistory.Clear();
        SetThresholds(ThresholdText.From(options));
    }

    private void SetThresholds(ThresholdText text)
    {
        updatingDetails = true;
        EngageBox.Text = text.Engage;
        ReleaseBox.Text = text.Release;
        AngleBox.Text = text.Angle;
        updatingDetails = false;
        previousThresholds = text;
        gestureRecorded = false;
        RefreshCalibration();
    }

    private void CalibrationChanged(bool coalesce)
    {
        if (updatingDetails || previousThresholds == Thresholds) return;
        if (!coalesce || !gestureRecorded) calibrationHistory.Push(previousThresholds);
        gestureRecorded = coalesce;
        previousThresholds = Thresholds;
        RefreshCalibration();
    }

    private void RefreshCalibration()
    {
        var values = Thresholds;
        var saved = host.DisplayProfile.Options;
        int count = (SameNumber(values.Engage, saved.EngageRadius) ? 0 : 1)
            + (SameNumber(values.Release, saved.ReleaseRadius) ? 0 : 1)
            + (SameNumber(values.Angle, saved.AngularHysteresisDegrees) ? 0 : 1);
        updatingDetails = true;
        void Mirror(string text, Slider slider)
        {
            if (TryNumber(text, out var value)) slider.Value = Math.Clamp(value, slider.Minimum, slider.Maximum);
        }
        Mirror(values.Engage, EngageSlider);
        Mirror(values.Release, ReleaseSlider);
        Mirror(values.Angle, AngleSlider);
        updatingDetails = false;
        CalibrationPlot.SetValues(EngageSlider.Value, ReleaseSlider.Value, AngleSlider.Value);
        CalibrationSave.IsEnabled = count > 0;
        CalibrationUndo.IsEnabled = count > 0 && calibrationHistory.Count > 0;
        CalibrationPending.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CalibrationStatus.Text = count > 0 ? $"未保存 {count}件" : "";
        CalibrationStatus.ToolTip = null;
    }

    private void CalibrationUndo_Click(object sender, RoutedEventArgs e)
    {
        if (calibrationHistory.TryPop(out var previous)) SetThresholds(previous);
    }

    private void CalibrationReset_Click(object sender, RoutedEventArgs e)
    {
        var defaults = ThresholdText.From(new EngineOptions());
        if (Thresholds == defaults) return;
        calibrationHistory.Push(Thresholds);
        SetThresholds(defaults);
    }

    private void Threshold_Click(object sender, RoutedEventArgs e)
    {
        var values = Thresholds;
        CalibrationPending.Visibility = Visibility.Collapsed;
        if (!TryNumber(values.Engage, out var engage) || !TryNumber(values.Release, out var release)
            || release < 0 || engage > 1 || release >= engage)
        {
            CalibrationStatus.Text = "0 ≦ 中央復帰半径 ＜ 作動半径 ≦ 1 にしてください。";
            return;
        }
        if (!TryNumber(values.Angle, out var angle) || angle < 0 || angle >= 22.5)
        {
            CalibrationStatus.Text = "方向境界の余裕は 0° 以上 22.5° 未満です。";
            return;
        }
        try
        {
            var p = host.GetProfile();
            p.Options = p.Options with { EngageRadius = engage, ReleaseRadius = release, AngularHysteresisDegrees = angle };
            host.Apply(p, true);
            editing.Options = editing.Options with { EngageRadius = engage, ReleaseRadius = release, AngularHysteresisDegrees = angle };
            LoadCalibration(p.Options);
            SetNotice("スティック補正を保存しました。");
            RefreshJsonBaseline();
        }
        catch (Exception ex) { CalibrationStatus.Text = "保存できません：" + ex.Message; CalibrationStatus.ToolTip = ex.Message; }
    }

    private void CommitOpacity()
    {
        if (updatingDetails) return;
        var settings = host.DisplayProfile.Hud;
        if (settings.Opacity != HudOpacitySlider.Value / 100)
            SaveHudDisplay(settings.DialsOnly, HudOpacitySlider.Value / 100);
    }

    private void HudFormat_Changed(object sender, RoutedEventArgs e)
    {
        if (!updatingDetails) SaveHudDisplay(sender == SimpleFormat, HudOpacitySlider.Value / 100);
    }

    private void HudReset_Click(object sender, RoutedEventArgs e)
    {
        var defaults = HudSettings.DefaultDisplay();
        if (SaveHudDisplay(defaults.DialsOnly, defaults.Opacity)) SetHudVisible(true);
    }

    private void DisplayHudSettings(HudSettings settings)
    {
        updatingDetails = true;
        try
        {
            SimpleFormat.IsChecked = settings.DialsOnly;
            WindowFormat.IsChecked = !settings.DialsOnly;
            var offset = (TranslateTransform)FormatIndicator.RenderTransform;
            var target = settings.DialsOnly ? 0 : SimpleFormat.Width;
            var width = settings.DialsOnly ? SimpleFormat.Width : WindowFormat.Width;
            var from = offset.X;
            var fromWidth = FormatIndicator.Width;
            offset.BeginAnimation(TranslateTransform.XProperty, null);
            FormatIndicator.BeginAnimation(WidthProperty, null);
            offset.X = target;
            FormatIndicator.Width = width;
            if (FormatIndicator.IsVisible && SystemParameters.ClientAreaAnimation && from != target)
            {
                var duration = TimeSpan.FromMilliseconds(180);
                offset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, target, duration) { FillBehavior = FillBehavior.Stop });
                FormatIndicator.BeginAnimation(WidthProperty, new DoubleAnimation(fromWidth, width, duration) { FillBehavior = FillBehavior.Stop });
            }
            HudOpacitySlider.Value = settings.Opacity * 100;
            OpacityValue.Text = $"{HudOpacitySlider.Value:0}%";
            hud.ApplySettings(settings);
        }
        finally { updatingDetails = false; }
    }

    private bool SaveHudDisplay(bool dialsOnly, double opacity)
    {
        var saved = host.DisplayProfile.Hud;
        var next = new HudSettings { DialsOnly = dialsOnly, Opacity = opacity, Left = saved.Left, Top = saved.Top };
        try
        {
            if (saved.Opacity != opacity || saved.DialsOnly != dialsOnly)
            {
                host.UpdateHud(next);
                RefreshJsonBaseline();
            }
            DisplayHudSettings(next);
            HudError.Text = "";
            return true;
        }
        catch (Exception ex)
        {
            DisplayHudSettings(host.DisplayProfile.Hud);
            HudError.Text = "HUD設定を保存できません。";
            HudError.ToolTip = ex.Message;
            SetNotice(HudError.Text + ex.Message, isError:true);
            return false;
        }
    }

    private void SaveHudPosition(double x, double y)
    {
        var saved = host.DisplayProfile.Hud;
        try
        {
            host.UpdateHud(new() { DialsOnly = saved.DialsOnly, Opacity = saved.Opacity, Left = x, Top = y });
            RefreshJsonBaseline();
        }
        catch (Exception ex) { SetNotice("HUD位置を保存できません：" + ex.Message, isError:true); }
    }

    private void ToggleJson_Click(object sender, RoutedEventArgs e)
    {
        ShowJson(sender == OpenJson);
    }

    private void ShowJson(bool open)
    {
        DetailsSurface.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        JsonPage.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) RefreshJsonBaseline();
        else { EndProfileRename(); SetJsonEditorVisible(false); }
        (open ? CloseJson : OpenJson).Focus();
    }

    private void JsonEdit_Click(object sender, RoutedEventArgs e)
    {
        bool open = sender == JsonEdit;
        if (open) EndProfileRename();
        SetJsonEditorVisible(open);
        if (open) JsonBox.Focus(); else JsonEdit.Focus();
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        ProfileNameBox.Text = host.DisplayProfile.Name;
        ProfileNameDisplay.Visibility = Visibility.Hidden;
        ProfileNameEditor.Visibility = Visibility.Visible;
        ProfileNameBox.Focus();
        ProfileNameBox.SelectAll();
    }

    private void EndProfileRename()
    {
        if (ProfileNameEditor.Visibility != Visibility.Visible) return;
        ProfileNameDisplay.Visibility = Visibility.Visible;
        ProfileNameEditor.Visibility = Visibility.Collapsed;
        if (RenameProfile.IsVisible) RenameProfile.Focus();
        UpdateJsonStatus();
    }

    private void CancelProfileName_Click(object sender, RoutedEventArgs e) => EndProfileRename();

    private void ProfileNameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        SaveProfileName_Click(sender,e);
    }

    private void SaveProfileName_Click(object sender, RoutedEventArgs e)
    {
        var name = ProfileNameBox.Text.Trim();
        if (name.Length == 0)
        {
            SetJsonStatus("プロファイル名を入力してください");
            ProfileNameBox.Focus();
            return;
        }
        try
        {
            if (name != host.DisplayProfile.Name)
                host.RenameProfile(name);
            RefreshJsonBaseline();
            EndProfileRename();
            SetJsonStatus(JsonSave.IsEnabled ? "名前を保存しました（JSON本文は未保存）" : "名前を保存しました", transient:true);
        }
        catch (Exception ex) { SetJsonStatus("名前を保存できません：" + ex.Message); }
    }

    private void SetJsonEditorVisible(bool visible)
    {
        JsonOverview.Visibility = visible ? Visibility.Collapsed : Visibility.Visible;
        JsonBox.Visibility = JsonEditorHeader.Visibility = JsonEditorActions.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private const string JsonFileFilter = "JSONプロファイル (*.json)|*.json";

    private void JsonExport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title="JSON出力", Filter=JsonFileFilter, DefaultExt=".json", FileName="DualStickInput.json" };
        profileDialogOpen=true;
        try { if (dialog.ShowDialog(this)==true) ExportJson(dialog.FileName); }
        finally { profileDialogOpen=false; }
    }

    internal void ExportJson(string path)
    {
        try
        {
            ProfileStore.Save(path,host.GetProfile());
            SetJsonStatus(JsonSave.IsEnabled ? "出力しました（本文は未保存）" : "出力しました", transient:true);
        }
        catch (Exception ex) { SetJsonStatus("出力できません：" + ex.Message); }
    }

    private void JsonImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title="JSONプロファイルを取り込む", Filter=JsonFileFilter };
        profileDialogOpen=true;
        try { if (dialog.ShowDialog(this)==true) ImportJson(dialog.FileName); }
        finally { profileDialogOpen=false; }
    }

    internal void ImportJson(string path)
    {
        try
        {
            ApplyJsonProfile(ProfileStore.Load(path),keepCalibrationDraft:false);
            SetJsonStatus("取り込んで適用しました", transient:true);
        }
        catch (Exception ex) { SetJsonStatus("取り込めません：" + ex.Message); }
    }

    private void RefreshJsonBaseline()
    {
        if (jsonBaseline == null && JsonPage.Visibility != Visibility.Visible) return;
        bool replace = jsonBaseline == null || JsonBox.Text == jsonBaseline;
        var profile = host.DisplayProfile;
        const int visibleCharacters = 15;
        var characters = StringInfo.ParseCombiningCharacters(profile.Name);
        var caption = characters.Length > visibleCharacters ? profile.Name[..characters[visibleCharacters]] + "…" : profile.Name;
        JsonProfileName.Text = caption.ReplaceLineEndings(" ");
        JsonProfileName.ToolTip = profile.Name;
        jsonBaseline = profile.ToJson().ReplaceLineEndings("\r\n");
        if (replace && JsonBox.Text != jsonBaseline)
        {
            JsonBox.Text = jsonBaseline;
            ClearJsonHistory();
        }
        UpdateJsonStatus();
    }

    private void SetJsonStatus(string message, bool transient = false)
    {
        jsonNoticeStart = transient ? Environment.TickCount64 : null;
        JsonStatus.Opacity = 1;
        JsonStatus.Text = message;
    }

    private void UpdateJsonStatus()
    {
        bool changed = jsonBaseline != null && JsonBox.Text != jsonBaseline;
        JsonSave.IsEnabled = changed;
        JsonUndo.IsEnabled = changed;
        SetJsonStatus(changed ? "●  未保存 1件" : "");
    }

    private void ClearJsonHistory()
    {
        JsonBox.IsUndoEnabled = false;
        JsonBox.IsUndoEnabled = true;
    }

    private void JsonUndo_Click(object sender, RoutedEventArgs e)
    {
        if (JsonBox.CanUndo) JsonBox.Undo();
        else JsonBox.Text = jsonBaseline ?? "";
        UpdateJsonStatus();
    }

    private void JsonRefresh_Click(object sender, RoutedEventArgs e)
    {
        RefreshJsonBaseline();
        if (JsonBox.Text == jsonBaseline) return;
        JsonBox.SelectAll();
        JsonBox.SelectedText = jsonBaseline!;
        UpdateJsonStatus();
    }

    private void JsonApply_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplyJsonProfile(Profile.FromJson(JsonBox.Text),keepCalibrationDraft:CalibrationSave.IsEnabled);
            SetJsonStatus("保存しました", transient:true);
        }
        catch (Exception ex) { SetJsonStatus("適用できません：" + ex.Message); }
    }

    private void ApplyJsonProfile(Profile profile,bool keepCalibrationDraft)
    {
        host.Apply(profile,true);
        EndProfileRename();
        LoadEditor(profile);
        if (keepCalibrationDraft) RefreshCalibration(); else LoadCalibration(profile.Options);
        DisplayHudSettings(profile.Hud);
        jsonBaseline = JsonBox.Text;
        RefreshJsonBaseline();
        ClearJsonHistory();
    }
}
