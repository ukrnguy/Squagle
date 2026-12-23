using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Squagle.Calc;
using Squagle.Rendering;

namespace Squagle;

/// <summary>The Moving scene menu: three pictures to pick from.</summary>
public sealed partial class MainWindow
{
    private void InsertScene(SceneKind kind)
    {
        Surface.InsertScene(kind);
        ShowNotice(Surface.DragNumbers ? "Hold a number and slide it, or press N" : "Edit it to change its numbers");
    }

    private void OpenSceneMenu(FrameworkElement anchor)
    {
        var flyout = new Flyout();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var kind in Enum.GetValues<SceneKind>())
        {
            var button = new Button
            {
                Padding = new Thickness(8),
                Content = new StackPanel
                {
                    Spacing = 6,
                    Children =
                    {
                        ScenePicture(kind),
                        new TextBlock { Text = Scenes.Title(kind), FontSize = 12, Foreground = B(TextColor), HorizontalAlignment = HorizontalAlignment.Center },
                    },
                },
            };
            AutomationProperties.SetName(button, "Moving scene: " + Scenes.Title(kind));
            button.Click += (_, _) => { flyout.Hide(); InsertScene(kind); };
            row.Children.Add(button);
        }
        flyout.Content = row;
        flyout.ShowAt(anchor, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Position = new Windows.Foundation.Point(16, 8) });
    }

    /// <summary>The scene itself, small, drawn as it will be on the page.</summary>
    private Image ScenePicture(SceneKind kind)
    {
        const float scale = 0.45f;
        float w = SceneLayout.Width * scale, h = SceneLayout.PictureHeight * scale;
        var source = new CanvasImageSource(CanvasDevice.GetSharedDevice(), w, h, (float)(96 * Root.XamlRoot.RasterizationScale));
        using (var ds = source.CreateDrawingSession(PaperRenderer.Paper))
        {
            ds.Transform = Matrix3x2.CreateScale(scale);
            SceneRenderer.Picture(ds, TextColor, Scenes.Work(kind, Scenes.Starter(kind)), null, hide: false, labels: false);
        }
        return new Image { Source = source, Width = w, Height = h };
    }

    /// <summary>CI: three scenes on the page for a screenshot.</summary>
    private void StartSceneTest()
    {
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--scene-test");
        if (at < 0 || at + 1 >= args.Length) return;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            string result;
            _diagToggle.IsChecked = false; // the test panel would cover the scenes
            try { result = Surface.RunSceneTest(); }
            catch (Exception ex) { result = "FAILED " + ex; }
            File.WriteAllText(args[at + 1], result);
        };
        wait.Start();
    }
}
