using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Squagle.Ink;
using Windows.UI;

namespace Squagle;

/// <summary>
/// Favourite pens (v0.13 part 3): 8 presets saved in settings, the first 3 in the writing ribbon and all 8 on the
/// tool wheel's outer ring. Right-click or long-press any pen to edit it: colour (12 quick colours, custom colours),
/// width in mm and how much pressure varies the line.
/// </summary>
public sealed partial class MainWindow
{
    private readonly List<(Button Button, int Index)> _penButtons = new();

    private static Grid PenSwatchFor(PenPreset pen) => PenSwatch(C(pen.Color), Math.Clamp(2 + pen.Width * 1.2, 3, 10));

    private string PenLabel(int i) => $"{_settings.Pens[i].Name}{(i == 0 ? " (P)" : "")}. Right-click or long-press to edit";

    private void TrackPenButton(Button button, int index)
    {
        _penButtons.Add((button, index));
        AutomationProperties.SetName(button, _settings.Pens[index].Name);
        button.RightTapped += (_, e) => { e.Handled = true; ShowPresetEditor(button, index); };
        button.IsHoldingEnabled = true;
        button.Holding += (_, e) =>
        {
            if (e.HoldingState != Microsoft.UI.Input.HoldingState.Started) return;
            e.Handled = true;
            ShowPresetEditor(button, index);
        };
    }

    /// <summary>After the presets change: new swatches and names, and the active pen picks up its new settings.</summary>
    private void RefreshPens()
    {
        var pens = _settings.Pens;
        foreach (var (button, i) in _penButtons)
        {
            button.Content = PenSwatchFor(pens[i]);
            AutomationProperties.SetName(button, pens[i].Name);
            ToolTipService.SetToolTip(button, PenLabel(i));
        }
        if (ActivePenIndex() is int active) Surface.Pen = pens[active];
    }

    private int? ActivePenIndex()
    {
        if (_activeTool.StartsWith("pen-", StringComparison.Ordinal) && int.TryParse(_activeTool[4..], out int a)) return a;
        if (_activeTool.StartsWith("fav-", StringComparison.Ordinal) && int.TryParse(_activeTool[4..], out int b)) return b;
        return null;
    }

    private void SelectFavorite(int i)
    {
        if (i < 3) { SelectTool($"pen-{i}"); return; }
        _activeTool = $"fav-{i}";
        Surface.Tool = InkTool.Pen;
        Surface.Pen = _settings.Pens[i];
        UpdateToolVisuals();
        CloseWheel();
    }

    /// <summary>The wheel's outer ring: all 8 favourites, clockwise from the top.</summary>
    private void AddFavoriteRing(Grid wheel, double c)
    {
        double radius = 136, size = 38;
        for (int i = 0; i < Palette.FavoriteCount; i++)
        {
            double angle = -Math.PI / 2 + (i + 0.5) * 2 * Math.PI / Palette.FavoriteCount;
            var button = ChromeButton(PenSwatchFor(_settings.Pens[i]));
            button.Width = size;
            button.Height = size;
            button.CornerRadius = new CornerRadius(size / 2);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.VerticalAlignment = VerticalAlignment.Top;
            button.Margin = new Thickness(c + radius * Math.Cos(angle) - size / 2, c + radius * Math.Sin(angle) - size / 2, 0, 0);
            ToolTipService.SetToolTip(button, PenLabel(i));
            int index = i;
            button.Click += (_, _) => SelectFavorite(index);
            TrackPenButton(button, i);
            _wheelButtons.Add((button, i < 3 ? $"pen-{i}" : $"fav-{i}"));
            wheel.Children.Add(button);
        }
    }

    // ---------------------------------------------------------------- colours

    /// <summary>12 quick colours in two rows, then the saved custom colours; <paramref name="pick"/> gets the one tapped.</summary>
    private FrameworkElement ColourGrid(Action<uint> pick, uint? current = null)
    {
        var panel = new StackPanel { Spacing = 4 };
        void Row(IEnumerable<(string Name, uint Color)> colours)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var (name, color) in colours)
            {
                bool on = current is { } cur && (cur & 0xFFFFFF) == (color & 0xFFFFFF);
                var dot = new Button
                {
                    Width = 34, Height = 34, Padding = new Thickness(0), CornerRadius = new CornerRadius(17),
                    BorderThickness = new Thickness(on ? 2 : 0), BorderBrush = B(OrangeColor),
                    Content = new Ellipse { Width = 18, Height = 18, Fill = B(C(color)) },
                };
                Neutralize(dot);
                if (on) dot.BorderBrush = B(OrangeColor);
                ToolTipService.SetToolTip(dot, name);
                AutomationProperties.SetName(dot, name);
                dot.Click += (_, _) => pick(color);
                row.Children.Add(dot);
            }
            panel.Children.Add(row);
        }
        Row(Palette.Quick.Take(6));
        Row(Palette.Quick.Skip(6));
        var custom = _settings.CustomColors.Select(c => (Palette.ToHex(c), c)).ToList();
        for (int i = 0; i < custom.Count; i += 8) Row(custom.Skip(i).Take(8));
        return panel;
    }

    private void SaveCustomColour(uint color)
    {
        var list = new[] { color }.Concat(_settings.CustomColors.Where(c => c != color)).Take(16).ToList();
        SaveSettings(_settings with { CustomColors = list });
    }

    // ---------------------------------------------------------------- preset editor

    private void ShowPresetEditor(FrameworkElement anchor, int index)
    {
        var pen = _settings.Pens[index];
        uint colour = pen.Color;
        var flyout = new Flyout { Placement = FlyoutPlacementMode.Bottom };
        var panel = new StackPanel { Spacing = 10, Width = 300 };

        var title = new TextBlock { Text = $"Pen {index + 1}", FontSize = 14, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor) };
        panel.Children.Add(title);

        var preview = new Rectangle { Height = 6, Width = 200, RadiusX = 3, RadiusY = 3, HorizontalAlignment = HorizontalAlignment.Left };
        var hex = new TextBox { Header = "Custom colour (hex)", Text = Palette.ToHex(colour), Width = 140, HorizontalAlignment = HorizontalAlignment.Left };
        var colours = new ContentControl();
        void SetColour(uint c)
        {
            colour = c | 0xFF000000;
            preview.Fill = B(C(colour));
            hex.Text = Palette.ToHex(colour);
            colours.Content = ColourGrid(SetColour, colour);
        }
        SetColour(colour);
        panel.Children.Add(colours);

        var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        hexRow.Children.Add(hex);
        var keep = PanelButton("Save colour", () =>
        {
            if (Palette.ParseHex(hex.Text) is not { } c) return;
            SaveCustomColour(c);
            SetColour(c);
        });
        keep.VerticalAlignment = VerticalAlignment.Bottom;
        hexRow.Children.Add(keep);
        hex.TextChanged += (_, _) => { if (Palette.ParseHex(hex.Text) is { } c && c != colour) { colour = c; preview.Fill = B(C(c)); } };
        panel.Children.Add(hexRow);

        var width = new Slider { Header = "Width (mm)", Minimum = 0.1, Maximum = 3.0, StepFrequency = 0.05, Value = Math.Round(pen.WidthMm, 2) };
        var pressure = new Slider { Header = "Pressure varies the width (%)", Minimum = 0, Maximum = 100, StepFrequency = 5, Value = Math.Round(pen.Pressure * 100) };
        width.ValueChanged += (_, _) => preview.Height = Math.Clamp(width.Value * PenPreset.DipsPerMm, 1, 16);
        preview.Height = Math.Clamp(width.Value * PenPreset.DipsPerMm, 1, 16);
        // Opacity rides in the colour's alpha, so every stroke keeps the opacity it was drawn with.
        var opacity = new Slider { Header = "Opacity (%)", Minimum = 10, Maximum = 100, StepFrequency = 5, Value = Math.Round((pen.Color >> 24) / 2.55) };
        opacity.ValueChanged += (_, _) => preview.Opacity = opacity.Value / 100;
        preview.Opacity = opacity.Value / 100;
        panel.Children.Add(width);
        panel.Children.Add(pressure);
        panel.Children.Add(opacity);
        panel.Children.Add(preview);
        var dropper = PanelButton("Pick a colour from the page", () =>
        {
            flyout.Hide();
            ShowNotice("Tap any ink or shape to take its colour for this pen. Esc cancels.");
            Surface.PlaceNextTap = world =>
            {
                float r = 8 / Surface.Zoom;
                var hit = Surface.Document.Strokes.LastOrDefault(st => !st.IsBlock && Squagle.Ink.InkGeometry.HitStroke(st, world, r));
                if (hit is null) { ShowNotice("No ink there; the pen is unchanged."); return; }
                var list = _settings.Pens.ToList();
                var old = list[index];
                uint c = (hit.Color & 0x00FFFFFF) | (old.Color & 0xFF000000);
                list[index] = old with { Name = Palette.NameFor(c | 0xFF000000, old.Width), Color = c };
                SaveSettings(_settings with { Favorites = list });
                RefreshPens();
                if (ActivePenIndex() == index) Surface.Pen = list[index];
                ShowNotice($"Pen {index + 1} now uses {Palette.ToHex(c | 0xFF000000)}");
            };
        });
        AutomationProperties.SetName(dropper, "Eyedropper: pick a colour from the page");
        panel.Children.Add(dropper);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(PanelButton("Save", () =>
        {
            float w = (float)(width.Value * PenPreset.DipsPerMm);
            uint alpha = (uint)Math.Clamp(Math.Round(opacity.Value * 2.55), 26, 255);
            var updated = new PenPreset(Palette.NameFor(colour, w), (colour & 0x00FFFFFF) | (alpha << 24), w, (float)(pressure.Value / 100));
            var list = _settings.Pens.ToList();
            list[index] = updated;
            SaveSettings(_settings with { Favorites = list });
            RefreshPens();
            flyout.Hide();
        }));
        if (index > 0) buttons.Children.Add(PanelButton("Move earlier", () => { SwapPens(index, index - 1); flyout.Hide(); }));
        if (index < Palette.FavoriteCount - 1) buttons.Children.Add(PanelButton("Move later", () => { SwapPens(index, index + 1); flyout.Hide(); }));
        panel.Children.Add(buttons);
        panel.Children.Add(new TextBlock
        {
            Text = "The first three pens sit in the ribbon; all eight are on the tool wheel.",
            FontSize = 12, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap,
        });

        flyout.Content = panel;
        flyout.ShowAt(anchor);
    }

    private void SwapPens(int a, int b)
    {
        var list = _settings.Pens.ToList();
        (list[a], list[b]) = (list[b], list[a]);
        SaveSettings(_settings with { Favorites = list });
        RefreshPens();
    }
}
