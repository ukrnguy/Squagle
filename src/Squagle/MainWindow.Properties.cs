using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Squagle.Ink;
using Squagle.Objects;
using Squagle.Pages;
using Squagle.Precision;
using Windows.System;

namespace Squagle;

/// <summary>
/// The Inspector (v0.14): docked on the right edge, 264 px, sliding in over the canvas when a shape is selected
/// and out when the selection ends (inking clears it). It overlays rather than resizes the page, so the drawing
/// never jumps. Section titles in small caps; labels grey on the left, values right-aligned in monospace.
/// </summary>
public sealed partial class MainWindow
{
    private const double InspectorWidth = 264;
    private Border? _inspector;
    private StackPanel? _propsBody;
    private object? _propsBuiltFor;
    private enum ArrowEnds { None = 0, Start = 1, End = 2, Both = 3 }
    private enum LineRole { Drawing, Construction }
    private bool _inspectorShown;

    private void UpdateInspector()
    {
        var shape = Surface.SelectedShape;
        if (shape is null || Surface.SelectionScreenBounds is null)
        {
            HideInspector();
            return;
        }
        if (_inspector is null)
        {
            _propsBody = new StackPanel { Spacing = 6 };
            _inspector = new Border
            {
                Width = InspectorWidth,
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new ScrollViewer { Content = _propsBody, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
                Background = B(BarColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1, 0, 0, 0),
                Padding = new Thickness(12, 8, 12, 12),
                Visibility = Visibility.Collapsed,
            };
            // Above the page, below the wheel and chips.
            Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _inspector);
        }
        // Panning and zooming leave it alone; it is rebuilt only when the shape itself changes.
        if (!ReferenceEquals(_propsBuiltFor, Surface.SelectionKey) || !_inspectorShown)
        {
            BuildPropertiesBody(shape);
            _propsBuiltFor = Surface.SelectionKey;
        }
        if (!_inspectorShown) SlideInspector(true);
    }

    private void HideInspector()
    {
        _propsBuiltFor = null;
        if (_inspector is null || !_inspectorShown) return;
        SlideInspector(false);
    }

    /// <summary>Slides in from its own edge over 120 ms, ease-out; instant when motion is off.</summary>
    private void SlideInspector(bool show)
    {
        var panel = _inspector!;
        _inspectorShown = show;
        var duration = TimeSpan.FromMilliseconds(120);
        if (show)
        {
            panel.Visibility = Visibility.Visible;
            if (!_effectsOn) { panel.TranslationTransition = null; panel.Translation = System.Numerics.Vector3.Zero; return; }
            panel.TranslationTransition = null;
            panel.Translation = new System.Numerics.Vector3((float)InspectorWidth, 0, 0);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                panel.TranslationTransition = new Microsoft.UI.Xaml.Vector3Transition { Duration = duration };
                panel.Translation = System.Numerics.Vector3.Zero;
            });
        }
        else
        {
            if (!_effectsOn) { panel.Visibility = Visibility.Collapsed; return; }
            panel.TranslationTransition = new Microsoft.UI.Xaml.Vector3Transition { Duration = duration };
            panel.Translation = new System.Numerics.Vector3((float)InspectorWidth, 0, 0);
            var timer = new DispatcherTimer { Interval = duration };
            timer.Tick += (_, _) => { timer.Stop(); if (!_inspectorShown) panel.Visibility = Visibility.Collapsed; };
            timer.Start();
        }
    }

    private void BuildPropertiesBody(SmartObject shape)
    {
        var body = _propsBody!;
        body.Children.Clear();
        // v2: numbered callouts in a fixed order (01 Geometry, 02 Style, 03 Constraints), with a leader line
        // running to the panel edge, on a header band one step above the chrome.
        FrameworkElement Heading(int number, string text)
        {
            var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 5, 0, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new TextBlock { Text = number.ToString("00", System.Globalization.CultureInfo.InvariantCulture), FontFamily = MonoFont, FontSize = 11, Foreground = B(OrangeColor), VerticalAlignment = VerticalAlignment.Center });
            var caps = SmallCaps(text);
            caps.Margin = new Thickness(0);
            caps.Foreground = B(TextColor);
            caps.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(caps, 1);
            row.Children.Add(caps);
            var leader = new Border { Height = 1, Background = B(LineColor), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(leader, 2);
            row.Children.Add(leader);
            return new Border { Background = B(HeaderColor), Margin = new Thickness(-12, 10, -12, 4), Padding = new Thickness(12, 0, 0, 0), Child = row };
        }

        var title = new Grid { Height = 32 };
        title.Children.Add(new TextBlock
        {
            Text = shape.Curve is { } tc ? Curves.Name(tc.Family) : Registry.Find(shape.Kind)?.Name ?? "Shape", FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor),
            VerticalAlignment = VerticalAlignment.Center,
        });
        var close = ChromeButton(new Viewbox { Width = 10, Height = 10, Child = Icon("close", MutedColor) });
        close.Width = 28; close.Height = 28; close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => Surface.ClearSelection();
        AutomationProperties.SetName(close, "Close the Inspector and clear the selection");
        title.Children.Add(close);
        body.Children.Add(title);

        if (shape.Graph is not null || shape.Curve is not null)
        {
            // Graphs and curves have no outline to type in: 02 Style, then their own 05 section (fixed order).
            body.Children.Add(Heading(2, "Style"));
            body.Children.Add(ColourGrid(c => { Surface.RecolorSelection(c); _propsBuiltFor = null; UpdateInspector(); }, Surface.SelectedShapeColor));
            body.Children.Add(WidthRow());
            string help;
            if (shape.Graph is { } graph)
            {
                body.Children.Add(Heading(5, "Graph"));
                var step = (TickStep)Math.Clamp((int)MathF.Round(MathF.Log2(graph.Tick / PageGeometry.GridSpacing)), 0, 2);
                body.Children.Add(Choices("Ticks", Enum.GetValues<TickStep>(), step, t => t switch { TickStep.Mm5 => "5 mm", TickStep.Mm10 => "10 mm", _ => "20 mm" },
                    t => Surface.SetGraph(graph with { Tick = PageGeometry.GridSpacing * (1 << (int)t) })));
                if (graph.Axes != GraphAxes.ThreeAxis)
                    body.Children.Add(Choices("Grid", Enum.GetValues<GridLines>(), graph.Grid ? GridLines.On : GridLines.Off, g => g.ToString(),
                        g => Surface.SetGraph(graph with { Grid = g == GridLines.On })));
                help = "Drag an arrow tip to lengthen or shorten its axis; drag the origin to move the graph. Line width stays the same at any size. Draw a curve inside it and hold to snap it to a function.";
            }
            else
            {
                var curve = Surface.SelectedCurve!;
                body.Children.Add(Choices("Line", Enum.GetValues<DashStyle>(), shape.Style.Dash, d => d == DashStyle.CentreLine ? "Centre" : d.ToString(),
                    d => Surface.SetShapeStyle(shape.Style with { Dash = d })));
                body.Children.Add(Heading(5, "Curve"));
                body.Children.Add(Choices("Family", Enum.GetValues<CurveFamily>(), curve.Family, f => f switch
                {
                    CurveFamily.Quadratic => "x²", CurveFamily.Cubic => "x³", CurveFamily.Exponential => "eˣ", CurveFamily.Sine => "sin", _ => "Line",
                }, f => Surface.SetCurve(Curves.Refit(curve, f))));
                body.Children.Add(new TextBlock
                {
                    Text = Curves.Equation(curve), FontFamily = MonoFont, FontSize = 12, Foreground = B(YellowColor),
                    TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 2), IsTextSelectionEnabled = true,
                });
                var (gradeName, gradeValue) = Curves.Grade(curve);
                body.Children.Add(new TextBlock
                {
                    Text = $"{gradeName}: {Curves.Sig3(gradeValue)}   x from {Curves.Sig3(curve.X0)} to {Curves.Sig3(curve.X1)}",
                    FontFamily = MonoFont, FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap,
                });
                help = "Drag the middle handle to change the grade; drag the end handles to change the span. Units are graph ticks. Tangent and Area are on the chip.";
            }
            body.Children.Add(new TextBlock
            {
                Text = help, FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }

        bool merged = shape.Kind == SmartObject.MergedKind;
        var props = merged ? new List<ShapeProp>() : ShapeProperties.Of(shape.Geometry);
        if (props.Count > 0) body.Children.Add(Heading(1, "Geometry"));
        foreach (var p in props) body.Children.Add(ValueRow(p, shape.Locks.Contains(p.Key)));

        body.Children.Add(Heading(2, "Style"));
        body.Children.Add(ColourGrid(c => { Surface.RecolorSelection(c); _propsBuiltFor = null; UpdateInspector(); }, Surface.SelectedShapeColor));
        body.Children.Add(WidthRow());
        body.Children.Add(Choices("Line", Enum.GetValues<DashStyle>(), shape.Style.Dash, d => d switch
        {
            DashStyle.CentreLine => "Centre",
            _ => d.ToString(),
        }, d => Surface.SetShapeStyle(shape.Style with { Dash = d })));
        if (shape.Geometry.IsClosed)
            body.Children.Add(Choices("Fill", Enum.GetValues<FillStyle>(), shape.Style.Fill, f => f.ToString(),
                f => Surface.SetShapeStyle(shape.Style with { Fill = f })));
        else
            body.Children.Add(Choices("Arrows", Enum.GetValues<ArrowEnds>(), (ArrowEnds)((shape.Style.ArrowStart ? 1 : 0) | (shape.Style.ArrowEnd ? 2 : 0)),
                a => a.ToString(),
                a => Surface.SetShapeStyle(shape.Style with { ArrowStart = ((int)a & 1) != 0, ArrowEnd = ((int)a & 2) != 0 })));
        body.Children.Add(Choices("Kind", Enum.GetValues<LineRole>(), shape.Style.Construction ? LineRole.Construction : LineRole.Drawing,
            r => r.ToString(), r => Surface.SetShapeStyle(shape.Style with { Construction = r == LineRole.Construction })));

        if (shape.Links.Count > 0)
        {
            body.Children.Add(Heading(3, "Constraints"));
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
                row.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = B(C(0xFF3B83BD)), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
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
        if (merged)
        {
            // 04 Section: what a merged outline is usually made for (cross-sections), read straight off it.
            body.Children.Add(Heading(4, "Section"));
            var (area, centroid) = Booleans.Section(shape.Geometry);
            double mm = PageGeometry.DipsPerMm;
            foreach (var (label, value) in new[]
            {
                ("Area", Curves.Sig3(area / (mm * mm)) + " mm²"),
                ("Centroid X", Curves.Sig3(centroid.X / mm) + " mm"),
                ("Centroid Y", Curves.Sig3(centroid.Y / mm) + " mm"),
            })
            {
                var row = new Grid { Height = 26 };
                row.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = value, FontFamily = MonoFont, FontSize = 12, Foreground = B(TextColor), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center });
                body.Children.Add(row);
            }
            body.Children.Add(new TextBlock
            {
                Text = "A merged outline keeps its holes. Move, turn or scale it with the selection frame; Ctrl Z undoes the merge.",
                FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
            });
            return;
        }
        body.Children.Add(new TextBlock
        {
            Text = "Type a value with units (12 mm, 1.5 cm, 0.5 in, 3 sq, 30°) and press Enter, or use − and +. A locked value stays fixed when you drag the shape's handles.",
            FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        });
    }

    private enum TickStep { Mm5, Mm10, Mm20 }
    private enum GridLines { Off, On }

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
        var row = new Grid { ColumnSpacing = 2 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(new TextBlock { Text = p.Label, FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

        var box = ValueBox(ShapeProperties.Format(p), locked ? HatchBrush() : null);
        void Apply()
        {
            if (ShapeProperties.Parse(p, box.Text) is { } v)
            {
                box.ClearValue(Control.BorderBrushProperty);
                if (MathF.Abs(v - p.Value) > 1e-3f) Surface.SetShapeValue(p.Key, v);
            }
            else box.BorderBrush = B(C(0xFFCC3A30));
        }
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Apply(); } };
        box.LostFocus += (_, _) => Apply();
        AttachInkEntry(box, ShapeVariables, text => { box.Text = text; Apply(); });
        AutomationProperties.SetName(box, p.Label);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);

        float step = p.Unit == PropUnit.Length ? PageGeometry.DipsPerMm : 5;
        Button Step(string glyph, float delta, int column)
        {
            var b = ChromeButton(new TextBlock { Text = glyph, Foreground = B(TextColor), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center });
            b.Width = 26; b.Height = 32;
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
            IsChecked = locked, Width = 28, Height = 32, Padding = new Thickness(0),
            Content = new Viewbox { Width = 14, Height = 14, Child = Icon(locked ? "lock" : "unlock", locked ? YellowColor : MutedColor) },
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
        var row = new Grid { ColumnSpacing = 2 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = "Width", FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center });
        var box = ValueBox($"{p.Value / PenPreset.DipsPerMm:0.0#} mm");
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
            else box.BorderBrush = B(C(0xFFCC3A30));
        }
        box.KeyDown += (_, e) => { if (e.Key == VirtualKey.Enter) { e.Handled = true; Apply(); } };
        box.LostFocus += (_, _) => Apply();
        AttachInkEntry(box, () => new Dictionary<string, double>(), text => { box.Text = text; Apply(); });
        Grid.SetColumn(box, 1);
        row.Children.Add(box);
        return row;
    }

    private StackPanel Choices<T>(string label, T[] values, T current, Func<T, string> name, Action<T> pick) where T : struct, Enum
    {
        var outer = new StackPanel { Spacing = 2 };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        outer.Children.Add(new TextBlock { Text = label, Width = 64, FontSize = 12, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center });
        foreach (var v in values)
        {
            bool on = EqualityComparer<T>.Default.Equals(v, current);
            var b = new Button
            {
                Content = new TextBlock { Text = name(v), FontSize = 11.5, Foreground = B(on ? YellowColor : TextColor) },
                Padding = new Thickness(6, 5, 6, 6), CornerRadius = new CornerRadius(4), MinHeight = 32,
                BorderThickness = new Thickness(on ? 1 : 0), BorderBrush = B(YellowColor),
            };
            Neutralize(b);
            if (on) b.BorderBrush = B(YellowColor);
            var value = v;
            b.Click += (_, _) => pick(value);
            row.Children.Add(b);
        }
        outer.Children.Add(row);
        return outer;
    }

    /// <summary>
    /// The selected shape's values by name for written expressions (L/2, 2R): full labels and their first
    /// letters, in the field's units (mm and degrees).
    /// </summary>
    private IReadOnlyDictionary<string, double> ShapeVariables()
    {
        var vars = new Dictionary<string, double>();
        if (Surface.SelectedShape is not { } shape) return vars;
        foreach (var p in ShapeProperties.Of(shape.Geometry))
        {
            double v = p.Unit == PropUnit.Length ? p.Value / PageGeometry.DipsPerMm : p.Value;
            vars.TryAdd(p.Label.Replace(" ", ""), v);
            vars.TryAdd(char.ToUpperInvariant(p.Label[0]).ToString(), v);
        }
        return vars;
    }

    /// <summary>A number field: inset, monospace, right-aligned, as values read in CAD tools.</summary>
    /// <summary>v2: a held (locked) value's well shows 45° hatching, the drafting sign for fixed.</summary>
    private static Brush HatchBrush()
    {
        var brush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Windows.Foundation.Point(0, 0),
            EndPoint = new Windows.Foundation.Point(4, 4),
            SpreadMethod = GradientSpreadMethod.Repeat,
        };
        brush.GradientStops.Add(new GradientStop { Color = InsetColor, Offset = 0 });
        brush.GradientStops.Add(new GradientStop { Color = InsetColor, Offset = 0.7 });
        brush.GradientStops.Add(new GradientStop { Color = C(0xFF2A2724), Offset = 0.7 });
        brush.GradientStops.Add(new GradientStop { Color = C(0xFF2A2724), Offset = 1 });
        return brush;
    }

    private static TextBox ValueBox(string text, Brush? background = null)
    {
        var box = new TextBox
        {
            Text = text, FontSize = 11.5, FontFamily = MonoFont, MinWidth = 0, MinHeight = 30, TextAlignment = TextAlignment.Right,
            Padding = new Thickness(6, 5, 6, 5), CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
        };
        Brush inset = background ?? B(InsetColor);
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            box.Resources[key] = inset;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver" })
            box.Resources[key] = B(LineColor);
        box.Resources["TextControlBorderBrushFocused"] = B(YellowColor);
        box.Background = inset;
        box.BorderBrush = B(LineColor);
        return box;
    }
}
