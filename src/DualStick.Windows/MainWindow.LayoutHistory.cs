using System.Windows;
using DualStick.Core;
using DualStick.Runtime;

namespace DualStick.Windows;

public partial class MainWindow
{
    // Keep editable rows, including temporarily invalid role combinations, out of profile validation until Save.
    private sealed record LayerDraft(Dictionary<string, SlotRow> Groups, Dictionary<string, string> Left,
        Dictionary<string, string> Buttons, string? RightGroup, bool RightEnabled, bool LeftCenter, bool ButtonCenter)
    {
        public bool GroupChanged(string? id, string? previous, LayerDraft saved) =>
            id != previous || (id != null && Groups.GetValueOrDefault(id) != saved.Groups.GetValueOrDefault(id));

        public bool ButtonChanged(string button, LayerDraft saved)
        {
            var binding = Buttons[button];
            return binding != saved.Buttons.GetValueOrDefault(button) ||
                (binding.StartsWith("group:", StringComparison.Ordinal) && GroupChanged(binding[6..], binding[6..], saved));
        }

        public int ChangedInputs(LayerDraft saved) =>
            Left.Count(pair => GroupChanged(pair.Value, saved.Left.GetValueOrDefault(pair.Key), saved))
            + Buttons.Keys.Count(button => ButtonChanged(button, saved))
            + (GroupChanged(RightGroup, saved.RightGroup, saved) ? 1 : 0);
    }

    private sealed record LayoutDraft(Profile Source, Dictionary<InputLayer, LayerDraft> Layers,
        Dictionary<(InputLayer Layer, string Button), string> RememberedGroups, InputLayer Layer);

    private sealed record LayoutEdit(LayoutDraft Before, InputLayer? BehaviorLayer = null);
    private readonly List<LayoutEdit> layoutHistory = [];
    private LayoutDraft? savedLayout, currentLayout;
    private int changedInputs;

    private LayoutDraft CaptureLayout()
    {
        var layers = new Dictionary<InputLayer, LayerDraft>();
        foreach (var (layer, groups) in layerSlots)
        {
            var controls = layerControls[layer];
            layers[layer] = new(groups.ToDictionary(row => row.Id, row => row with { }),
                layerLeft[layer].ToDictionary(row => row.Name, row => row.Value),
                layerButtonRows[layer].ToDictionary(row => row.Name, row => row.Value),
                RightOnlyGroupId(layer), controls.OnReturnRightOnlyGroup != null,
                layer == behaviorLayer ? LeftOnlyCheck.IsChecked == true : controls.OnReturnLeftCenter,
                layer == behaviorLayer ? GroupButtonCenterCheck.IsChecked == true : controls.OnReturnGroupButtonCenter);
        }
        return new(editing, layers, new(VisualEditor.RememberedGroups), editingLayer);
    }

    private void ResetLayoutHistory()
    {
        layoutHistory.Clear();
        savedLayout = currentLayout = CaptureLayout();
        changedInputs = 0;
        UpdateLayoutToolbar();
    }

    private void RecordLayoutEdit()
    {
        if (loadingEditor || currentLayout == null) return;
        layoutHistory.Add(new(currentLayout));
        RefreshLayoutChanges();
    }

    private void RecordBehaviorEdit()
    {
        if (loadingEditor || currentLayout == null) return;
        layoutHistory.Add(new(currentLayout, behaviorLayer));
        currentLayout = CaptureLayout();
        UpdateLayoutToolbar();
    }

    private void RefreshLayoutChanges()
    {
        currentLayout = CaptureLayout();
        var saved = savedLayout!;
        changedInputs = currentLayout.Layers.Sum(pair => pair.Value.ChangedInputs(saved.Layers[pair.Key]));
        // An unbound group can still be saved (and reused by the button picker during this edit).
        if (changedInputs == 0 && currentLayout.Layers.Any(pair =>
            pair.Value.Groups.Count != saved.Layers[pair.Key].Groups.Count ||
            pair.Value.Groups.Any(g => g.Value != saved.Layers[pair.Key].Groups.GetValueOrDefault(g.Key))))
            changedInputs = 1;
        // A preset can also replace custom actions, options or the priority of group buttons.
        if (changedInputs == 0 && !ReferenceEquals(currentLayout.Source, saved.Source))
            changedInputs = ReadEditor().ToJson() == host.DisplayProfile.ToJson() ? 0 : 1;
        UpdateLayoutToolbar();
    }

    private void UpdateLayoutToolbar()
    {
        if (loadingEditor || currentLayout == null) return;
        int count = changedInputs;
        if (VisualEditor.HasNameInput)
        {
            var (button, direction) = VisualEditor.NameSource;
            var draft = currentLayout.Layers[editingLayer];
            var baseline = savedLayout!.Layers[editingLayer];
            bool counted = button != null ? draft.ButtonChanged(button, baseline)
                : direction is {} d ? draft.GroupChanged(draft.Left[d.ToString()], baseline.Left[d.ToString()], baseline)
                : draft.GroupChanged(draft.RightGroup, baseline.RightGroup, baseline);
            if (!counted) count++;
        }
        foreach (var (layer, controls) in layerControls)
        {
            var saved = host.DisplayProfile.ControlsFor(layer);
            var left = layer == behaviorLayer ? LeftOnlyCheck.IsChecked == true : controls.OnReturnLeftCenter;
            var button = layer == behaviorLayer ? GroupButtonCenterCheck.IsChecked == true : controls.OnReturnGroupButtonCenter;
            if (left != saved.OnReturnLeftCenter) count++;
            if (button != saved.OnReturnGroupButtonCenter) count++;
            if (RightOnlyGroupId(layer) == (saved.OnReturnRightOnlyGroup ?? host.DisplayProfile.DisabledRightOnlyGroups?.GetValueOrDefault(layer))
                && (controls.OnReturnRightOnlyGroup != null) != (saved.OnReturnRightOnlyGroup != null)) count++;
        }
        LayoutStatus.Text = count == 0 ? "" : $"未保存 {count}件";
        SaveLayoutButton.IsEnabled = count != 0;
        LayoutUndo.IsEnabled = count != 0 && (VisualEditor.HasNameInput || layoutHistory.Count != 0);
    }

    private void LayoutUndo_Click(object sender, RoutedEventArgs e)
    {
        if (VisualEditor.HasNameInput)
        {
            VisualEditor.UndoNameInput();
            return;
        }
        if (layoutHistory.Count == 0) return;
        var edit = layoutHistory[^1];
        layoutHistory.RemoveAt(layoutHistory.Count - 1);
        var previous = edit.Before;
        bool presetChanged = !ReferenceEquals(editing, previous.Source);
        if (presetChanged)
        {
            PopulateEditor(previous.Source);
            editing = previous.Source;
            editingLayer = previous.Layer;
        }
        foreach (var (layer, draft) in previous.Layers)
        {
            var groups = layerSlots[layer];
            groups.Clear();
            groups.AddRange(draft.Groups.Values.Select(row => row with { }));
            foreach (var row in layerButtonRows[layer]) row.Value = draft.Buttons[row.Name];
            foreach (var row in layerLeft[layer]) row.Value = draft.Left[row.Name];
            var controls = layerControls[layer];
            bool restoreBehavior = presetChanged || layer == edit.BehaviorLayer;
            if (restoreBehavior || RightOnlyGroupId(layer) != draft.RightGroup)
            {
                controls.OnReturnRightOnlyGroup = draft.RightEnabled ? draft.RightGroup : null;
                disabledRightOnly.Remove(layer);
                if (!draft.RightEnabled && draft.RightGroup != null) disabledRightOnly[layer] = draft.RightGroup;
            }
            if (restoreBehavior)
            {
                controls.OnReturnLeftCenter = draft.LeftCenter;
                controls.OnReturnGroupButtonCenter = draft.ButtonCenter;
            }
        }
        VisualEditor.RememberedGroups = new(previous.RememberedGroups);
        ConfigureAssignmentEditor();
        if (presetChanged || edit.BehaviorLayer != null) ConfigureBehaviorControls(); else ConfigureRightOnlyControls();
        RefreshLayoutChanges();
    }
}
