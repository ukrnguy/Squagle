using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Controls;
using Squagle.Ink;
using Squagle.Precision;

namespace Squagle;

/// <summary>
/// Handwritten numbers in fields (v0.14): tapping a number field with the pen (or a finger) opens a small ink
/// box in place instead of the on-screen keyboard. Write the value; after a short pause it is read (digits,
/// decimal point, minus, a unit, or an expression such as L/2) and shown; tap the tick to enter it.
/// The mouse and keyboard still type into the field as before.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// Makes a value field pen-friendly. The field stays read-only (so Windows never opens the keyboard) until
    /// the mouse clicks it or the keyboard tabs into it.
    /// </summary>
    private void AttachInkEntry(TextBox box, Func<IReadOnlyDictionary<string, double>> vars, Action<string> commit)
    {
        box.IsReadOnly = true;
        box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.Pointer.PointerDeviceType == PointerDeviceType.Mouse)
            {
                box.IsReadOnly = false;
                return;
            }
            e.Handled = true;
            OpenInkPad(box, vars(), commit);
        }), true);
        box.GotFocus += (_, _) => { if (box.FocusState == FocusState.Keyboard) box.IsReadOnly = false; };
        box.LostFocus += (_, _) => box.IsReadOnly = true;
        ToolTipService.SetToolTip(box, "Tap with the pen to write a value (12.5, 3 cm, L/2); click to type");
    }

    private void OpenInkPad(FrameworkElement anchor, IReadOnlyDictionary<string, double> vars, Action<string> commit)
    {
        const double W = 248, H = 96;
        var strokes = new List<Stroke>();
        var canvas = new Canvas { Width = W, Height = H, Background = B(InsetColor) };
        canvas.Children.Add(new Line { X1 = 12, X2 = W - 12, Y1 = H * 0.72, Y2 = H * 0.72, Stroke = B(LineColor), StrokeThickness = 1 });
        var frame = new Border { Child = canvas, BorderBrush = B(LineColor), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        var preview = new TextBlock { FontFamily = MonoFont, FontSize = 13, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center, Text = "Write a value", TextTrimming = TextTrimming.CharacterEllipsis };
        string? result = null;

        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        var presenter = new Style(typeof(FlyoutPresenter));
        presenter.Setters.Add(new Setter(Control.BackgroundProperty, B(RaisedColor)));
        presenter.Setters.Add(new Setter(Control.BorderBrushProperty, B(LineColor)));
        presenter.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8)));
        flyout.FlyoutPresenterStyle = presenter;

        Button PadButton(string icon, string tip, Action click)
        {
            var b = ChromeButton(Icon(icon, TextColor));
            b.Width = 40; b.Height = 40;
            b.Click += (_, _) => click();
            ToolTipService.SetToolTip(b, tip);
            AutomationProperties.SetName(b, tip);
            return b;
        }
        var readTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        async Task ReadAsync()
        {
            readTimer.Stop();
            if (strokes.Count == 0) { preview.Text = "Write a value"; result = null; return; }
            string raw;
            try { raw = await InkSurface.RecognizeTextAsync(strokes.ToList()); }
            catch (Exception ex) { preview.Text = "Couldn't read: " + ex.Message; return; }
            string clean = NumberInk.Clean(raw.Replace('\n', ' '));
            if (NumberInk.Read(clean, vars) is { } v)
            {
                result = v.Value.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) + (v.Unit.Length > 0 ? " " + v.Unit : "");
                preview.Text = clean == result ? result : $"{clean} = {result}";
                preview.Foreground = B(TextColor);
            }
            else
            {
                result = null;
                preview.Text = $"\"{clean}\"? Write it again";
                preview.Foreground = B(C(0xFFCC3A30));
            }
            Surface.Diagnostics.Log($"Ink number: read \"{raw}\" as {result ?? "nothing"}");
        }
        readTimer.Tick += (_, _) => _ = ReadAsync();
        void Clear()
        {
            strokes.Clear();
            while (canvas.Children.Count > 1) canvas.Children.RemoveAt(1);
            result = null;
            preview.Text = "Write a value";
            preview.Foreground = B(MutedColor);
        }
        async void Enter()
        {
            if (readTimer.IsEnabled || result is null) await ReadAsync();
            if (result is null) return;
            flyout.Hide();
            commit(result);
        }

        // Ink capture: pen, finger or mouse all write here.
        Stroke? current = null;
        Polyline? line = null;
        canvas.PointerPressed += (_, e) =>
        {
            var p = e.GetCurrentPoint(canvas);
            canvas.CapturePointer(e.Pointer);
            current = new Stroke(0xFFE8E6E1, 2f, false);
            current.Add(new InkPoint((float)p.Position.X, (float)p.Position.Y, p.Properties.Pressure));
            line = new Polyline { Stroke = B(TextColor), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            line.Points.Add(p.Position);
            canvas.Children.Add(line);
            readTimer.Stop();
            e.Handled = true;
        };
        canvas.PointerMoved += (_, e) =>
        {
            if (current is null || line is null) return;
            foreach (var p in e.GetIntermediatePoints(canvas).Reverse())
            {
                current.Add(new InkPoint((float)p.Position.X, (float)p.Position.Y, p.Properties.Pressure));
                line.Points.Add(p.Position);
            }
            e.Handled = true;
        };
        void End()
        {
            if (current is null) return;
            strokes.Add(current);
            current = null;
            line = null;
            readTimer.Start();
        }
        canvas.PointerReleased += (_, e) => { canvas.ReleasePointerCapture(e.Pointer); End(); e.Handled = true; };
        canvas.PointerCaptureLost += (_, _) => End();

        var bottom = new Grid { ColumnSpacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.Children.Add(preview);
        var clear = PadButton("delete", "Clear", Clear);
        Grid.SetColumn(clear, 1);
        bottom.Children.Add(clear);
        var ok = PadButton("check", "Enter this value", Enter);
        Grid.SetColumn(ok, 2);
        bottom.Children.Add(ok);

        var hint = vars.Count > 0 ? "Names you can use: " + string.Join(", ", vars.Keys.Where(k => k.Length == 1)) : "";
        var panel = new StackPanel { Width = W + 2 };
        panel.Children.Add(frame);
        panel.Children.Add(bottom);
        if (hint.Length > 0) panel.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = B(MutedColor), Margin = new Thickness(2, 2, 0, 0) });
        flyout.Content = panel;
        flyout.Closed += (_, _) => readTimer.Stop();
        flyout.ShowAt(anchor);
    }
}
