using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DualStick.Windows;

public partial class AssignmentSearch : UserControl
{
    public static readonly DependencyProperty PanelProperty = DependencyProperty.RegisterAttached(
        "Panel", typeof(AssignmentSearch), typeof(AssignmentSearch));
    public static AssignmentSearch? GetPanel(DependencyObject target) => (AssignmentSearch?)target.GetValue(PanelProperty);
    public static void SetPanel(DependencyObject target, AssignmentSearch value) => target.SetValue(PanelProperty, value);

    private readonly ComboBox owner;
    private static readonly CompareInfo Japanese = CultureInfo.GetCultureInfo("ja-JP").CompareInfo;

    internal AssignmentSearch(ComboBox owner)
    {
        this.owner = owner;
        InitializeComponent();
        SetPanel(owner, this);
        owner.IsTextSearchEnabled = false;
        owner.DropDownOpened += (_, _) =>
        {
            Width = Math.Max(210, owner.ActualWidth - 2);
            Query.Clear();
            ShowMatches();
            // The native ComboBox queues focus on its selected item as it opens.
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
            {
                if (owner.IsDropDownOpen) Query.Focus();
            });
        };
    }

    private void Query_Changed(object sender, TextChangedEventArgs e) => ShowMatches();

    private void ShowMatches()
    {
        var terms = Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;
        var matches = owner.Items.Cast<Choice>().Where(choice => terms.All(term =>
            Japanese.IndexOf(choice.MenuLabel, term, options) >= 0 || Japanese.IndexOf(choice.Id, term, options) >= 0)).ToArray();
        Results.ItemsSource = matches;
        Results.SelectedItem = terms.Length == 0 ? owner.SelectedItem : null;
        if (Results.SelectedIndex < 0 && matches.Length > 0) Results.SelectedIndex = 0;
        if (Results.SelectedItem != null) Results.ScrollIntoView(Results.SelectedItem);
    }

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up)
        {
            if (Results.HasItems)
            {
                Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
                Results.ScrollIntoView(Results.SelectedItem);
            }
        }
        else if (e.Key == Key.Enter) Choose(Results.SelectedItem as Choice);
        else if (e.Key == Key.Escape) owner.IsDropDownOpen = false;
        else return;
        e.Handled = true;
    }

    private void Result_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(Results, source) is ListBoxItem { Content: Choice choice })
        {
            Choose(choice);
            e.Handled = true;
        }
    }

    private void Choose(Choice? choice)
    {
        if (choice == null) return;
        owner.IsDropDownOpen = false;
        owner.Focus();
        owner.SelectedItem = choice;
    }
}
