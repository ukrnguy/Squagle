using System.Numerics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Squagle.Ink;
using Squagle.Pages;
using Squagle.Rendering;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI;

namespace Squagle.Controls;

/// <summary>
/// M3 blocks: typed text, LaTeX formulas and pictures. Text and formula boxes are only ever created by the
/// Text and LaTeX tools (or by pasting text), never by the pen. An edit box exists only while one is open,
/// so ink on the page has no text field nearby for Windows' handwriting panel or keyboard to attach to.
/// </summary>
public sealed partial class InkSurface
{
    private const float NewTextWidth = 420f;
    private const float MaxPictureWidth = 480f;
    private const float MaxPictureHeight = 600f;
    private const int MaxPicturePixels = 4096;

    private static readonly Color EditFrame = Color.FromArgb(255, 0xD0, 0x5D, 0x28);
    private const string InkClipboardFormat = "Squagle.Ink";

    // Placing a block with the Text or LaTeX tool: tap, or drag to set the width.
    private Vector2 _placeStart, _placeEnd;
    private InkTool _placeTool;

    // The block being edited: an existing one (hidden while editing) or a new one (null until committed).
    private TextBox? _editor;
    private Border? _mathPanel;
    private TextBlock? _mathStatus;
    private Stroke? _editing;          // the block on the page, if it already existed
    private Stroke? _editPreview;      // a formula's live preview, drawn on top while typing
    private BlockKind _editKind;
    private Vector2 _editOrigin;       // new block: top left
    private float _editWidth;          // new text block: wrap width
    private bool _committing;

    /// <summary>True while a text box or formula box is open.</summary>
    public bool IsEditingBlock => _editor is not null;

    /// <summary>The window shows a short message (for example why a picture could not be added).</summary>
    public event Action<string>? Notice;

    private void InitBlocks()
    {
        BlockRenderer.PictureLoaded += OnPictureLoaded;
        BlockRenderer.PictureEvicted += OnPictureEvicted;
        AllowDrop = true;
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    private void OnPictureLoaded(string assetId)
    {
        var dirty = RectF.Empty;
        foreach (var s in Document.Strokes)
        {
            if (s.Block is ImageContent i && i.AssetId == assetId || s.Block is PdfPageContent p && BlockRenderer.PdfKey(p) == assetId)
            {
                s.InvalidateCache();
                dirty = dirty.Union(s.Bounds);
            }
        }
        if (dirty.IsEmpty) return;
        _tiles?.Invalidate(dirty);
        _previousTiles?.Dispose();
        _previousTiles = null;
        InvalidateDry();
        Render();
    }

    private void OnPictureEvicted(string key)
    {
        // The tiles keep their pixels; only the cached vector drawing that points at the bitmap goes.
        foreach (var s in Document.Strokes)
            if (s.Block is PdfPageContent p && BlockRenderer.PdfKey(p) == key) s.InvalidateCache();
    }

    // ------------------------------------------------------------------ placing

    private void BeginPlace(Vector2 world, InkTool tool)
    {
        _placeStart = _placeEnd = world;
        _placeTool = tool;
        _gesture = Gesture.Place;
        Diagnostics.Gesture = tool == InkTool.Text ? "Placing text" : "Placing formula";
    }

    private void EndPlace()
    {
        // Tapping a text or formula block with either tool edits it.
        for (int i = Document.Strokes.Count - 1; i >= 0; i--)
        {
            var s = Document.Strokes[i];
            if (s.Block is TextContent or MathContent or CalcContent or PlotContent or SceneContent or Turnable3D or CodeContent && InkGeometry.HitBlock(s, _placeStart, 2 / _view.Scale))
            {
                BeginEdit(s);
                return;
            }
        }

        if (_placeTool == InkTool.Text)
        {
            float dragged = _placeEnd.X - _placeStart.X;
            float width = dragged * _view.Scale > 40 ? dragged : DefaultTextWidth(_placeStart);
            float lineHeight = TextContent.DefaultFontSize * 1.33f;
            var origin = new Vector2(MathF.Min(_placeStart.X, _placeEnd.X), _placeStart.Y - lineHeight / 2);
            OpenTextEditor(null, origin, width, "");
        }
        else
        {
            var origin = _placeStart - new Vector2(0, MathContent.DefaultFontSize);
            OpenMathEditor(null, origin, "");
        }
    }

    /// <summary>New text runs to the page's right margin, or a comfortable width on the infinite canvas.</summary>
    private float DefaultTextWidth(Vector2 at)
    {
        if (_settings.Layout == PageLayout.Pages)
        {
            for (int i = 0; i < PageCount; i++)
            {
                var page = PageGeometry.PageRect(_settings.Size, i);
                if (page.Contains(at)) return Math.Clamp(page.Right - 48 - at.X, 120, 640);
            }
        }
        return NewTextWidth;
    }

    // ------------------------------------------------------------------ editing

    /// <summary>Opens the editor on an existing text or formula block.</summary>
    public void BeginEdit(Stroke block)
    {
        CommitEdit();
        ClearSelection();
        switch (block.Block)
        {
            case TextContent t:
                OpenTextEditor(block, block.Points[0].Position, t.Width, t.Text);
                break;
            case MathContent m:
                OpenMathEditor(block, block.Points[0].Position, m.Latex);
                break;
            case CalcContent k:
                OpenPanelEditor(block, block.Points[0].Position, BlockKind.Calc, k.Source);
                break;
            case PlotContent pl:
                OpenPanelEditor(block, block.Points[0].Position, BlockKind.Plot, pl.Source);
                break;
            case SceneContent sc:
                OpenPanelEditor(block, block.Points[0].Position, BlockKind.Scene, sc.Source);
                break;
            case Turnable3D g:
                OpenPanelEditor(block, block.Points[0].Position, g.Kind, g.Source);
                break;
            case CodeContent cd:
                OpenPanelEditor(block, block.Points[0].Position, BlockKind.Code, cd.Source);
                break;
        }
    }

    public bool CanEditSelection => _selection.Count == 1 && _selection[0].Block is TextContent or MathContent or CalcContent or PlotContent or SceneContent or Turnable3D or CodeContent;

    /// <summary>Edits the one selected text or formula block (the selection bar's Edit button).</summary>
    public bool EditSelection()
    {
        if (_selection.Count != 1 || _selection[0].Block is not (TextContent or MathContent or CalcContent or PlotContent or SceneContent or Turnable3D or CodeContent)) return false;
        BeginEdit(_selection[0]);
        return true;
    }

    private TextBox NewEditorBox(bool mono)
    {
        var box = new TextBox
        {
            IsSpellCheckEnabled = !mono,
            IsTextPredictionEnabled = !mono,
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            FontFamily = new FontFamily(mono ? "Consolas" : BlockRenderer.FontFamily),
        };
        var clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                                    "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            box.Resources[key] = clear;
        box.Resources["TextControlSelectionHighlightColor"] = new SolidColorBrush(Color.FromArgb(0xFF, 0x8A, 0x3E, 0x1B));
        box.Resources["TextControlButtonForeground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        return box;
    }

    private void OpenTextEditor(Stroke? existing, Vector2 origin, float width, string text)
    {
        _editKind = BlockKind.Text;
        _editing = existing;
        _editOrigin = origin;
        _editWidth = width;
        var color = (existing?.Color ?? Pen.Color).ToColor();
        float size = (existing?.Block as TextContent)?.FontSize ?? TextContent.DefaultFontSize;

        var box = NewEditorBox(mono: false);
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.FontSize = size;
        box.Width = width;
        box.Text = text;
        var fg = new SolidColorBrush(color);
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            box.Resources[key] = fg;
        box.Foreground = fg;
        box.KeyDown += OnEditorKeyDown;
        box.LostFocus += OnEditorLostFocus;
        box.SizeChanged += (_, _) => Render();
        AttachEditor(box);
        Diagnostics.Log(existing is null ? "New text box" : "Editing text box");
    }

    private void OpenMathEditor(Stroke? existing, Vector2 origin, string latex) =>
        OpenPanelEditor(existing, origin, BlockKind.Math, latex);

    /// <summary>Opens a calculation or plot at a page point (the Insert menu), ready to type.</summary>
    public void InsertPanelBlock(BlockKind kind, Vector2? at = null, string? text = null)
    {
        CommitEdit();
        ClearSelection();
        var origin = at ?? _view.ToWorld(new Vector2((float)ActualWidth * 0.35f, (float)ActualHeight * 0.3f));
        if (kind is BlockKind.Graph3D or BlockKind.Scene3D) origin = Squagle.Precision.Snapping.ToGrid(origin, _settings);
        string starter = text ?? kind switch
        {
            BlockKind.Plot => "y = sin(x)\nx = -2pi .. 2pi",
            BlockKind.Graph3D => "z = x^2 - y^2\nx = -3 .. 3\ny = -3 .. 3",
            _ => "",
        };
        _codeLanguage = "python";
        OpenPanelEditor(null, origin, kind, starter);
    }

    /// <summary>The source box for formulas, calculations and plots: typed below the block, previewed live.</summary>
    private void OpenPanelEditor(Stroke? existing, Vector2 origin, BlockKind kind, string source)
    {
        _editKind = kind;
        _editing = existing;
        _editOrigin = origin;

        var box = NewEditorBox(mono: true);
        box.AcceptsReturn = kind != BlockKind.Math;
        box.FontSize = 15;
        box.Width = kind == BlockKind.Code ? 520 : 360;
        if (kind != BlockKind.Math) { box.MinHeight = 66; box.MaxHeight = 320; }
        if (kind == BlockKind.Code)
        {
            box.FontSize = 13;
            box.MaxHeight = 420;
            // Tab indents instead of moving focus out of the box.
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != VirtualKey.Tab) return;
                int at = box.SelectionStart;
                box.Text = box.Text.Remove(at, box.SelectionLength).Insert(at, "    ");
                box.SelectionStart = at + 4;
                e.Handled = true;
            };
        }
        box.PlaceholderText = kind switch
        {
            BlockKind.Code => "Code: Python, MATLAB or C\nTab indents  ·  Ctrl+Enter places",
            BlockKind.Calc => "One line each, e.g.\nL = 1.5\nF = 2000\nM = F L",
            BlockKind.Scene => "One number each, e.g.\nP = 10 kN\nNames left out come from the page",
            BlockKind.Graph3D => "A surface and ranges, e.g.\nz = sin(x) cos(y)\nx = -3 .. 3\ny = -3 .. 3",
            BlockKind.Scene3D => "One a line, e.g.\nF = 3i + 4j + 5k kN at (0, 0, 2)\nr = (2, 1, 0) m\nM = r x F\nsum\nbox 2 1 1\ncylinder r=1 h=3\ntube R=1 r=0.8 h=2",
            BlockKind.Plot => "Curves and ranges, e.g.\ny = x^2 / 4\nx = -5 .. 5",
            _ => @"LaTeX, e.g. \frac{a}{b}",
        };
        box.Text = source;
        var fg = new SolidColorBrush(Color.FromArgb(255, 0xE8, 0xE6, 0xE1));
        foreach (var key in new[] { "TextControlForeground", "TextControlForegroundPointerOver", "TextControlForegroundFocused" })
            box.Resources[key] = fg;
        box.Foreground = fg;
        box.Resources["TextControlPlaceholderForeground"] = new SolidColorBrush(Color.FromArgb(255, 0x9C, 0x98, 0x90));
        box.Resources["TextControlPlaceholderForegroundFocused"] = new SolidColorBrush(Color.FromArgb(255, 0x9C, 0x98, 0x90));
        box.KeyDown += OnEditorKeyDown;
        box.LostFocus += OnEditorLostFocus;
        box.TextChanged += (_, _) => UpdateMathPreview();

        _mathStatus = new TextBlock
        {
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x9C, 0x98, 0x90)),
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 360,
        };
        var stack = new StackPanel { Spacing = 6 };
        if (kind == BlockKind.Code)
        {
            _codeLanguage = (existing?.Block as CodeContent)?.Language ?? (source.Length > 0 ? Squagle.Code.CodeHighlighter.Guess(source) : "python");
            stack.Children.Add(LanguageRow());
        }
        stack.Children.Add(box);
        stack.Children.Add(_mathStatus);
        _mathPanel = new Border
        {
            Child = stack,
            Padding = new Thickness(10, 8, 10, 8),
            CornerRadius = new CornerRadius(8),
            Background = new SolidColorBrush(Color.FromArgb(0xF5, 0x21, 0x1F, 0x1D)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x2C, 0x2A, 0x27)),
            BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _mathPanel.PointerPressed += (_, e) => e.Handled = true; // clicks on the panel stay in the panel
        AttachEditor(box, _mathPanel);
        UpdateMathPreview();
        Diagnostics.Log((existing is null ? "New " : "Editing ") + kind.ToString().ToLowerInvariant());
    }

    private string _codeLanguage = "python";

    /// <summary>Python / MATLAB / C / Text toggles above the code box.</summary>
    private StackPanel LanguageRow()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var buttons = new List<ToggleButton>();
        foreach (var lang in Squagle.Code.CodeHighlighter.Languages)
        {
            var b = new ToggleButton
            {
                Content = Squagle.Code.CodeHighlighter.Label(lang),
                IsChecked = lang == _codeLanguage,
                FontSize = 12,
                Padding = new Thickness(10, 3, 10, 4),
                MinHeight = 0,
                CornerRadius = new CornerRadius(4),
            };
            b.Click += (_, _) =>
            {
                _codeLanguage = lang;
                foreach (var o in buttons) o.IsChecked = ReferenceEquals(o, b);
                UpdateMathPreview();
                _editor?.Focus(FocusState.Programmatic);
            };
            buttons.Add(b);
            row.Children.Add(b);
        }
        return row;
    }

    private void AttachEditor(TextBox box, FrameworkElement? host = null)
    {
        _editor = box;
        Children.Add(host ?? box);
        if (_editing is not null)
        {
            _hidden = new HashSet<Stroke> { _editing };
            _tiles?.Invalidate(_editing.Bounds);
            InvalidateDry();
        }
        PositionEditor();
        box.Loaded += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.SelectionStart = box.Text.Length;
        };
        Render();
    }

    /// <summary>Keeps the edit box on its block while the page pans, zooms or turns.</summary>
    private void PositionEditor()
    {
        if (_editor is null) return;
        if (_editKind == BlockKind.Text)
        {
            // The box is laid out at the block's own size and scaled and turned like the page,
            // so its line breaks match the drawn text exactly.
            Matrix3x2 frame = _editing is not null ? _editing.BlockToWorld : Matrix3x2.CreateTranslation(_editOrigin);
            var m = frame * _view.WorldToScreen;
            var origin = m.Translation;
            float sx = new Vector2(m.M11, m.M12).Length();
            float angle = MathF.Atan2(m.M12, m.M11) * 180 / MathF.PI;
            _editor.RenderTransform = new CompositeTransform
            {
                ScaleX = sx,
                ScaleY = sx,
                Rotation = angle,
                TranslateX = origin.X,
                TranslateY = origin.Y,
            };
        }
        else if (_mathPanel is not null)
        {
            // The formula box stays upright, just under the formula.
            var b = (_editPreview ?? _editing)?.Bounds ?? new RectF(_editOrigin.X, _editOrigin.Y, 40, MathContent.DefaultFontSize * 2);
            var r = b.Transform(_view.WorldToScreen);
            double x = Math.Clamp(r.X, 8, Math.Max(8, ActualWidth - 400));
            double y = r.Bottom + 10;
            if (y > ActualHeight - 110) y = Math.Max(8, r.Y - 110);
            _mathPanel.RenderTransform = new TranslateTransform { X = x, Y = y };
        }
    }

    /// <summary>The block a panel's source makes, and the hint or error to show under the box.</summary>
    private (BlockContent? Content, string Status, bool Ok) PanelContent(string source)
    {
        source = _editKind == BlockKind.Math ? source.Trim() : source.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        if (source.Trim().Length == 0)
            return (null, _editKind switch
            {
                BlockKind.Calc => "Type a calculation  ·  Esc to cancel",
                BlockKind.Graph3D => "Type a surface  ·  Esc to cancel",
                BlockKind.Scene3D => "Type a vector or a solid  ·  Esc to cancel",
                BlockKind.Plot => "Type a curve  ·  Esc to cancel",
                BlockKind.Code => "Type or paste code  ·  Esc to cancel",
                _ => "Type a formula  ·  Esc to cancel",
            }, true);
        switch (_editKind)
        {
            case BlockKind.Calc:
            {
                var old = _editing?.Block as CalcContent;
                float size = old?.FontSize ?? CalcContent.DefaultFontSize;
                var (w, h) = BlockRenderer.CalcSize(source, size, EditScope());
                var errors = Squagle.Calc.Calculator.Run(source, EditScope()).Count(l => l.Error is not null);
                return (new CalcContent(source, size, w, h),
                    errors == 0 ? "Ctrl+Enter to place  ·  Esc to cancel" : $"{errors} line{(errors == 1 ? "" : "s")} can't be worked out yet", errors == 0);
            }
            case BlockKind.Code:
            {
                var old = _editing?.Block as CodeContent;
                float size = old?.FontSize ?? CodeContent.DefaultFontSize;
                // Output belongs to the code that made it: changing the code clears it.
                string output = old is not null && old.Source == source && old.Language == _codeLanguage ? old.Output : "";
                var (w, h) = BlockRenderer.CodeSize(source, output, size);
                string hint = _codeLanguage == "python" ? "Ctrl+Enter to place, then Run on the selection bar  ·  Esc to cancel" : "Ctrl+Enter to place  ·  Esc to cancel";
                return (new CodeContent(_codeLanguage, source, output, size, w, h), hint, true);
            }
            case BlockKind.Plot:
            {
                var old = _editing?.Block as PlotContent;
                var spec = Squagle.Calc.PlotSpec.Parse(source, EditScope());
                return (new PlotContent(source, old?.Width ?? PlotContent.DefaultWidth, old?.Height ?? PlotContent.DefaultHeight),
                    spec.Errors.Count == 0 ? "Ctrl+Enter to place  ·  Esc to cancel" : spec.Errors[0], spec.Errors.Count == 0);
            }
            case BlockKind.Graph3D:
            {
                var spec = Squagle.Calc.SurfaceSpec.Parse(source, EditScope());
                return (Graph3DContent.Of(source, (_editing?.Block as Graph3DContent)?.View),
                    spec.Errors.Count == 0 ? "Ctrl+Enter to place  ·  Esc to cancel" : spec.Errors[0], spec.Errors.Count == 0);
            }
            case BlockKind.Scene3D:
            {
                var space = Squagle.Calc.Scene3D.Parse(source, EditScope());
                return (Scene3DContent.Of(source, (_editing?.Block as Scene3DContent)?.View),
                    space.Errors.Count == 0 ? "Ctrl+Enter to place  ·  Esc to cancel" : space.Errors[0], space.Errors.Count == 0);
            }
            case BlockKind.Scene:
            {
                var scene = (SceneContent)_editing!.Block!;
                string? note = Squagle.Calc.Scenes.Work(scene.Scene, source, EditScope()).Note;
                return (SceneContent.Of(scene.Scene, source), note ?? "Ctrl+Enter to place  ·  Esc to cancel", note is null);
            }
            default:
            {
                float size = (_editing?.Block as MathContent)?.FontSize ?? MathContent.DefaultFontSize;
                var (w, h) = BlockRenderer.MathSize(source, size);
                var fig = BlockRenderer.Figure(source, size);
                return (new MathContent(source, size, w, h), fig.Ok ? "Enter to place  ·  Esc to cancel" : fig.Error ?? "", fig.Ok);
            }
        }
    }

    private void UpdateMathPreview()
    {
        if (_editor is null || _editKind == BlockKind.Text) return;
        var dirty = _editPreview?.Bounds ?? RectF.Empty;
        _editPreview = null;
        var (content, status, ok) = PanelContent(_editor.Text);
        if (content is not null)
            _editPreview = _editing is not null ? _editing.WithContent(content) : Stroke.CreateBlock(content, _editOrigin, Pen.Color);
        if (_mathStatus is not null)
        {
            _mathStatus.Text = status;
            _mathStatus.Foreground = new SolidColorBrush(ok ? Color.FromArgb(255, 0x9C, 0x98, 0x90) : Color.FromArgb(255, 0xCC, 0x3A, 0x30));
        }
        PositionEditor();
        Render();
    }

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            // Text: Esc finishes. Formula, calculation, plot: Esc cancels the change.
            if (_editKind != BlockKind.Text) CancelEdit(); else CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter && _editKind is BlockKind.Calc or BlockKind.Plot or BlockKind.Scene or BlockKind.Graph3D or BlockKind.Scene3D or BlockKind.Code &&
                 Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down))
        {
            CommitEdit();
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter && _editKind == BlockKind.Math)
        {
            var fig = BlockRenderer.Figure(_editor!.Text.Trim(), MathContent.DefaultFontSize);
            if (fig.Ok || _editor.Text.Trim().Length == 0) CommitEdit();
            e.Handled = true;
        }
    }

    private void OnEditorLostFocus(object sender, RoutedEventArgs e)
    {
        // Focus moving into the formula panel itself (or a flyout) isn't leaving.
        if (_committing || _editor is null) return;
        var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
        if (focused is not null && _mathPanel is not null && IsInside(focused, _mathPanel)) return;
        CommitEdit();
    }

    private static bool IsInside(DependencyObject e, DependencyObject container)
    {
        for (var d = e; d is not null; d = VisualTreeHelper.GetParent(d))
            if (ReferenceEquals(d, container)) return true;
        return false;
    }

    /// <summary>Saves the open text or formula box as one undo step. Empty text removes the block.</summary>
    public void CommitEdit()
    {
        KeepLive();
        Sleep3D(keep: true);
        if (_editor is null || _committing) return;
        _committing = true;
        try
        {
            var existing = _editing;
            BlockContent? content = null;
            if (_editKind == BlockKind.Text)
            {
                string text = _editor.Text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n', ' ');
                if (text.Length > 0)
                {
                    var old = existing?.Block as TextContent;
                    float size = old?.FontSize ?? TextContent.DefaultFontSize;
                    float width = old?.Width ?? _editWidth;
                    content = old is not null && old.Text == text ? old : new TextContent(text, size, width, BlockRenderer.MeasureText(text, size, width));
                }
            }
            else
            {
                var (made, _, _) = PanelContent(_editor.Text);
                content = made;
                if (existing?.Block is { } prior && made is not null && SameSource(prior, made)) content = prior;
                // A plot keeps the size it was resized to; others take their new natural size.
            }

            CloseEditor();

            if (existing is null)
            {
                if (content is null) return;
                var block = Stroke.CreateBlock(content, _editOrigin, Pen.Color);
                Document.Add(block);
                Document.Commit(new AddOp(new[] { block }));
                Diagnostics.Log($"Added {content.Kind.ToString().ToLowerInvariant()} block");
            }
            else if (content is null)
            {
                Document.Remove(existing);
                Document.Commit(new EraseOp(new[] { existing }));
            }
            else if (!ReferenceEquals(content, existing.Block))
            {
                var edited = existing.WithContent(content);
                Document.Remove(existing);
                Document.Add(edited);
                Document.Commit(new ReplaceOp(new[] { existing }, new[] { edited }));
                LearnFormulaFix(existing, edited);
            }
        }
        finally
        {
            _committing = false;
        }
    }

    private static bool SameSource(BlockContent a, BlockContent b) => (a, b) switch
    {
        (MathContent x, MathContent y) => x.Latex == y.Latex,
        (CalcContent x, CalcContent y) => x.Source == y.Source,
        (PlotContent x, PlotContent y) => x.Source == y.Source,
        (SceneContent x, SceneContent y) => x.Source == y.Source,
        (Turnable3D x, Turnable3D y) => x.Source == y.Source,
        (CodeContent x, CodeContent y) => x.Source == y.Source && x.Language == y.Language,
        _ => false,
    };

    /// <summary>Closes the box without saving the change.</summary>
    public void CancelEdit()
    {
        if (_editor is null) return;
        _committing = true;
        try { CloseEditor(); } finally { _committing = false; }
    }

    private void CloseEditor()
    {
        var host = (FrameworkElement?)_mathPanel ?? _editor;
        if (host is not null) Children.Remove(host);
        var dirty = _editPreview?.Bounds ?? RectF.Empty;
        if (_editing is not null)
        {
            dirty = dirty.Union(_editing.Bounds);
            _hidden = null;
        }
        _editor = null;
        _mathPanel = null;
        _mathStatus = null;
        _editPreview = null;
        _editing = null;
        if (!dirty.IsEmpty) _tiles?.Invalidate(dirty);
        InvalidateDry();
        Render();
        Focus(FocusState.Programmatic);
    }

    /// <summary>The open block's frame, and a formula's live preview, drawn in world coordinates.</summary>
    private void DrawEditing(CanvasDrawingSession ds)
    {
        if (_editor is null) return;
        float px = 1f / _view.Scale;
        if (_editKind != BlockKind.Text)
        {
            if (_editPreview is not null)
            {
                BlockRenderer.Draw(ds, _editPreview);
                var c = _editPreview.BlockCorners();
                for (int i = 0; i < 4; i++) ds.DrawLine(c[i], c[(i + 1) % 4], EditFrame, 1.2f * px, Dashed);
            }
            else
            {
                ds.DrawLine(_editOrigin, _editOrigin + new Vector2(0, MathContent.DefaultFontSize * 1.6f), EditFrame, 1.5f * px);
            }
            return;
        }

        float width = (_editing?.Block as TextContent)?.Width ?? _editWidth;
        float height = (float)_editor.ActualHeight;
        if (_editing?.Block is TextContent t) height = MathF.Max(height, t.Height);
        var frame = _editing is not null ? _editing.BlockToWorld : Matrix3x2.CreateTranslation(_editOrigin);
        Vector2[] local = [new(-4, -3), new(width + 4, -3), new(width + 4, height + 3), new(-4, height + 3)];
        var w = local.Select(p => Vector2.Transform(p, frame)).ToArray();
        for (int i = 0; i < 4; i++) ds.DrawLine(w[i], w[(i + 1) % 4], EditFrame, 1.2f * px, Dashed);
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>Adds a picture centred on a page point (or the middle of the view), selected so it can be moved at once.</summary>
    public async Task<bool> InsertPictureAsync(byte[] bytes, Vector2? worldCentre = null)
    {
        if (BlockRenderer.Assets is not { } assets) return false;
        CommitEdit();
        CanvasBitmap bitmap;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            bitmap = await CanvasBitmap.LoadAsync(_device, stream, 96);
        }
        catch (Exception ex)
        {
            Notice?.Invoke("That file isn't a picture Squagle can read.");
            Diagnostics.Log($"Picture failed to decode: {ex.Message}");
            return false;
        }

        // Keep PNG and JPEG as they are; convert anything else, and shrink very large pictures, to PNG.
        var px = bitmap.SizeInPixels;
        bool keep = (IsPng(bytes) || IsJpeg(bytes)) && px.Width <= MaxPicturePixels && px.Height <= MaxPicturePixels;
        string mime = IsJpeg(bytes) ? "image/jpeg" : "image/png";
        if (!keep)
        {
            float shrink = MathF.Min(1, MaxPicturePixels / (float)Math.Max(px.Width, px.Height));
            int w = Math.Max(1, (int)(px.Width * shrink)), h = Math.Max(1, (int)(px.Height * shrink));
            using var target = new CanvasRenderTarget(_device, w, h, 96);
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(Color.FromArgb(0, 0, 0, 0));
                ds.DrawImage(bitmap, new Windows.Foundation.Rect(0, 0, w, h), bitmap.Bounds, 1, CanvasImageInterpolation.HighQualityCubic);
            }
            using var output = new InMemoryRandomAccessStream();
            await target.SaveAsync(output, CanvasBitmapFileFormat.Png);
            bytes = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            mime = "image/png";
            bitmap.Dispose();
            output.Seek(0);
            bitmap = await CanvasBitmap.LoadAsync(_device, output, 96);
            px = bitmap.SizeInPixels;
        }

        string id = assets.Put(bytes, mime);
        BlockRenderer.Prime(id, bitmap);

        float width = MathF.Min(px.Width, MaxPictureWidth);
        float height = width * px.Height / MathF.Max(1, px.Width);
        if (height > MaxPictureHeight)
        {
            width *= MaxPictureHeight / height;
            height = MaxPictureHeight;
        }
        var centre = worldCentre ?? _view.ToWorld(new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
        var block = Stroke.CreateBlock(new ImageContent(id, (int)px.Width, (int)px.Height, width, height),
            centre - new Vector2(width / 2, height / 2), 0xFFFFFFFF);
        Document.Add(block);
        Document.Commit(new AddOp(new[] { block }));
        Select(new[] { block });
        Diagnostics.Log($"Added picture {px.Width}x{px.Height} ({bytes.Length / 1024} KB)");
        return true;
    }

    public Task<bool> InsertPictureFileAsync(StorageFile file, Vector2? worldCentre = null) => InsertFileAsync(file, worldCentre);

    private async Task<bool> InsertFileAsync(StorageFile file, Vector2? worldCentre)
    {
        var buffer = await FileIO.ReadBufferAsync(file);
        return await InsertPictureAsync(buffer.ToArray(), worldCentre);
    }

    private static bool IsPng(byte[] b) => b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47;
    private static bool IsJpeg(byte[] b) => b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".jxr"];

    public static bool IsPictureFile(IStorageItem item) =>
        item is StorageFile f && PictureExtensions.Contains(Path.GetExtension(f.Name).ToLowerInvariant());

    /// <summary>
    /// Test panel and CI: a heading, a formula and a generated picture near the top of the view, so a
    /// screenshot shows that text, LaTeX and pictures draw and survive a restart.
    /// </summary>
    public async Task AddSampleBlocksAsync()
    {
        var at = _view.ToWorld(new Vector2((float)ActualWidth * 0.3f, 140));
        float width = 360;
        string text = "Sample: cantilever with an end load";
        var heading = Stroke.CreateBlock(new TextContent(text, 20, width, BlockRenderer.MeasureText(text, 20, width)), at, 0xFFEDEBE6);
        string latex = @"\delta_{max} = \frac{P L^3}{3 E I}";
        var (mw, mh) = BlockRenderer.MathSize(latex, MathContent.DefaultFontSize);
        var formula = Stroke.CreateBlock(new MathContent(latex, MathContent.DefaultFontSize, mw, mh), at + new Vector2(0, 48), 0xFFFF7A1A);
        string calcSrc = "P = 2000\nL = 1.5\nE = 200e9\nI = 8.33e-6\ndelta = P L^3 / (3 E I)\nsin(30 deg)";
        var (cw, ch) = BlockRenderer.CalcSize(calcSrc, CalcContent.DefaultFontSize);
        var calc = Stroke.CreateBlock(new CalcContent(calcSrc, CalcContent.DefaultFontSize, cw, ch), at + new Vector2(width + 60, 0), 0xFFEDEBE6);
        var plot = Stroke.CreateBlock(new PlotContent("y = sin(x)\ny = P x^2 / 16000 - 1\nx = -2pi .. 2pi", PlotContent.DefaultWidth, PlotContent.DefaultHeight),
            at + new Vector2(width + 60, ch + 30), 0xFFEDEBE6);
        string py = "import math\n\n# deflection along the beam\nfor x in (0.5, 1.0, 1.5):\n    print(f\"x = {x} m: {2000 * x**2 / 6:.1f}\")";
        var (pw, ph) = BlockRenderer.CodeSize(py, "", CodeContent.DefaultFontSize);
        var code = Stroke.CreateBlock(new CodeContent("python", py, "", CodeContent.DefaultFontSize, pw, ph),
            at + new Vector2(0, 48 + mh + 200), 0xFFEDEBE6);
        var symAt = at + new Vector2(0, 48 + mh + 200 + ph + 30);
        var wall = Stroke.CreateBlock(new SymbolContent("fixed", 20, 64), symAt, 0xFFEDEBE6);
        var spring = Stroke.CreateBlock(new SymbolContent("spring", 90, 24), symAt + new Vector2(14, 20), 0xFFEDEBE6);
        var mass = Stroke.CreateBlock(new SymbolContent("mass", 56, 44), symAt + new Vector2(104, 10), 0xFFEDEBE6);
        var res = Stroke.CreateBlock(new SymbolContent("resistor", 90, 24), symAt + new Vector2(200, 20), 0xFFEDEBE6);
        var cap = Stroke.CreateBlock(new SymbolContent("capacitor", 90, 32), symAt + new Vector2(290, 16), 0xFFEDEBE6);
        var gnd = Stroke.CreateBlock(new SymbolContent("pin", 44, 40), symAt + new Vector2(390, 14), 0xFFEDEBE6);
        var all = new[] { heading, formula, calc, plot, code, wall, spring, mass, res, cap, gnd };
        Document.Add(all);
        Document.Commit(new AddOp(all));

        using var target = new CanvasRenderTarget(_device, 240, 120, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Color.FromArgb(255, 0x26, 0x24, 0x21));
            ds.FillRectangle(20, 70, 200, 12, Color.FromArgb(255, 0x9C, 0x98, 0x90));
            ds.FillRectangle(10, 20, 10, 80, Color.FromArgb(255, 0x5A, 0x58, 0x54));
            ds.DrawLine(215, 40, 215, 68, Color.FromArgb(255, 0xFF, 0xC8, 0x3D), 3);
            ds.DrawLine(208, 58, 215, 68, Color.FromArgb(255, 0xFF, 0xC8, 0x3D), 3);
            ds.DrawLine(222, 58, 215, 68, Color.FromArgb(255, 0xFF, 0xC8, 0x3D), 3);
        }
        using var png = new InMemoryRandomAccessStream();
        await target.SaveAsync(png, CanvasBitmapFileFormat.Png);
        var bytes = new byte[png.Size];
        png.Seek(0);
        await png.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        await InsertPictureAsync(bytes, at + new Vector2(width / 2 + 0, 48 + mh + 80));
        ClearSelection();
    }

    // ------------------------------------------------------------------ clipboard

    /// <summary>
    /// Ctrl+V: a picture or text copied in another app is added as a block; strokes copied in Squagle are
    /// pasted as ink. Whatever was copied last wins.
    /// </summary>
    public async Task PasteAsync()
    {
        if (_editor is not null) return; // the text box pastes for itself
        DataPackageView content;
        try { content = Clipboard.GetContent(); }
        catch (Exception) { Paste(); return; }

        try
        {
            if (content.Contains(InkClipboardFormat))
            {
                Paste();
            }
            else if (content.Contains(StandardDataFormats.Bitmap))
            {
                var reference = await content.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var bytes = new byte[stream.Size];
                await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                await InsertPictureAsync(bytes);
            }
            else if (content.Contains(StandardDataFormats.StorageItems))
            {
                var items = await content.GetStorageItemsAsync();
                var pictures = items.Where(IsPictureFile).Cast<StorageFile>().ToList();
                if (pictures.Count == 0) { Paste(); return; }
                await InsertFilesAsync(pictures, null);
            }
            else if (content.Contains(StandardDataFormats.Text))
            {
                string text = (await content.GetTextAsync()).Replace("\r\n", "\n").Trim();
                if (text.Length == 0) { Paste(); return; }
                InsertText(text);
            }
            else
            {
                Paste();
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log($"Paste failed: {ex.Message}");
            Paste();
        }
    }

    /// <summary>A text block in the middle of the view (periodic table, molar mass), selected so it can be moved.</summary>
    public void InsertTextBlock(string text)
    {
        CommitEdit();
        InsertText(text);
    }

    /// <summary>Pasted text becomes a text block in the middle of the view.</summary>
    private void InsertText(string text)
    {
        var centre = _view.ToWorld(new Vector2((float)ActualWidth / 2, (float)ActualHeight / 2));
        float width = DefaultTextWidth(centre);
        float size = TextContent.DefaultFontSize;
        var content = new TextContent(text, size, width, BlockRenderer.MeasureText(text, size, width));
        var block = Stroke.CreateBlock(content, centre - new Vector2(width / 2, 0), Pen.Color);
        Document.Add(block);
        Document.Commit(new AddOp(new[] { block }));
        Select(new[] { block });
    }

    /// <summary>Marks the system clipboard so Ctrl+V knows ink was copied last, and offers the text of any blocks to other apps.</summary>
    private void PublishClipboard(IReadOnlyList<Stroke> copied)
    {
        try
        {
            var package = new DataPackage();
            package.SetData(InkClipboardFormat, DateTime.UtcNow.Ticks.ToString());
            var text = string.Join("\n\n", copied.Select(s => s.Block switch
            {
                TextContent t => t.Text,
                MathContent m => m.Latex,
                _ => null,
            }).Where(t => t is not null));
            if (text.Length > 0) package.SetText(text);
            Clipboard.SetContent(package);
        }
        catch (Exception ex)
        {
            Diagnostics.Log($"Clipboard unavailable: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ drag and drop

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Bitmap))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Add to page";
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var at = e.GetPosition(this);
            var world = _view.ToWorld(new Vector2((float)at.X, (float)at.Y));
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var pictures = items.Where(IsPictureFile).Cast<StorageFile>().ToList();
                var pdfs = items.OfType<StorageFile>().Where(f => f.FileType.Equals(".pdf", StringComparison.OrdinalIgnoreCase)).ToList();
                foreach (var pdf in pdfs) PdfDropped?.Invoke(pdf);
                bool slides = items.OfType<StorageFile>().Any(f => f.FileType.ToLowerInvariant() is ".pptx" or ".ppt" or ".key" or ".odp");
                if (slides) Notice?.Invoke("Slides come in as PDF: in PowerPoint use File > Export > PDF, then drop the PDF here.");
                else if (pictures.Count == 0 && pdfs.Count == 0) Notice?.Invoke("Pictures and PDFs can be dropped onto a page.");
                await InsertFilesAsync(pictures, world);
            }
            else if (e.DataView.Contains(StandardDataFormats.Bitmap))
            {
                var reference = await e.DataView.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var bytes = new byte[stream.Size];
                await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
                await InsertPictureAsync(bytes, world);
            }
        }
        catch (Exception ex)
        {
            Diagnostics.Log($"Drop failed: {ex.Message}");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task InsertFilesAsync(IReadOnlyList<StorageFile> files, Vector2? at)
    {
        var step = new Vector2(32, 32) / _view.Scale;
        for (int i = 0; i < files.Count; i++)
            await InsertFileAsync(files[i], at is { } p ? p + step * i : null);
    }
}
