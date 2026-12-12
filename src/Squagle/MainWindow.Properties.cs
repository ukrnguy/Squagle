using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Windows.System;

namespace Squagle;

/// <summary>
/// Properties of one selected shape (v0.13 part 3): a chip beside the selection bar with the key values, and a
/// 280 px card on the left of the selection (right-handed) with exact size, angle, style, locks and constraints.
/// Nothing docks: both appear with a selection and leave with it.
/// </summary>
public sealed partial class MainWindow
{
    private Border? _shapeChip;
    private TextBlock? _shapeChipText;
    private Border? _propsPanel;
    private StackPanel? _propsBody;
    private bool _propsOpen;
    private object? _propsBuiltFor;

    private void PlaceShapeChip(double barX, double barY, double barWidth, double barHeight)
    {
        var shape = Surface.SelectedShape;
        if (_shapeChip is null)
        {
            _shapeChipText = new TextBlock { FontSize = 12, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center };
            var button = new Button
            {
                Content = _shapeChipText, Padding = new Thickness(10, 6, 10, 7), CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(0), MinHeight = _tablet ? 40 : 32,
            };
            Neutralize(button);
            ToolTipService.SetToolTip(button, "Exact size, angle, style and locks");
            button.Click += (_, _) => { _propsOpen = !_propsOpen; UpdatePropertiesPanel(); };
            _shapeChip = new Border
            {
                Child = button, Background = B(RaisedColor), BorderBrush = B(OrangeColor), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Visibility = Visibility.Collapsed,
            };
            WheelLayer.Children.Insert(0, _shapeChip);
        }
        string text = shape is null ? "" : ShapeProperties.Chip(shape.Geometry);
        if (shape is null || text.Length == 0)
        {
            _shapeChip.Visibility = Visibility.Collapsed;
            UpdatePropertiesPanel();
            return;
        }
        _shapeChipText!.Text = text;
        _shapeChip.Visibility = Visibility.Visible;
        _shapeChip.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double x = barX + barWidth + 6;
        if (x + _shapeChip.DesiredSize.Width > Stage.ActualWidth - 8) x = Math.Max(8, barX - _shapeChip.DesiredSize.Width - 6);
        Canvas.SetLeft(_shapeChip, x);
        Canvas.SetTop(_shapeChip, barY + (barHeight - _shapeChip.DesiredSize.Height) / 2);
        UpdatePropertiesPanel();
    }

    private void HideShapeChip()
    {
        if (_shapeChip is not null) _shapeChip.Visibility = Visibility.Collapsed;
        if (_propsPanel is not null) _propsPanel.Visibility = Visibility.Collapsed;
    }

    private void UpdatePropertiesPanel()
    {
        var shape = Surface.SelectedShape;
        if (!_propsOpen || shape is null || Surface.SelectionScreenBounds is not { } r)
        {
            if (_propsPanel is not null) _propsPanel.Visibility = Visibility.Collapsed;
            return;
        }
        if (_propsPanel is null)
        {
            _propsBody = new StackPanel { Spacing = 8 };
            _propsPanel = new Border
            {
                Width = 280,
                Child = new ScrollViewer { Content = _propsBody, MaxHeight = 520, HorizontalScrollMode = ScrollMode.Disabled },
                Background = B(RaisedColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(12),
            };
            WheelLayer.Children.Insert(0, _propsPanel);
        }
        // Panning and zooming only move the card; it is rebuilt when the shape itself changes.
        if (!ReferenceEquals(_propsBuiltFor, Surface.SelectionKey) || _propsPanel.Visibility != Visibility.Visible)
        {
            BuildPropertiesBody(shape);
            _propsBuiltFor = Surface.SelectionKey;
        }
        _propsPanel.Visibility = Visibility.Visible;
        _propsPanel.Measure(new Windows.Foundation.Size(280, double.PositiveInfinity));
        double h = Math.Min(_propsPanel.DesiredSize.Height, 560);
        double x = r.X - 280 - 24;
        if (x < 8) x = Math.Min(r.X + r.Width + 24, Stage.ActualWidth - 288);
        Canvas.SetLeft(_propsPanel, Math.Max(8, x));
        Canvas.SetTop(_propsPanel, Math.Clamp(r.Y, 8, Math.Max(8, Stage.ActualHeight - h - 8)));
    }

    private void BuildPropertiesBody(SmartObject shape)
    {
        var body = _propsBody!;
        body.Children.Clear();
        TextBlock Heading(string text) => new()
        {
            Text = text, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(MutedColor), Margin = new Thickness(0, 6, 0, 0),
        };

        var title = new Grid();
        title.Children.Add(new TextBlock
        {
            Text = Registry.Find(shape.Kind)?.Name ?? "Shape", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var close = ChromeButton(new Viewbox { Width = 10, Height = 10, Child = Icon("close", MutedColor) });
        close.Width = 28; close.Height = 28; close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => { _propsOpen = false; _propsBuiltFor = null; UpdatePropertiesPanel(); };
        AutomationProperties.SetName(close, "Close properties");
        title.Children.Add(close);
        body.Children.Add(title);

        var props = ShapeProperties.Of(shape.Geometry);
        if (props.Count > 0) body.Children.Add(Heading("Size"));
        foreach (var p in props) body.Children.Add(ValueRow(p, shape.Locks.Contains(p.Key)));

        body.Children.Add(Heading("Style"));
        body.Children.Add(ColourGrid(c => { Surface.RecolorSelection(c); _propsBuiltFor = null; UpdatePropertiesPanel(); }, Surface.SelectedShapeColor));
        body.Children.Add(WidthRow());
        body.Children.Add(Choices("Line", Enum.GetValues<DashStyle>(), shape.Style.Dash, d => d switch
        {
            DashStyle.CentreLine => "Centre",
            _ => d.ToString(),
        }, d => Surface.SetShapeStyle(shape.Style with { Dash = d })));
        if (shape.Geometry.IsClosed)
            body.Children.Add(Choices("Fill", Enum.GetValues<FillStyle>(), shape.Style.Fill, f => f.ToString(),
                f => Surface.SetShapeStyle(shape.Style with { Fill = f })));

        if (shape.Links.Count > 0)
        {
            body.Children.Add(Heading("Constraints"));
            for (int i = 0; i < shape.Links.Count; i++)
            {
                var l = shape.Links[i];
                string text = l.Kind switch
                {
                    LinkKind.Coincident => $"{PortName(l.Port)} joined to another shape's {PortName(l.OtherPort)}",
                    LinkKind.OnCurve => $"{PortName(l.Port)} on another shape's outline",
                    _ => $"{l.Kind} {l.Value:0.##}",
                };
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                var remove = ChromeButton(new Viewbox { Width = 9, Height = 9, Child = Icon("close", MutedColor) });
                remove.Width = 28; remove.Height = 28;
                int index = i;
                remove.Click += (_, _) => Surface.RemoveShapeLink(index);
                ToolTipService.SetToolTip(remove, "Remove this constraint");
                Grid.SetColumn(remove, 1);
                row.Children.Add(remove);
                body.Children.Add(row);
            }
        }
        body.Children.Add(new TextBlock
        {
            Text = "Type a value with units (12 mm, 1.5 cm, 0.5 in, 3 sq, 30°) and press Enter. A locked value stays fixed when you drag the shape's handles.",
            FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
    }

    private static string PortName(string port) => port switch
    {
        "end0" => "Start", "end1" => "End", "mid" => "middle", "centre" => "centre", "" => "point",
        _ when port.StartsWith('v') => "corner",
        _ when port.StartsWith('m') => "edge middle",
        _ when port.StartsWith("quadrant", StringComparison.Ordinal) => "rim",
        _ => port,
    };

    /// <summary>Label, value box (Enter applies), stepper arrows for the pen, and a lock.</summary>
    private Grid ValueRow(ShapeProp p, bool locked)
    {
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = p.Label, FontSize = 12, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });

        var box = new TextBox { Text = ShapeProperties.Format(p), FontSize = 12, MinWidth = 0 };
        void Apply()
        {
            if (ShapeProperties.Parse(p, box.Text) is { } v)
            {
                box.ClearValue(Control.BorderBrushProperty);
                if (MathF.Abs(v - p.Value) > 1e-3f) Surface.SetShapeValue(p.Key, v);
            }
            else box.BorderBrush = B(C(0xFFFF4D5E));
        }
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Apply(); } };
        box.LostFocus += (_, _) => Apply();
        AutomationProperties.SetName(box, p.Label);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);

        float step = p.Unit == PropUnit.Length ? PageGeometry.DipsPerMm : 5;
        Button Step(string glyph, float delta, int column)
        {
            var b = ChromeButton(new TextBlock { Text = glyph, Foreground = B(TextColor), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
            b.Width = 28; b.Height = 32;
            b.Click += (_, _) =>
            {
                float v = p.Value + delta;
                if (p.Unit == PropUnit.Length && v <= 0) return;
                Surface.SetShapeValue(p.Key, v);
            };
            AutomationProperties.SetName(b, $"{p.Label} {(delta > 0 ? "up" : "down")}");
            Grid.SetColumn(b, column);
            row.Children.Add(b);
            return b;
        }
        Step("−", -step, 2);
        Step("+", step, 3);

        var lockButton = new ToggleButton
        {
            IsChecked = locked, Width = 32, Height = 32, Padding = new Thickness(0),
            Content = new TextBlock { Text = locked ? "🔒" : "🔓", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
        };
        Neutralize(lockButton);
        ToolTipService.SetToolTip(lockButton, locked ? "Locked: stays fixed when you drag handles" : "Lock this value");
        lockButton.Click += (_, _) => Surface.SetShapeLock(p.Key, lockButton.IsChecked == true);
        Grid.SetColumn(lockButton, 4);
        row.Children.Add(lockButton);
        return row;
    }

    private Grid WidthRow()
    {
        var p = new ShapeProp("width", "Line width", PropUnit.Length, Surface.SelectedShapeWidth);
        var row = new Grid { ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = "Line width", FontSize = 12, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
        var box = new TextBox
        {
            Text = $"{p.Value / PenPreset.DipsPerMm:0.0#} mm", FontSize = 12,
        };
        void Apply()
        {
            // Pen widths are nominal millimetres (0.5 mm pen), like the pen presets.
            var t = box.Text.Trim().Replace("mm", "").Trim().Replace(',', '.');
            if (float.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float mm) && mm is >= 0.05f and <= 10f)
            {
                box.ClearValue(Control.BorderBrushProperty);
                float w = mm * PenPreset.DipsPerMm;
                if (MathF.Abs(w - p.Value) > 1e-3f) Surface.SetShapeWidth(w);
            }
            else box.BorderBrush = B(C(0xFFFF4D5E));
        }
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Apply(); } };
        box.LostFocus += (_, _) => Apply();
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    private StackPanel Choices<T>(string label, T[] values, T current, Func<T, string> name, Action<T> pick) where T : struct, Enum
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        row.Children.Add(new TextBlock { Text = label, Width = 72, FontSize = 12, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
        foreach (var v in values)
        {
            bool on = EqualityComparer<T>.Default.Equals(v, current);
            var b = new Button
            {
                Content = new TextBlock { Text = name(v), FontSize = 12, Foreground = B(TextColor) },
                Padding = new Thickness(8, 5, 8, 6), CornerRadius = new CornerRadius(4), MinHeight = 32,
                BorderThickness = new Thickness(on ? 1.5 : 0), BorderBrush = B(OrangeColor),
            };
            Neutralize(b);
            if (on) b.BorderBrush = B(OrangeColor);
            var value = v;
            b.Click += (_, _) => pick(value);
            row.Children.Add(b);
        }
        return row;
    }
}
