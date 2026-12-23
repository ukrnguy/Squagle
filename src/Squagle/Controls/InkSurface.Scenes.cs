using System.Numerics;
using Squagle.Calc;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Precision;

namespace Squagle.Controls;

/// <summary>Moving scenes on the page (build 4): placing one, and holding its load to slide the load's number.</summary>
public sealed partial class InkSurface
{
    private Stroke? _newScene;

    /// <summary>Places a scene, on the grid, with numbers to start from and whatever the page above already gives.</summary>
    public void InsertScene(SceneKind kind)
    {
        CommitEdit();
        ClearSelection();
        PlaceScene(kind, _view.ToWorld(new Vector2((float)ActualWidth * 0.3f, (float)ActualHeight * 0.2f)));
        Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
    }

    private Stroke PlaceScene(SceneKind kind, Vector2 at)
    {
        at = Snapping.ToGrid(at, _settings);
        var page = ScopeOf(Stroke.CreateBlock(new CalcContent("", CalcContent.DefaultFontSize, 1, 1), at, 0));
        var scene = Stroke.CreateBlock(SceneContent.Of(kind, Scenes.Starter(kind, page)), at, Pen.Color);
        Document.Add(scene);
        Document.Commit(new AddOp(new[] { scene }));
        CountAnswers(scene, null);
        _newScene = scene;
        Diagnostics.Log($"Added a moving scene: {kind}");
        return scene;
    }

    /// <summary>The scene just placed, so the N key goes to it first. -1 once it changed or left the page.</summary>
    private int NewSceneId() => _newScene is null ? -1 : _sheetStrokes.IndexOf(_newScene);

    /// <summary>Holding the load arrow or the mass itself slides its number, when the scene writes that number.</summary>
    private static int SceneLoadAt(Stroke block, Vector2 at)
    {
        if (block.Block is not SceneContent c || CalcOf(block) is not { } now) return -1;
        double factor = Scenes.Exaggeration(now, SceneLayout.Limit(c.Scene));
        return SceneLayout.LoadBox(now, factor).Inflate(4).Contains(at) ? Scenes.LoadToken(c.Scene, c.Source) : -1;
    }

    private static SceneResult? CalcOf(Stroke s) => s.Block is SceneContent c
        ? Scenes.Work(c.Scene, c.Source, Rendering.BlockRenderer.CalcScope?.Invoke(s)) : null;

    private IEnumerable<string> SceneAnswersToSay(LiveDrag live) =>
        live.Change!.Results.Where(r => r.Value.Scene is not null).SelectMany(r => r.Value.Scene!.Answers
            .Where((a, i) => a.Text is not null && a.Text != Sheet.SceneOf(r.Key).Answers[i].Text).Select(a => $"{a.Name} is {a.Text}"));

    /// <summary>CI: the three scenes under what is on the page, one of them with its load being tried.</summary>
    public string RunSceneTest()
    {
        const float g = PageGeometry.GridSpacing;
        var used = InkDocument.Union(Document.Strokes);
        var at = Snapping.ToGrid(new Vector2(used.X, used.Bottom + 4 * g), _settings);
        SetView(new ViewState(240 - at.X, 130 - at.Y, 1, 0), settled: true);
        PlaceScene(SceneKind.Beam, at);
        PlaceScene(SceneKind.Spring, at + new Vector2(0, 15 * g));
        PlaceScene(SceneKind.Cantilever, at + new Vector2(21 * g, 0));
        if (ChangeNumberByKeys() is { } none) return "FAILED " + none;
        // The second number of a cantilever is its load.
        var block = _live!.Block;
        OpenLive(block, 1);
        _live.Drag.Step(6, fine: false);
        TryNumber();
        Render();
        var now = _live.Change!.Results[_live.Id].Scene;
        return now?.Answers[0].Text == "16 kN" ? $"OK three scenes, load tried at 16 kN, bend {now.Answers[2].Text}" : $"FAILED the load did not follow: {now?.Answers[0].Text}";
    }
}
