using System.Windows;
using System.Windows.Controls;

namespace DualStick.Windows;

// Both controller views reserve the same header, diagram area and inspector column.
internal sealed class ControllerPageGrid : Grid
{
    public ControllerPageGrid()
    {
        Margin = new Thickness(20, 0, 20, 9);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        RowDefinitions.Add(new RowDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.22, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        ColumnDefinitions.Add(new ColumnDefinition());
    }
}
