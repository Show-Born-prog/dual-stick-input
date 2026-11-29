using System.Windows;
using System.Windows.Controls;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public partial class MainWindow
{
    private readonly Dictionary<PadModel,Action> modelDrafts=[];
    private IReadOnlyList<PadDevice>? pickerDevices;
    private bool updatingPicker,profileDialogOpen;
    private long nextModelRetry;
    private sealed record ModelChoice(string Caption,string Status,PadModel Model,uint? DeviceId)
    {
        public override string ToString()=>Caption+" · "+Status;
    }

    private void SetModelArtwork(PadModel model)
    {
        ModelHeading.Text=model.Title;
        ModelHeading.ToolTip=model.Title;
        TriggerNames.Text=$"{model.Label("ZL")} ／ {model.Label("ZR")}";
        VisualEditor.SetModel(model);
        MonitorDiagram.SetModel(model);
        hud.ButtonDiagram.SetModel(model);
    }

    private void RefreshModelPicker(DeviceSample? sample)
    {
        var devices=sample?.Devices??Array.Empty<PadDevice>();
        bool offline=devices.Count==0;
        ModelPicker.Visibility=offline || devices.Count>1 ? Visibility.Visible : Visibility.Collapsed;
        updatingPicker=true;
        try
        {
            if(!ReferenceEquals(pickerDevices,devices))
            {
                pickerDevices=devices;
                var options=offline
                    ? Enum.GetValues<PadFamily>().Select(f=>new PadModel(f)).Append(host.Model).Distinct()
                        .Select(m=>new ModelChoice(m.Title,"プレビュー",m,null))
                    : devices.Select(d=>new ModelChoice(d.Name,$"{d.Connection} · #{d.Id}",d.Model,d.Id));
                ModelPicker.ItemsSource=options.ToArray();
            }
            ModelPicker.SelectedItem=ModelPicker.Items.OfType<ModelChoice>().FirstOrDefault(c=>
                offline ? c.Model==host.Model : c.DeviceId==sample?.Active?.Id);
        }
        finally { updatingPicker=false; }
    }

    private void ModelPicker_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(updatingPicker || ModelPicker.SelectedItem is not ModelChoice choice) return;
        if(choice.DeviceId is {} id) host.SelectDevice(id);
        else SwitchEditorModel(choice.Model,preview:true);
    }

    private void SwitchEditorModel(PadModel target,bool preview=false)
    {
        var old=host.Model;
        if(old==target) return;
        var draft=CaptureModelDraft();
        if(!host.ActivateModel(target,preview)) {nextModelRetry=SdlInput.Now+2000;return;}
        modelDrafts[old]=draft;
        SetNotice("");guideProfile=null;
        SetModelArtwork(target);
        var profile=host.DisplayProfile;
        LoadEditor(profile);
        LoadCalibration(profile.Options);
        DisplayHudSettings(profile.Hud);
        EndProfileRename();
        SetJsonEditorVisible(false);
        jsonBaseline=null;
        JsonBox.Clear();
        RefreshJsonBaseline();
        if(modelDrafts.Remove(target,out var restore)) restore();
    }

    // Detach the editable rows, including temporarily invalid input. Serializing a
    // draft through Profile would validate it prematurely or lose its undo history.
    private Action CaptureModelDraft()
    {
        CaptureBehaviorControls();
        var source=editing;
        var groups=new Dictionary<InputLayer,List<SlotRow>>(layerSlots);
        var left=new Dictionary<InputLayer,List<BindingRow>>(layerLeft);
        var buttons=new Dictionary<InputLayer,List<BindingRow>>(layerButtonRows);
        var controls=new Dictionary<InputLayer,LayerControls>(layerControls);
        var disabled=new Dictionary<InputLayer,string>(disabledRightOnly);
        var remembered=new Dictionary<(InputLayer,string),string>(VisualEditor.RememberedGroups);
        var navigation=VisualEditor.CaptureModelNavigation();
        var editLayer=editingLayer;var optionLayer=behaviorLayer;int hold=HoldCombo.SelectedIndex;
        var baseline=savedLayout;var draft=currentLayout;int count=changedInputs;
        var edits=layoutHistory.ToArray();
        var thresholds=Thresholds;var calibrationUndo=calibrationHistory.Reverse().ToArray();
        var json=JsonSave.IsEnabled?JsonBox.Text:null;
        bool editJson=JsonBox.Visibility==Visibility.Visible;
        string? rename=ProfileNameEditor.Visibility==Visibility.Visible?ProfileNameBox.Text:null;
        return ()=>
        {
            loadingEditor=true;
            editing=source;editingLayer=editLayer;behaviorLayer=optionLayer;
            foreach(var key in groups.Keys)
            {
                layerSlots[key]=groups[key];layerLeft[key]=left[key];layerButtonRows[key]=buttons[key];layerControls[key]=controls[key];
            }
            actionChoices=BuildActionChoices(editing);
            disabledRightOnly=disabled;
            VisualEditor.RememberedGroups=remembered;
            HoldCombo.SelectedIndex=hold;BehaviorLayerCombo.SelectedIndex=(int)optionLayer;
            ConfigureAssignmentEditor();ConfigureBehaviorControls();
            savedLayout=baseline;currentLayout=draft;changedInputs=count;
            layoutHistory.Clear();layoutHistory.AddRange(edits);
            loadingEditor=false;
            navigation();UpdateLayoutToolbar();
            foreach(var previous in calibrationUndo) calibrationHistory.Push(previous);
            SetThresholds(thresholds);
            if(json!=null || editJson || rename!=null)
            {
                // Keep the draft even when the JSON page was closed during the switch.
                jsonBaseline=host.DisplayProfile.ToJson().ReplaceLineEndings("\r\n");
                JsonBox.Text=json??jsonBaseline;
                SetJsonEditorVisible(editJson);
                if(rename!=null)
                {
                    ProfileNameBox.Text=rename;
                    ProfileNameEditor.Visibility=Visibility.Visible;ProfileNameDisplay.Visibility=Visibility.Hidden;
                }
                UpdateJsonStatus();
            }
        };
    }
}
