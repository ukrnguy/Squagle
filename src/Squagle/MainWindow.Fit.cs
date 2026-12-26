using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Squagle;

/// <summary>Small and upright screens: nothing in the bars overlaps or runs off the edge.</summary>
public sealed partial class MainWindow
{
    /// <summary>Tool buttons keep their full size when they fit; on a narrow window they move closer together.</summary>
    private void FitTools(double fullSize)
    {
        var panels = TopBarGrid.Children.OfType<StackPanel>().ToList();
        var rings = panels.SelectMany(p => p.Children.OfType<Border>())
            .Where(b => _sizedRings.Contains(b) && b.Visibility == Visibility.Visible).ToList();
        if (rings.Count == 0 || TopBarGrid.ActualWidth <= 0) return;
        double full = _tablet ? fullSize + 2 : fullSize;
        double others = 3 * 13 + 8 + _commandField.Width; // dividers, padding and the command field
        double pitch = Math.Min(full, Math.Max(28, Math.Floor((TopBarGrid.ActualWidth - others) / rings.Count)));
        double gap = pitch < full || _tablet ? 1 : 2;
        foreach (var ring in rings)
        {
            ring.Width = pitch - 2 * gap;
            ring.Margin = new Thickness(gap, 0, gap, 0);
        }
    }

    /// <summary>Long notebook and page names end in dots before they reach the day count and the window buttons.</summary>
    private void FitTitle()
    {
        double room = Math.Max(120, TopBarGrid.ActualWidth - 150 - 130 - 60); // window buttons, day count, logo and dot
        _pathLead.MaxWidth = Math.Min(420, room * 0.5);
        _pagePathRun.MaxWidth = Math.Min(360, room * 0.5);
    }

    /// <summary>Status bar: the X, Y and L readouts give way when the keys beside them need the room.</summary>
    private void FitWells(Grid bar, StackPanel wells, StackPanel keys)
    {
        double width = wells.Children.OfType<Border>().Sum(w => ((FrameworkElement)w.Child).Width + 14 + wells.Spacing); // 14: a well's padding and edge
        bar.SizeChanged += (_, _) =>
        {
            double free = bar.ActualWidth - 14 - _scaleText.DesiredSize.Width - keys.DesiredSize.Width - 24;
            wells.Visibility = free >= width ? Visibility.Visible : Visibility.Collapsed;
        };
    }
}
