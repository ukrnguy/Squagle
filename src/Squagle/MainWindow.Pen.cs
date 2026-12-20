using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Squagle.Controls;
using Windows.Foundation;

namespace Squagle;

/// <summary>The smarter pen's app side (v0.17 part B): the upper button's context tap and firm-press calibration.</summary>
public sealed partial class MainWindow
{
    private MenuFlyout? _convertMenu;

    /// <summary>Upper button tap with a selection: a shape gets its properties, ink gets the convert menu.</summary>
    private void OnUpperButtonTapped(Point at, InkSurface.UpperContext context)
    {
        switch (context)
        {
            case InkSurface.UpperContext.Shape:
                UpdateInspector();
                if (_propsBody?.Children.OfType<Control>().FirstOrDefault(c => c.IsEnabled) is { } first)
                    first.Focus(FocusState.Programmatic);
                break;
            case InkSurface.UpperContext.Ink when _convertMenu is not null:
                _convertMenu.ShowAt(Surface, new FlyoutShowOptions { Position = at });
                break;
            default:
                OpenWheel(at);
                break;
        }
    }

    /// <summary>One minute: write as usual with the hand resting on the screen, and tap with a finger with the pen away.</summary>
    private void StartPalmCalibration()
    {
        ShowNotice("For one minute, write as usual with your hand resting on the screen. With the pen away, tap the screen with one finger a few times.");
        Surface.StartPalmCalibration(size => DispatcherQueue.TryEnqueue(() =>
        {
            if (size is not { } px)
            {
                ShowNotice("Couldn't tell your palm from your fingers this time, so palm size stays as it was. Try again resting more of your hand.");
                return;
            }
            ChangeSettings(x => x with { PalmSize = px });
            ShowNotice($"Palm size set: contacts wider than {px:0} px are treated as a palm.");
        }));
    }

    /// <summary>Press firmly three times anywhere on the page; those peaks set the firm-press threshold.</summary>
    private void StartFirmCalibration()
    {
        ShowNotice("Press firmly three times on the page, as if pressing hard to snap. Nothing is drawn.");
        Surface.StartFirmCalibration(threshold => DispatcherQueue.TryEnqueue(() =>
        {
            if (threshold is not { } t)
            {
                ShowNotice("Those presses weren't clearly firmer than your usual writing. Firm press stays as it was; try again pressing harder.");
                return;
            }
            ChangeSettings(x => x with { FirmPress = t });
            ShowNotice($"Firm press set. A press above {t:0.00} of full pressure snaps a shape at once.");
        }));
    }
}
