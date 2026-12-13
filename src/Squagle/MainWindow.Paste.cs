using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Streams;

namespace Squagle;

/// <summary>
/// Pen paste (v0.14): in tablet mode there is no Ctrl V, so when the clipboard gets a new picture (for example
/// after Win Shift S) a "Paste picture" chip shows at the top centre of the page for 8 seconds, with a thumbnail.
/// Tap it with the pen, then tap where the picture goes.
/// </summary>
public sealed partial class MainWindow
{
    private Border? _pasteChip;
    private Image? _pasteThumb;
    private byte[]? _clipPicture;
    private long _clipHash;
    private bool _clipCheckPending;
    private readonly DispatcherTimer _pasteTimer = new() { Interval = TimeSpan.FromSeconds(8) };

    private void InitPasteChip()
    {
        try
        {
            Clipboard.ContentChanged += (_, _) => DispatcherQueue.TryEnqueue(() => _ = CheckClipboardAsync());
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Clipboard watch unavailable: " + ex.Message);
        }
        // A snip returns focus to the window, which is also when a change can be read.
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated && !_clipCheckPending)
                _ = CheckClipboardAsync();
        };
        _pasteTimer.Tick += (_, _) => HidePasteChip();
        // Whatever is on the clipboard at start is not new.
        _ = CheckClipboardAsync(remember: true);
    }

    private async Task CheckClipboardAsync(bool remember = false)
    {
        _clipCheckPending = true;
        try
        {
            var content = Clipboard.GetContent();
            if (!content.Contains(StandardDataFormats.Bitmap)) return;
            var reference = await content.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var bytes = new byte[stream.Size];
            await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            long hash = Hash(bytes);
            if (hash == _clipHash) return;
            _clipHash = hash;
            if (remember) return;
            _clipPicture = bytes;
            await ShowPasteChipAsync(bytes);
        }
        catch (Exception ex)
        {
            // The clipboard is often locked by another app for a moment; the next change tries again.
            Surface.Diagnostics.Log("Clipboard check: " + ex.Message);
        }
        finally
        {
            _clipCheckPending = false;
        }
    }

    private static long Hash(byte[] bytes)
    {
        // Length plus a sample of the bytes: enough to tell one snip from the next.
        long h = bytes.Length;
        int step = Math.Max(1, bytes.Length / 4096);
        for (int i = 0; i < bytes.Length; i += step) h = h * 31 + bytes[i];
        return h;
    }

    private async Task ShowPasteChipAsync(byte[] bytes)
    {
        if (_pasteChip is null)
        {
            _pasteThumb = new Image { Height = 36, MaxWidth = 72, Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(new Border { Child = _pasteThumb, BorderBrush = B(LineColor), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) });
            row.Children.Add(new TextBlock { Text = "Paste picture", FontSize = 13, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
            var paste = new Button { Content = row, Padding = new Thickness(8, 6, 12, 6), MinHeight = _tablet ? 48 : 44, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(0) };
            Neutralize(paste);
            paste.Click += (_, _) => StartPastePlacement();
            AutomationProperties.SetName(paste, "Paste picture: tap, then tap where it goes");
            ToolTipService.SetToolTip(paste, "Tap, then tap where the picture goes");
            var close = ChromeButton(new Viewbox { Width = 10, Height = 10, Child = Icon("close", MutedColor) });
            close.Width = 36; close.Height = 36;
            close.Click += (_, _) => HidePasteChip();
            AutomationProperties.SetName(close, "Dismiss");
            var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            chipRow.Children.Add(paste);
            chipRow.Children.Add(close);
            _pasteChip = RaisedPanel(chipRow, new Thickness(2), Visibility.Collapsed);
            _pasteChip.HorizontalAlignment = HorizontalAlignment.Center;
            _pasteChip.VerticalAlignment = VerticalAlignment.Top;
            _pasteChip.Margin = new Thickness(0, 12, 0, 0);
            Stage.Children.Add(_pasteChip);
        }
        try
        {
            var bitmap = new BitmapImage();
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            await bitmap.SetSourceAsync(stream);
            _pasteThumb!.Source = bitmap;
        }
        catch (Exception ex)
        {
            Surface.Diagnostics.Log("Paste thumbnail: " + ex.Message);
        }
        AnimateIn(_pasteChip, -6);
        _pasteTimer.Stop();
        _pasteTimer.Start();
        Surface.Diagnostics.Log($"Clipboard picture: {bytes.Length / 1024} KB, Paste picture chip shown");
    }

    private void HidePasteChip()
    {
        _pasteTimer.Stop();
        if (_pasteChip is not null && _pasteChip.Visibility == Visibility.Visible) AnimateOut(_pasteChip, -6);
    }

    private void StartPastePlacement()
    {
        HidePasteChip();
        if (_clipPicture is not { } bytes) return;
        ShowNotice("Tap where the picture goes");
        Surface.PlaceNextTap = world => _ = Surface.InsertPictureAsync(bytes, world);
    }
}
