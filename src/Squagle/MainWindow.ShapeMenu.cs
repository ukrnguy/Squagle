using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Squagle.Objects;
using Windows.System;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Squagle;

/// <summary>
/// The shape menu (v0.13 part 3): one 360 × 480 flyout with search, Recent, Favorites and categories in course
/// order. Tap an item to place it (Shift+tap keeps the menu open); right-click or long-press pins it to Favorites.
/// Opens from the Shapes tool, Insert, the tool wheel and the hold ring's "•••".
/// </summary>
public sealed partial class MainWindow
{
    private const string RecentTab = "Recent", FavoritesTab = "Favorites";

    private void OpenShapeMenu(FrameworkElement anchor, Vector2? screen)
    {
        CloseWheel();
        var flyout = new Flyout();
        string tab = _settings.RecentShapes.Count > 0 ? RecentTab : ShapeMenu.Categories[0].Title;

        var root = new Grid { Width = 360, Height = 480, RowSpacing = 8 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var search = new TextBox { PlaceholderText = "Search: roller, spring, circle...", FontSize = 13, IsHandwritingViewEnabled = false };
        root.Children.Add(search);

        var body = new Grid { ColumnSpacing = 8 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(body, 1);
        root.Children.Add(body);

        var tabs = new StackPanel { Spacing = 2 };
        body.Children.Add(new ScrollViewer { Content = tabs });
        var items = new StackPanel { Spacing = 6 };
        var itemsScroll = new ScrollViewer { Content = items, HorizontalScrollMode = ScrollMode.Disabled };
        Grid.SetColumn(itemsScroll, 1);
        body.Children.Add(itemsScroll);

        var hint = new TextBlock
        {
            Text = "Or draw it with the pen and hold still to snap. Right-click or long-press an item to pin it.",
            FontSize = 11, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetRow(hint, 2);
        root.Children.Add(hint);

        void Place(string id)
        {
            bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!shift) flyout.Hide();
            SaveSettings(_settings with { RecentShapes = ShapeMenu.Push(_settings.RecentShapes, id) });
            Surface.PlaceFromMenu(id, screen);
        }

        void Fill()
        {
            items.Children.Clear();
            string query = search.Text.Trim();
            if (query.Length > 0)
            {
                Section(items, null, Registry.Search(query).Select(k => k.Id), Place, Fill);
                if (items.Children.Count == 0)
                    items.Children.Add(new TextBlock { Text = "Nothing matches.", FontSize = 12, Foreground = B(MutedColor) });
                return;
            }
            if (tab == RecentTab) Section(items, null, _settings.RecentShapes, Place, Fill);
            else if (tab == FavoritesTab) Section(items, null, _settings.FavoriteShapes, Place, Fill);
            else if (ShapeMenu.Categories.FirstOrDefault(c => c.Title == tab) is { } cat)
                foreach (var g in cat.Groups) Section(items, g.Title, g.Items, Place, Fill);
            if (items.Children.Count == 0)
                items.Children.Add(new TextBlock
                {
                    Text = tab == FavoritesTab ? "Right-click or long-press any item to pin it here." : "Nothing used yet.",
                    FontSize = 12, Foreground = B(MutedColor), TextWrapping = TextWrapping.Wrap,
                });
        }

        void Tabs()
        {
            tabs.Children.Clear();
            foreach (var title in new[] { RecentTab, FavoritesTab }.Concat(ShapeMenu.Categories.Select(c => c.Title)))
            {
                bool on = title == tab && search.Text.Trim().Length == 0;
                var b = new Button
                {
                    Content = new TextBlock { Text = title, FontSize = 12, Foreground = B(on ? TextColor : MutedColor), TextWrapping = TextWrapping.Wrap },
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(8, 6, 8, 7), CornerRadius = new CornerRadius(4), MinHeight = 34,
                    BorderThickness = new Thickness(on ? 1.5 : 0, 0, 0, 0), BorderBrush = B(OrangeColor),
                };
                Neutralize(b);
                if (on) { b.Background = B(RaisedColor); b.BorderBrush = B(OrangeColor); }
                string t = title;
                b.Click += (_, _) => { tab = t; search.Text = ""; Tabs(); Fill(); };
                tabs.Children.Add(b);
            }
        }

        search.TextChanged += (_, _) => { Tabs(); Fill(); };
        search.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            if (Registry.Search(search.Text).FirstOrDefault() is { } first) { e.Handled = true; Place(first.Id); }
        };
        Tabs();
        Fill();

        flyout.Content = root;
        if (screen is { } at)
            flyout.ShowAt(anchor, new FlyoutShowOptions { Position = new Windows.Foundation.Point(at.X, at.Y), Placement = FlyoutPlacementMode.LeftEdgeAlignedBottom });
        else
            flyout.ShowAt(anchor, new FlyoutShowOptions { Placement = FlyoutPlacementMode.Bottom });
    }

    /// <summary>An optional sub-heading, then 56 px tiles, five to a row.</summary>
    private void Section(StackPanel into, string? heading, IEnumerable<string> ids, Action<string> place, Action refresh)
    {
        var kinds = ids.Select(Registry.Find).OfType<ObjectKind>().ToList();
        if (kinds.Count == 0) return;
        if (heading is not null)
            into.Children.Add(new TextBlock { Text = heading, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = B(MutedColor), Margin = new Thickness(2, 4, 0, 0) });
        var grid = new VariableSizedWrapGrid { Orientation = Orientation.Horizontal, ItemWidth = 58, ItemHeight = 66, MaximumRowsOrColumns = 4 };
        foreach (var k in kinds) grid.Children.Add(Tile(k, place, refresh));
        into.Children.Add(grid);
    }

    private Button Tile(ObjectKind kind, Action<string> place, Action refresh)
    {
        bool pinned = _settings.FavoriteShapes.Contains(kind.Id);
        var icon = new Grid { Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var p in IconPaths.For(kind))
        {
            var path = new Path
            {
                Data = ParseGeometry(p.Data), StrokeThickness = 1.3,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            };
            if (p.Filled) path.Fill = B(TextColor); else path.Stroke = B(TextColor);
            icon.Children.Add(path);
        }
        var stack = new StackPanel { Spacing = 3 };
        stack.Children.Add(icon);
        stack.Children.Add(new TextBlock
        {
            Text = kind.Name, FontSize = 10, Foreground = B(pinned ? OrangeColor : MutedColor), TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 2, TextWrapping = TextWrapping.Wrap, Width = 54,
        });
        var b = new Button { Content = stack, Width = 56, Height = 64, Padding = new Thickness(1, 4, 1, 2), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(0) };
        Neutralize(b);
        ToolTipService.SetToolTip(b, kind.Name + (pinned ? " (pinned)" : ""));
        AutomationProperties.SetName(b, kind.Name);
        b.Click += (_, _) => place(kind.Id);
        void Pin()
        {
            SaveSettings(_settings with { FavoriteShapes = ShapeMenu.Toggle(_settings.FavoriteShapes, kind.Id) });
            refresh();
        }
        b.RightTapped += (_, e) => { e.Handled = true; Pin(); };
        b.IsHoldingEnabled = true;
        b.Holding += (_, e) =>
        {
            if (e.HoldingState != Microsoft.UI.Input.HoldingState.Started) return;
            e.Handled = true;
            Pin();
        };
        return b;
    }
}
