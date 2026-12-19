using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Squagle.Chemistry;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace Squagle;

/// <summary>
/// Periodic table (v0.16): a reference panel that slides in on the left, so the page stays writable on the right
/// (the pen hand side). Open it from the Instruments button, Ctrl+E or the command field. Tap an element for its
/// details; colour the table by category or by a trend; work out a molar mass from a formula. Everything can be
/// placed on the page as text.
/// </summary>
public sealed partial class MainWindow
{
    private Border? _chemPanel;
    private Grid _chemGrid = null!;
    private StackPanel _chemDetail = null!;
    private TextBox _chemSearch = null!, _formulaBox = null!;
    private TextBlock _formulaResult = null!, _formulaParts = null!;
    private Element _chemSelected = Elements.All[0];
    private ElementCategory? _chemHighlight;
    private int _chemColourBy; // 0 category, 1 electronegativity, 2 radius, 3 ionization energy, 4 mass
    private readonly Dictionary<int, Border> _chemCells = new();

    private const double CellW = 37, CellH = 44;

    private static readonly Dictionary<ElementCategory, Color> CategoryColours = new()
    {
        [ElementCategory.AlkaliMetal] = C(0xFFCC3A30),
        [ElementCategory.AlkalineEarth] = C(0xFFD05D28),
        [ElementCategory.TransitionMetal] = C(0xFF3B83BD),
        [ElementCategory.PostTransition] = C(0xFF5E8C9A),
        [ElementCategory.Metalloid] = C(0xFF9C8A45),
        [ElementCategory.Nonmetal] = C(0xFF3E9A57),
        [ElementCategory.Halogen] = C(0xFF7FAF4E),
        [ElementCategory.NobleGas] = C(0xFF8A6BB5),
        [ElementCategory.Lanthanide] = C(0xFFB0707A),
        [ElementCategory.Actinide] = C(0xFF9A5F86),
        [ElementCategory.Unknown] = C(0xFF5C5853),
    };

    private void TogglePeriodicTable()
    {
        if (_chemPanel is null) BuildPeriodicTable();
        bool show = _chemPanel!.Visibility != Visibility.Visible;
        _chemPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Surface.Diagnostics.Log(show ? "Periodic table opened" : "Periodic table closed");
    }

    private void BuildPeriodicTable()
    {
        var root = new StackPanel { Spacing = 10, Padding = new Thickness(14, 10, 14, 16) };

        // Header: title, find, colour by, close.
        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock { Text = "PERIODIC TABLE", FontSize = 12, CharacterSpacing = 80, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), VerticalAlignment = VerticalAlignment.Center });
        _chemSearch = new TextBox { PlaceholderText = "Find: Fe, iron, 26", Width = 150, HorizontalAlignment = HorizontalAlignment.Right, FontSize = 13 };
        _chemSearch.TextChanged += (_, _) => { if (Elements.Search(_chemSearch.Text).FirstOrDefault() is { } e) SelectElement(e); };
        Grid.SetColumn(_chemSearch, 1);
        header.Children.Add(_chemSearch);
        var colourBy = new ComboBox { FontSize = 12, MinWidth = 150 };
        foreach (var label in new[] { "Colour: category", "Colour: electronegativity", "Colour: atomic radius", "Colour: ionization energy", "Colour: atomic mass" })
            colourBy.Items.Add(label);
        colourBy.SelectedIndex = 0;
        colourBy.SelectionChanged += (_, _) => { _chemColourBy = Math.Max(0, colourBy.SelectedIndex); _chemHighlight = null; PaintCells(); };
        Grid.SetColumn(colourBy, 2);
        header.Children.Add(colourBy);
        var close = ChromeButton(new Viewbox { Width = 12, Height = 12, Child = Icon("close", MutedColor) });
        close.Width = 32; close.Height = 32;
        close.Click += (_, _) => TogglePeriodicTable();
        ToolTipService.SetToolTip(close, "Close (Ctrl E)");
        Grid.SetColumn(close, 3);
        header.Children.Add(close);
        root.Children.Add(header);

        // The table: group numbers across the top, periods down the side, f-block below with a gap.
        _chemGrid = new Grid { ColumnSpacing = 2, RowSpacing = 2, HorizontalAlignment = HorizontalAlignment.Left };
        _chemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        for (int c = 0; c < 18; c++) _chemGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CellW) });
        _chemGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
        for (int r = 1; r <= 10; r++) _chemGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(r == 8 ? 8 : CellH) });
        for (int g = 1; g <= 18; g++) Place(_chemGrid, Tiny(g.ToString(CultureInfo.InvariantCulture)), 0, g);
        for (int p = 1; p <= 7; p++) Place(_chemGrid, Tiny(p.ToString(CultureInfo.InvariantCulture)), p, 0);
        Place(_chemGrid, Marker("57–71"), 6, 3);
        Place(_chemGrid, Marker("89–103"), 7, 3);
        foreach (var e in Elements.All)
        {
            var cell = ElementCell(e);
            _chemCells[e.Z] = cell;
            Place(_chemGrid, cell, e.Row == 9 ? 9 : e.Row == 10 ? 10 : e.Row, e.Col);
        }
        root.Children.Add(_chemGrid);

        // Legend: tap a category to pick it out in the table.
        var legend = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemHeight = 26, ItemWidth = 132 };
        foreach (var (cat, colour) in CategoryColours)
        {
            var chip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            chip.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = B(colour), VerticalAlignment = VerticalAlignment.Center });
            chip.Children.Add(new TextBlock { Text = Elements.All.First(x => x.Category == cat).CategoryName, FontSize = 11, Foreground = B(MutedColor), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = chip, Padding = new Thickness(4, 2, 6, 2), BorderThickness = new Thickness(0), MinHeight = 24 };
            Neutralize(b);
            b.Click += (_, _) => { _chemHighlight = _chemHighlight == cat ? null : cat; PaintCells(); };
            legend.Children.Add(b);
        }
        root.Children.Add(legend);

        _chemDetail = new StackPanel { Spacing = 6 };
        root.Children.Add(new Border
        {
            Child = _chemDetail, Background = B(RaisedColor), BorderBrush = B(LineColor), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12),
        });

        // Molar mass.
        var mm = new StackPanel { Spacing = 6 };
        mm.Children.Add(new TextBlock { Text = "MOLAR MASS", FontSize = 11, CharacterSpacing = 80, Foreground = B(MutedColor), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        _formulaBox = new TextBox { PlaceholderText = "Formula, e.g. CuSO4·5H2O or Ca(OH)2", Width = 300, FontSize = 14, FontFamily = MonoFont };
        _formulaResult = new TextBlock { FontSize = 15, FontFamily = MonoFont, Foreground = B(YellowColor), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_formulaBox);
        row.Children.Add(_formulaResult);
        mm.Children.Add(row);
        _formulaParts = new TextBlock { FontSize = 12, FontFamily = MonoFont, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap };
        mm.Children.Add(_formulaParts);
        var mmButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        mmButtons.Children.Add(PanelButton("Insert on page", () =>
        {
            if (FormulaText() is { } t) { Surface.InsertTextBlock(t); ShowNotice("Molar mass placed on the page"); }
        }));
        mmButtons.Children.Add(PanelButton("Copy", () => { if (FormulaText() is { } t) CopyText(t); }));
        mmButtons.Children.Add(PanelButton("Clear", () => _formulaBox.Text = ""));
        mm.Children.Add(mmButtons);
        _formulaBox.TextChanged += (_, _) => UpdateFormula();
        root.Children.Add(mm);
        root.Children.Add(new TextBlock
        {
            Text = "Atomic weights: IUPAC standard values; [n] = mass number of the longest-lived isotope. Other data: Periodic-Table-JSON (CC BY-SA 3.0).",
            FontSize = 10, Foreground = B(DisabledColor), TextWrapping = TextWrapping.Wrap,
        });

        _chemPanel = new Border
        {
            Width = 16 + 18 * (CellW + 2) + 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = B(BarColor),
            BorderBrush = B(LineColor),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = root, HorizontalScrollMode = ScrollMode.Disabled },
            Visibility = Visibility.Collapsed,
        };
        Stage.Children.Insert(Stage.Children.IndexOf(WheelLayer), _chemPanel);
        PaintCells();
        SelectElement(Elements.Find("C")!);
    }

    private static void Place(Grid grid, FrameworkElement child, int row, int col)
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, col);
        grid.Children.Add(child);
    }

    private static TextBlock Tiny(string text) => new()
    {
        Text = text, FontSize = 9, Foreground = B(DisabledColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Border Marker(string text) => new()
    {
        BorderBrush = B(LineColor), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3),
        Child = new TextBlock { Text = text, FontSize = 9, Foreground = B(MutedColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    private Border ElementCell(Element e)
    {
        var g = new Grid { Padding = new Thickness(3, 1, 3, 2) };
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = e.Z.ToString(CultureInfo.InvariantCulture), FontSize = 8.5, FontFamily = MonoFont, Foreground = B(MutedColor) });
        var sym = new TextBlock { Text = e.Symbol, FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(sym, 1);
        g.Children.Add(sym);
        string mass = e.Mass.StartsWith('[') ? e.Mass : e.MassValue.ToString(e.MassValue < 100 ? "0.00" : "0.0", CultureInfo.InvariantCulture);
        var m = new TextBlock { Text = mass, FontSize = 8, FontFamily = MonoFont, Foreground = B(MutedColor), HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(m, 2);
        g.Children.Add(m);
        var cell = new Border { Child = g, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(cell, $"{e.Name}, {e.Z}");
        ToolTipService.SetToolTip(cell, $"{e.Name} · {e.Mass}");
        cell.Tapped += (_, _) => SelectElement(e);
        return cell;
    }

    /// <summary>Fills every cell by category or by the chosen trend (dark = low, yellow = high, grey = no data).</summary>
    private void PaintCells()
    {
        Func<Element, double?> value = _chemColourBy switch
        {
            1 => e => e.Electronegativity,
            2 => e => e.RadiusPm,
            3 => e => e.Ionization,
            4 => e => e.MassValue,
            _ => _ => null,
        };
        var values = Elements.All.Select(value).OfType<double>().ToList();
        double lo = values.Count > 0 ? values.Min() : 0, hi = values.Count > 0 ? values.Max() : 1;
        foreach (var e in Elements.All)
        {
            if (!_chemCells.TryGetValue(e.Z, out var cell)) continue;
            Color fill;
            if (_chemColourBy == 0)
            {
                var c = CategoryColours[e.Category];
                bool dim = _chemHighlight is { } h && h != e.Category;
                fill = Color.FromArgb((byte)(dim ? 0x14 : 0x55), c.R, c.G, c.B);
            }
            else if (value(e) is { } v)
            {
                double t = hi > lo ? (v - lo) / (hi - lo) : 0;
                fill = Mix(C(0xFF262421), YellowColor, t);
            }
            else fill = C(0xFF1A1917);
            cell.Background = B(fill);
            cell.BorderBrush = B(e == _chemSelected ? OrangeColor : C(0x00000000));
            cell.Opacity = _chemColourBy == 0 && _chemHighlight is { } h2 && h2 != e.Category ? 0.55 : 1;
        }
    }

    private static Color Mix(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromArgb(255, (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    private void SelectElement(Element e)
    {
        _chemSelected = e;
        PaintCells();
        _chemDetail.Children.Clear();

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        var tile = new Border
        {
            Width = 74, Height = 74, CornerRadius = new CornerRadius(5), BorderBrush = B(CategoryColours[e.Category]), BorderThickness = new Thickness(2),
            Background = B(Color.FromArgb(0x33, CategoryColours[e.Category].R, CategoryColours[e.Category].G, CategoryColours[e.Category].B)),
        };
        var tileText = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        tileText.Children.Add(new TextBlock { Text = e.Z.ToString(CultureInfo.InvariantCulture), FontSize = 11, FontFamily = MonoFont, Foreground = B(MutedColor), HorizontalAlignment = HorizontalAlignment.Center });
        tileText.Children.Add(new TextBlock { Text = e.Symbol, FontSize = 28, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor), HorizontalAlignment = HorizontalAlignment.Center });
        tile.Child = tileText;
        top.Children.Add(tile);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        names.Children.Add(new TextBlock { Text = e.Name, FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(TextColor) });
        names.Children.Add(new TextBlock { Text = $"{e.CategoryName}{(e.Radioactive ? " · radioactive" : "")}", FontSize = 12, Foreground = B(CategoryColours[e.Category]) });
        names.Children.Add(new TextBlock { Text = $"{e.Mass} g/mol", FontSize = 16, FontFamily = MonoFont, Foreground = B(YellowColor) });
        top.Children.Add(names);
        _chemDetail.Children.Add(top);

        var facts = new Grid { ColumnSpacing = 18, RowSpacing = 3 };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = DetailRows(e);
        for (int i = 0; i < rows.Count; i++)
        {
            int r = i / 2, c = (i % 2) * 2;
            while (facts.RowDefinitions.Count <= r) facts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var k = new TextBlock { Text = rows[i].Key, FontSize = 11.5, Foreground = B(MutedColor) };
            var v = new TextBlock { Text = rows[i].Value, FontSize = 12.5, FontFamily = MonoFont, Foreground = B(TextColor), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            Place(facts, k, r, c);
            Place(facts, v, r, c + 1);
        }
        _chemDetail.Children.Add(facts);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 0) };
        buttons.Children.Add(PanelButton("Add to formula", () => AddToFormula(e)));
        buttons.Children.Add(PanelButton("Insert on page", () => { Surface.InsertTextBlock(ElementText(e)); ShowNotice($"{e.Name} placed on the page"); }));
        buttons.Children.Add(PanelButton("Copy", () => CopyText(ElementText(e))));
        _chemDetail.Children.Add(buttons);
    }

    private static List<KeyValuePair<string, string>> DetailRows(Element e)
    {
        string group = e.Group == 0 ? "f-block" : e.Group.ToString(CultureInfo.InvariantCulture);
        var list = new List<KeyValuePair<string, string>>
        {
            new("Atomic number", e.Z.ToString(CultureInfo.InvariantCulture)),
            new("Group · period · block", $"{group} · {e.Period} · {e.Block}"),
            new("Electron configuration", e.ConfigPretty),
            new("Electronegativity", e.Electronegativity?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"),
            new("Oxidation states", e.Oxidation.Length > 0 ? e.Oxidation : "—"),
            new("1st ionization energy", e.Ionization is { } ie ? ie.ToString("0.#", CultureInfo.InvariantCulture) + " kJ/mol" : "—"),
            new("Atomic radius", e.RadiusPm is { } r ? r + " pm" : "—"),
            new("Phase at 25 °C", e.Phase == Phase.Unknown ? "—" : e.Phase.ToString()),
            new("Density", e.DensityText ?? "—"),
            new("Melting point", Element.Kelvin(e.MeltK)),
            new("Boiling point", Element.Kelvin(e.BoilK)),
        };
        return list;
    }

    private static string ElementText(Element e) =>
        $"{e.Name} ({e.Symbol}), Z = {e.Z}\nM = {e.Mass} g/mol · {e.CategoryName}\n{e.ConfigPretty}\n" +
        $"EN {e.Electronegativity?.ToString("0.00", CultureInfo.InvariantCulture) ?? "—"} · ox. {(e.Oxidation.Length > 0 ? e.Oxidation : "—")}";

    private void AddToFormula(Element e)
    {
        var t = _formulaBox.Text;
        // Tapping the same element again bumps its count: C, C2, C3...
        var m = System.Text.RegularExpressions.Regex.Match(t, "(" + e.Symbol + ")(\\d*)$");
        if (m.Success)
        {
            int n = m.Groups[2].Value.Length > 0 ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
            _formulaBox.Text = t[..m.Index] + e.Symbol + (n + 1).ToString(CultureInfo.InvariantCulture);
        }
        else _formulaBox.Text = t + e.Symbol;
    }

    private void UpdateFormula()
    {
        var r = MolarMass.Of(_formulaBox.Text);
        if (r is null)
        {
            _formulaResult.Text = _formulaBox.Text.Trim().Length > 0 ? "not a formula" : "";
            _formulaResult.Foreground = B(MutedColor);
            _formulaParts.Text = "";
            return;
        }
        _formulaResult.Foreground = B(YellowColor);
        _formulaResult.Text = $"= {r.Mass.ToString("0.000", CultureInfo.InvariantCulture)} g/mol";
        _formulaParts.Text = string.Join("   ", r.Parts.Select(p =>
            $"{p.Element.Symbol} {FormatCount(p.Count)} × {p.Element.MassValue.ToString("0.###", CultureInfo.InvariantCulture)} = {p.Mass.ToString("0.###", CultureInfo.InvariantCulture)} ({p.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%)"));
    }

    private static string FormatCount(double n) => n.ToString(n == Math.Floor(n) ? "0" : "0.##", CultureInfo.InvariantCulture);

    private string? FormulaText()
    {
        var r = MolarMass.Of(_formulaBox.Text);
        if (r is null) return null;
        return $"M({_formulaBox.Text.Trim()}) = {r.Mass.ToString("0.000", CultureInfo.InvariantCulture)} g/mol\n" +
            string.Join("\n", r.Parts.Select(p => $"{p.Element.Symbol}: {FormatCount(p.Count)} × {p.Element.MassValue.ToString("0.###", CultureInfo.InvariantCulture)} = {p.Mass.ToString("0.###", CultureInfo.InvariantCulture)} g/mol ({p.Percent.ToString("0.0", CultureInfo.InvariantCulture)}%)"));
    }

    private void CopyText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        ShowNotice("Copied");
    }
}
