using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;

namespace Squagle;

/// <summary>The words, headings and buttons of a panel on the right side.</summary>
public sealed partial class MainWindow
{
    private const double SidePanelWidth = 280;

    private Button PanelAction(string label, Action click, bool main = false, string? name = null)
    {
        var b = new Button
        {
            Content = new TextBlock { Text = label, FontSize = 12, Foreground = B(main ? OnAccentColor : TextColor), TextWrapping = TextWrapping.Wrap },
            Padding = new Thickness(12, 6, 12, 7), MinHeight = _tablet ? 44 : 32, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
        };
        if (!main) Neutralize(b);
        b.Background = B(main ? TextColor : RaisedColor);
        b.BorderBrush = B(LineColor);
        if (main)
            foreach (var state in new[] { "ButtonBackgroundPointerOver", "ButtonBackgroundPressed" }) b.Resources[state] = B(C(0xFFC4C0B9));
        AutomationProperties.SetName(b, name ?? label);
        b.Click += (_, _) => click();
        return b;
    }

    private static TextBlock PanelText(string text, bool muted = false, double size = 12.5) =>
        new() { Text = text, FontSize = size, Foreground = B(muted ? MutedColor : TextColor), TextWrapping = TextWrapping.Wrap };

    private static TextBlock PanelHead(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), Margin = new Thickness(0, 6, 0, 0) };
        AutomationProperties.SetHeadingLevel(t, AutomationHeadingLevel.Level2);
        return t;
    }
}
