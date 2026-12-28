using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

public partial class ObjectEditorViewTests
{
    private const string Table = "building_levels_tables";
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly TableSource Vanilla = new(SourceKind.Vanilla, "db.pack", @"D:\game\db.pack");

    private static ObjectId Id(string key) => new(Table, [key]);

    private static FieldValue Plain(string name, string text) => new(name, FieldType.StringU8, text, null, ReferenceResolution.None, null, null);

    private static ObjectRow Row(string value) => new([Plain("effect", value)], new RowProvenance(Vanilla, [], false, false), null, null);

    private static ObjectView View(string key, string value) => new(
        Id(key), Row(value), [],
        [new ObjectSection("a_tables", "building", false, [Row("1"), Row("2")])],
        [], new LoadOrder([Vanilla], null, []), [Table]);

    private static ObjectBuildResult Result(string key = "a", string value = "v") => new(
        View(key, value), new LoadOrder([Vanilla], null, []), null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
        new LocTable(new Dictionary<string, LocText>(), []));

    private static readonly ObjectId Chain = new("building_chains_tables", ["chain1"]);

    // The root has a reference field that resolves, so its line carries a Link span.
    private static ObjectBuildResult LinkResult()
    {
        var link = new FieldValue("chain", FieldType.StringU8, "chain1", new TableReference("building_chains_tables", "key"),
            ReferenceResolution.Found, Chain, null);
        var root = new ObjectRow([Plain("effect", "v"), link], new RowProvenance(Vanilla, [], false, false), null, null);
        var view = new ObjectView(Id("a"), root, [], [], [], new LoadOrder([Vanilla], null, []), [Table]);
        return new ObjectBuildResult(view, new LoadOrder([Vanilla], null, []), null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
    }

    private sealed class FakeSystemTheme : ISystemThemeSource { public bool IsDark() => false; }

    private static ObjectTabViewModel Tab(ObjectBuildResult? result = null)
    {
        var tab = new ObjectTabViewModel(Texts, _ => { }, [new ObjectRef(Table, ["a"], null)], 0, key => key);
        tab.ApplyResult(result ?? Result());
        return tab;
    }

    // The view inside a shown window with the tab as DataContext. The test host has no Application, so the styles of Controls.xaml go into the view's resources.
    internal static (ObjectEditorView View, Window Window) Create(ObjectTabViewModel tab)
    {
        var view = new ObjectEditorView { DataContext = tab };
        var theme = new ResourceDictionary();
        new ThemeManager(theme, new FakeSystemTheme()).Apply(ThemeChoice.Light);
        view.Resources.MergedDictionaries.Add(theme);
        view.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(File.ReadAllText(
            Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        var window = new Window { Width = 600, Height = 400, Content = view };
        window.Show();
        Pump(window);
        return (view, window);
    }

    internal static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    [Fact] public void The_editor_shows_the_text_of_the_tab_and_follows_a_new_result() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            Assert.Equal(tab.BaselineText, view.Editor.Text);
            tab.ApplyResult(Result("a", "changed value"));
            Pump(window);
            Assert.Equal(tab.BaselineText, view.Editor.Text);
            Assert.Contains("changed value", view.Editor.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Typing_updates_the_text_of_the_tab() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            Assert.EndsWith("  x = 1", tab.Text);
            Assert.True(tab.HasUnappliedText);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_head_line_is_read_only_and_the_rest_is_not() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var provider = view.Editor.TextArea.ReadOnlySectionProvider;
            Assert.False(provider.CanInsert(1));
            Assert.True(provider.CanInsert(tab.HeadLineLength));
            Assert.True(provider.CanInsert(view.Editor.Document.TextLength));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_editor_has_no_undo_stack_and_no_undo_command_binding() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            Assert.False(view.Editor.CanUndo);
            Assert.DoesNotContain(view.Editor.TextArea.CommandBindings.Cast<CommandBinding>(),
                binding => binding.Command == ApplicationCommands.Undo || binding.Command == ApplicationCommands.Redo);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Setting_the_text_from_the_tab_does_not_echo_back() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            var textChanges = 0;
            tab.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ObjectTabViewModel.Text))
                {
                    textChanges++;
                }
            };

            tab.DiscardText();
            Assert.Equal(tab.BaselineText, view.Editor.Text);
            Assert.Equal(1, textChanges);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Ctrl_Enter_is_bound_to_the_apply_command_of_the_tab() => Sta.Run(() =>
    {
        var tab = Tab();
        var calls = 0;
        tab.ApplyHandler = _ =>
        {
            calls++;
            return Task.CompletedTask;
        };
        var (view, window) = Create(tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            var binding = view.Editor.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.Return && b.Modifiers == ModifierKeys.Control);
            Assert.Same(tab.ApplyCommand, binding.Command);
            Assert.True(binding.Command.CanExecute(null));
            binding.Command.Execute(null);
            Assert.Equal(1, calls);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_undo_commands_of_the_editor_reach_the_window() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            // The window binds Undo and Redo to the global history; the editor must neither handle them nor stand in their way.
            var ran = new List<RoutedCommand>();
            window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Undo, (_, e) => { ran.Add(ApplicationCommands.Undo); e.Handled = true; }, (_, e) => e.CanExecute = true));
            window.CommandBindings.Add(new CommandBinding(ApplicationCommands.Redo, (_, e) => { ran.Add(ApplicationCommands.Redo); e.Handled = true; }, (_, e) => e.CanExecute = true));
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            var text = view.Editor.Text;

            Assert.True(ApplicationCommands.Undo.CanExecute(null, view.Editor.TextArea));
            ApplicationCommands.Undo.Execute(null, view.Editor.TextArea);
            ApplicationCommands.Redo.Execute(null, view.Editor.TextArea);

            Assert.Equal([ApplicationCommands.Undo, ApplicationCommands.Redo], ran);
            Assert.Equal(text, view.Editor.Text);
            Assert.DoesNotContain(view.Editor.TextArea.InputBindings.OfType<KeyBinding>(), b => b.Command == ApplicationCommands.Undo || b.Command == ApplicationCommands.Redo);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_editor_takes_the_focus_when_the_view_is_loaded() => Sta.Run(() =>
    {
        var (view, window) = Create(Tab());
        try
        {
            Assert.True(view.Editor.TextArea.IsKeyboardFocusWithin || ReferenceEquals(FocusManager.GetFocusedElement(window), view.Editor.TextArea));
        }
        finally
        {
            window.Close();
        }
    });

    // The colour of every text run of a document line, as the editor draws it.
    private static List<(string Text, Brush? Brush)> Runs(ObjectEditorView view, int number)
    {
        var document = view.Editor.Document;
        var line = document.GetLineByNumber(number);
        var visual = view.Editor.TextArea.TextView.GetOrConstructVisualLine(line);
        return visual.Elements.OfType<VisualLineText>()
            .Select(e => (Text: document.GetText(line.Offset + e.RelativeTextOffset, e.DocumentLength), Brush: (Brush?)e.TextRunProperties.ForegroundBrush))
            .ToList();
    }

    internal static int LineOf(ObjectEditorView view, string text)
    {
        var document = view.Editor.Document;
        return document.Lines.First(l => document.GetText(l).Contains(text, StringComparison.Ordinal)).LineNumber;
    }

    [Fact] public void Intact_lines_are_coloured_from_the_baseline_and_changed_lines_from_their_syntax() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var (view, window) = Create(tab);
        try
        {
            var accent = (Brush)view.FindResource("Theme.Accent");
            var muted = (Brush)view.FindResource("Theme.TextMuted");
            var number = LineOf(view, "chain = chain1");

            var intact = Runs(view, number);
            Assert.Contains(intact, run => run.Text == "chain1" && ReferenceEquals(run.Brush, accent));
            Assert.Contains(intact, run => run.Text == "chain" && ReferenceEquals(run.Brush, muted));

            var line = view.Editor.Document.GetLineByNumber(number);
            view.Editor.Document.Replace(line.EndOffset - 1, 1, "2");
            Pump(window);

            var changed = Runs(view, number);
            Assert.DoesNotContain(changed, run => ReferenceEquals(run.Brush, accent));
            Assert.Contains(changed, run => run.Text == "chain" && ReferenceEquals(run.Brush, muted));
        }
        finally
        {
            window.Close();
        }
    });

    private static List<TrailingElement> TrailingsOf(ObjectEditorView view, int number)
    {
        var line = view.Editor.Document.GetLineByNumber(number);
        return view.Editor.TextArea.TextView.GetOrConstructVisualLine(line).Elements.OfType<TrailingElement>().ToList();
    }

    [Fact] public void Intact_lines_show_their_trailing_and_changed_lines_do_not() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var (view, window) = Create(tab);
        try
        {
            var head = Assert.Single(TrailingsOf(view, 1));
            Assert.Contains(head.Pieces, piece => piece.Text.Contains("[db.pack]", StringComparison.Ordinal));
            Assert.Equal(0, head.DocumentLength);
            Assert.Equal(tab.BaselineText, view.Editor.Text);

            var number = LineOf(view, "chain = chain1");
            var line = view.Editor.Document.GetLineByNumber(number);
            view.Editor.Document.Replace(line.EndOffset - 1, 1, "2");
            Pump(window);

            Assert.Empty(TrailingsOf(view, number));
            Assert.Single(TrailingsOf(view, 1));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_caret_cannot_enter_a_trailing() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            view.Editor.TextArea.Caret.Offset = tab.HeadLineLength;
            System.Windows.Documents.EditingCommands.MoveRightByCharacter.Execute(null, view.Editor.TextArea);

            Assert.Equal(tab.HeadLineLength + 1, view.Editor.TextArea.Caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void End_puts_the_caret_in_front_of_the_trailing() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var caret = view.Editor.TextArea.Caret;
            caret.Offset = 0;
            System.Windows.Documents.EditingCommands.MoveToLineEnd.Execute(null, view.Editor.TextArea);
            Pump(window);

            Assert.Equal(tab.HeadLineLength, caret.Offset);
            Assert.Equal(tab.HeadLineLength, caret.VisualColumn);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Shift_End_does_not_select_the_trailing() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            view.Editor.TextArea.Caret.Offset = 0;
            System.Windows.Documents.EditingCommands.SelectToLineEnd.Execute(null, view.Editor.TextArea);
            Pump(window);

            var selection = view.Editor.TextArea.Selection;
            Assert.All(selection.Segments, segment => Assert.True(segment.EndVisualColumn <= tab.HeadLineLength));
            Assert.Equal(tab.Text[..tab.HeadLineLength], selection.GetText());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_caret_position_behind_the_trailing_is_moved_in_front_of_it() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var caret = view.Editor.TextArea.Caret;
            var behind = tab.HeadLineLength + 1;
            caret.Position = new TextViewPosition(1, behind, behind);
            Pump(window);

            Assert.Equal(tab.HeadLineLength, caret.VisualColumn);
            Assert.Equal(tab.HeadLineLength, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_last_shown_line_of_a_folding_keeps_its_trailing() => Sta.Run(() =>
    {
        var tab = Tab(LongResult());
        var (view, window) = Create(tab);
        try
        {
            var folding = Assert.Single(view.Foldings.AllFoldings);
            Assert.True(folding.IsFolded);
            var line = view.Editor.Document.GetLineByOffset(folding.StartOffset);
            var elements = view.Editor.TextArea.TextView.GetOrConstructVisualLine(line).Elements;

            var trailing = elements.ToList().FindIndex(e => e is TrailingElement);
            var folded = elements.ToList().FindIndex(e => e.GetType().Name.Contains("Folding", StringComparison.Ordinal));
            Assert.True(trailing >= 0, "no trailing on the line the folding starts at");
            Assert.True(folded > trailing, "the folding must come after the trailing");
        }
        finally
        {
            window.Close();
        }
    });

    // Load can only delay a timer, so nothing here expects a check to be still missing after some pumping.
    [Fact] public void Typing_schedules_a_check_after_the_delay() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            // Set after Create: the check of the freshly shown block, which a slow Create lets run already, is then not counted.
            var checks = 0;
            var watch = new Stopwatch();
            TimeSpan? first = null;
            tab.CheckHandler = _ =>
            {
                checks++;
                first ??= watch.Elapsed;
                return new ObjectChanges([], [], []);
            };

            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n  x = 1");
            // Sleeping without the dispatcher: no timer can fire before the second input.
            Thread.Sleep(ObjectEditorView.CheckDelay / 2);
            // Started before the input, so that the measured time cannot be shorter than the one of the restarted timer.
            watch.Start();
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "2");
            Assert.Equal(0, checks);

            PumpUntil(window, () => checks >= 1);
            Assert.Equal(1, checks);
            // Without the restart by the second input the check would come after half the delay. 20 ms for the coarse clock of the timer.
            Assert.True(first >= ObjectEditorView.CheckDelay - TimeSpan.FromMilliseconds(20), $"checked after {first?.TotalMilliseconds:F1} ms");

            PumpFor(window, TimeSpan.FromMilliseconds(600));
            Assert.Equal(1, checks);
            Assert.True(tab.IsDiffEmpty);

            view.Editor.Document.Insert(view.Editor.Document.TextLength, "3");
            PumpUntil(window, () => checks >= 2);
            Assert.Equal(2, checks);
        }
        finally
        {
            window.Close();
        }
    });

    // Lets the dispatcher run for the given time, so that timers fire.
    private static void PumpFor(Window window, TimeSpan time)
    {
        var watch = Stopwatch.StartNew();
        PumpUntil(window, () => watch.Elapsed >= time);
    }

    // Lets the dispatcher run until the condition holds, at most 10 seconds; the caller asserts the outcome.
    private static void PumpUntil(Window window, Func<bool> done)
    {
        var limit = Stopwatch.StartNew();
        while (!done() && limit.Elapsed < TimeSpan.FromSeconds(10))
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    private static BlockDiagnostic Diagnostic(int line, DiagnosticSeverity severity) => new(line, severity, DiagnosticKind.InvalidValue, "detail");

    [Fact] public void A_diagnostic_line_is_underlined_in_the_error_colour() => Sta.Run(() =>
    {
        var tab = Tab();
        var diagnostics = new List<BlockDiagnostic>();
        tab.CheckHandler = _ => new ObjectChanges([], [], diagnostics);
        var (view, window) = Create(tab);
        try
        {
            var error = (Brush)view.FindResource("Theme.ObjectError");
            var warning = (Brush)view.FindResource("Theme.Warning");
            Assert.Empty(view.Diagnostics.Underlines());

            diagnostics.Add(Diagnostic(2, DiagnosticSeverity.Warning));
            diagnostics.Add(Diagnostic(3, DiagnosticSeverity.Warning));
            diagnostics.Add(Diagnostic(3, DiagnosticSeverity.Error));
            diagnostics.Add(Diagnostic(500, DiagnosticSeverity.Error));
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            tab.Check();
            Pump(window);

            var underlines = view.Diagnostics.Underlines();
            Assert.Equal([2, 3, 500], underlines.Select(u => u.Line));
            Assert.Same(warning, underlines[0].Brush);
            Assert.Same(error, underlines[1].Brush);

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                view.Diagnostics.Draw(view.Editor.TextArea.TextView, context);
            }

            // Line 500 is not in the document: Draw skips it.
            Assert.NotNull(visual.Drawing);
            Assert.True(visual.Drawing.Children.Count > 0);

            tab.Text = tab.BaselineText;
            Assert.Empty(view.Diagnostics.Underlines());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_tool_tip_of_a_point_comes_from_the_hover_rules() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var diagnostics = new[] { new BlockDiagnostic(2, DiagnosticSeverity.Error, DiagnosticKind.InvalidValue, "expected an integer") };
        tab.CheckHandler = _ => new ObjectChanges([], [], diagnostics);
        var (view, window) = Create(tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            tab.Check();
            Pump(window);
            var textView = view.Editor.TextArea.TextView;
            var number = LineOf(view, "chain = chain1");
            var linkPoint = textView.GetVisualPosition(new TextViewPosition(number, 13), VisualYPosition.LineMiddle) - textView.ScrollOffset;
            var errorPoint = textView.GetVisualPosition(new TextViewPosition(2, 2), VisualYPosition.LineMiddle) - textView.ScrollOffset;

            Assert.Equal(tab.DisplayNameOf(Chain) ?? "building_chains", view.ToolTipAt(new Point(linkPoint.X, linkPoint.Y)));
            Assert.Contains("expected an integer", view.ToolTipAt(new Point(errorPoint.X, errorPoint.Y)));
        }
        finally
        {
            window.Close();
        }
    });

    // 25 rows in one section: it folds after the fifth row.
    private static ObjectBuildResult LongResult()
    {
        var order = new LoadOrder([Vanilla], null, []);
        var rows = Enumerable.Range(0, 25).Select(i => Row("r" + i)).ToArray();
        var view = new ObjectView(Id("a"), Row("v"), [], [new ObjectSection("a_tables", "building", false, rows)], [], order, [Table]);
        return new ObjectBuildResult(view, order, null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
    }

    [Fact] public void Long_sections_are_folded_with_a_more_rows_title_and_unfolding_is_remembered() => Sta.Run(() =>
    {
        var tab = Tab(LongResult());
        var (view, window) = Create(tab);
        try
        {
            var folding = Assert.Single(view.Foldings.AllFoldings);
            Assert.True(folding.IsFolded);
            Assert.Equal(Texts.ObjectsMoreRows(20), folding.Title);
            Assert.False(tab.IsSectionExpanded(0));

            folding.IsFolded = false;
            Pump(window);
            Assert.True(tab.IsSectionExpanded(0));

            tab.ApplyResult(LongResult());
            Pump(window);
            var rebuilt = Assert.Single(view.Foldings.AllFoldings);
            Assert.False(rebuilt.IsFolded);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_folding_follows_an_insert_above_it() => Sta.Run(() =>
    {
        var tab = Tab(LongResult());
        var (view, window) = Create(tab);
        try
        {
            var before = Assert.Single(view.Foldings.AllFoldings).StartOffset;

            view.Editor.Document.Insert(view.Editor.Document.GetLineByNumber(2).Offset, "  new = 1\n");
            Pump(window);

            var folding = Assert.Single(view.Foldings.AllFoldings);
            Assert.Equal(before + "  new = 1\n".Length, folding.StartOffset);
            Assert.True(folding.IsFolded);
        }
        finally
        {
            window.Close();
        }
    });

    internal static Point PointOf(ObjectEditorView view, int line, int column)
    {
        var textView = view.Editor.TextArea.TextView;
        var point = textView.GetVisualPosition(new TextViewPosition(line, column), VisualYPosition.LineMiddle) - textView.ScrollOffset;
        return new Point(point.X + 1, point.Y);
    }

    [Fact] public void Ctrl_click_on_a_link_navigates_and_a_plain_click_does_not() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var builds = 0;
        tab.BuildHandler = _ => builds++;
        var (view, window) = Create(tab);
        try
        {
            var number = LineOf(view, "chain = chain1");
            var onName = PointOf(view, number, 4);
            var onLink = PointOf(view, number, 13);

            Assert.False(view.TryOpenLinkAt(onName, false));
            Assert.Equal(0, tab.Position);

            Assert.True(view.TryOpenLinkAt(onLink, false));
            Assert.Equal((1, 1), (tab.Position, builds));
            Assert.Equal(Chain, tab.Current.ToObjectId());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_changed_line_is_not_a_link() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var (view, window) = Create(tab);
        try
        {
            var number = LineOf(view, "chain = chain1");
            var line = view.Editor.Document.GetLineByNumber(number);
            view.Editor.Document.Replace(line.EndOffset - 1, 1, "2");
            Pump(window);

            Assert.False(view.TryOpenLinkAt(PointOf(view, number, 13), false));
            Assert.Equal(0, tab.Position);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Shift_or_middle_opens_a_new_tab() => Sta.Run(() =>
    {
        var tab = Tab(LinkResult());
        var opened = new List<ObjectRef>();
        tab.OpenHandler = (_, target, newTab) =>
        {
            Assert.True(newTab);
            opened.Add(target);
        };
        var (view, window) = Create(tab);
        try
        {
            var number = LineOf(view, "chain = chain1");

            Assert.True(view.TryOpenLinkAt(PointOf(view, number, 13), true));

            Assert.Equal(Chain, Assert.Single(opened).ToObjectId());
            Assert.Equal(0, tab.Position);
            Assert.Single(tab.History);
        }
        finally
        {
            window.Close();
        }
    });

    // A build with a warning: the block has an empty annotation line under the head that holds only a trailing.
    private static ObjectBuildResult WarningResult()
    {
        var order = new LoadOrder([Vanilla], null, []);
        var view = new ObjectView(Id("a"), Row("v"), [], [], [new ObjectWarning(ObjectWarningKind.SourceProblem, null, "a source problem")], order, [Table]);
        return new ObjectBuildResult(view, order, null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
    }

    [Fact] public void The_caret_can_enter_and_leave_a_line_that_holds_only_a_trailing() => Sta.Run(() =>
    {
        var tab = Tab(WarningResult());
        var (view, window) = Create(tab);
        try
        {
            var area = view.Editor.TextArea;
            var document = view.Editor.Document;
            Assert.Equal(0, document.GetLineByNumber(2).Length);
            Assert.Single(TrailingsOf(view, 2));

            area.Caret.Offset = 0;
            System.Windows.Documents.EditingCommands.MoveDownByLine.Execute(null, area);
            Pump(window);
            Assert.Equal(2, area.Caret.Line);

            area.Caret.Position = new TextViewPosition(2, 1);
            System.Windows.Documents.EditingCommands.MoveRightByCharacter.Execute(null, area);
            Pump(window);
            Assert.Equal(3, area.Caret.Line);

            System.Windows.Documents.EditingCommands.MoveLeftByCharacter.Execute(null, area);
            Pump(window);
            Assert.Equal(2, area.Caret.Line);
            System.Windows.Documents.EditingCommands.MoveUpByLine.Execute(null, area);
            Pump(window);
            Assert.Equal(1, area.Caret.Line);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_tab_with_unapplied_text_shows_colours_trailings_and_foldings_when_its_view_is_made_again() => Sta.Run(() =>
    {
        var tab = Tab(LongResult());
        var number = 2;
        var (first, firstWindow) = Create(tab);
        try
        {
            var line = first.Editor.Document.GetLineByNumber(number);
            first.Editor.Document.Replace(line.Offset, line.Length, "  effect = changed");
        }
        finally
        {
            firstWindow.Close();
        }

        Assert.True(tab.HasUnappliedText);
        var (view, window) = Create(tab);
        try
        {
            Assert.Equal(tab.Text, view.Editor.Text);
            Assert.Single(TrailingsOf(view, 1));
            Assert.Empty(TrailingsOf(view, number));
            var folding = Assert.Single(view.Foldings.AllFoldings);
            Assert.True(folding.IsFolded);
            Assert.Single(TrailingsOf(view, 4));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_context_menu_of_the_editor_offers_copy_as() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var menu = Assert.IsType<System.Windows.Controls.ContextMenu>(view.Editor.ContextMenu);
            menu.PlacementTarget = view.Editor;
            menu.IsOpen = true;
            Pump(window);
            var items = menu.Items.OfType<System.Windows.Controls.MenuItem>().ToList();
            Assert.Equal([ApplicationCommands.Cut, ApplicationCommands.Copy, ApplicationCommands.Paste, tab.CopyCommand], items.Select(item => item.Command));
            Assert.Equal([Texts.ObjectsEditorCut, Texts.ObjectsEditorCopy, Texts.ObjectsEditorPaste, Texts.ObjectsCopyAs], items.Select(item => item.Header));
            menu.IsOpen = false;
        }
        finally
        {
            window.Close();
        }
    });

    // ---- the bridge to the catalog: caret section, insert, jump, append -----------------------------------------------------------

    // Two list rows with a field line each: 1 head, 2 "  effect = v", 3 blank, 4 "a", 5 "  effect = 1", 6 "    scope = p1", 7 blank,
    // 8 "  effect = 2", 9 "    scope = p2".
    private static ObjectBuildResult RowsResult()
    {
        var order = new LoadOrder([Vanilla], null, []);
        static ObjectRow FieldRow(string value) => new([Plain("effect", value), Plain("scope", "p" + value)], new RowProvenance(Vanilla, [], false, false), null, null);
        var view = new ObjectView(Id("a"), Row("v"), [], [new ObjectSection("a_tables", "building", false, [FieldRow("1"), FieldRow("2")])], [], order, [Table]);
        return new ObjectBuildResult(view, order, null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
    }

    // A candidate of the effect field with its rendered lines as given.
    private static CandidateInsert Candidate(string[] lines, int cursorLine, int cursorColumn) =>
        new("e", "effect", new CandidateLines(lines, cursorLine, cursorColumn));

    private static int ExactLineOf(ObjectEditorView view, string text)
    {
        var document = view.Editor.Document;
        return document.Lines.First(l => document.GetText(l) == text).LineNumber;
    }

    [Fact] public void Insert_below_caret_writes_indented_lines_and_moves_the_caret() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var row = ExactLineOf(view, "  effect = 1");
            caret.Offset = document.GetLineByNumber(row).Offset + 4;

            tab.RequestInsertCandidates([Candidate(["effect = 3", "  scope = "], 1, 10)]);

            // Below the whole row block of the caret line: the field line of the row stays with its row.
            Assert.Equal(tab.BaselineText.Replace("    scope = p1\n", "    scope = p1\n  effect = 3\n    scope = \n", StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(view.Editor.Text, tab.Text);
            Assert.True(tab.HasUnappliedText);
            Assert.Equal(row + 3, caret.Line);
            Assert.Equal(document.GetLineByNumber(row + 3).EndOffset, caret.Offset);

            // The cursor column counts in the line as given, behind the indent of the section.
            var last = ExactLineOf(view, "    scope = p2");
            caret.Offset = document.GetLineByNumber(last).Offset;
            tab.RequestInsertCandidates([Candidate(["effect = 4"], 0, 4)]);
            Assert.EndsWith("    scope = p2\n  effect = 4", view.Editor.Text, StringComparison.Ordinal);
            Assert.Equal(last + 1, caret.Line);
            Assert.Equal(document.GetLineByNumber(last + 1).Offset + 2 + 4, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Insert_on_the_section_head_goes_directly_below_it() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var caret = view.Editor.TextArea.Caret;
            var head = ExactLineOf(view, "a");
            caret.Offset = view.Editor.Document.GetLineByNumber(head).EndOffset;

            tab.RequestInsertCandidates([Candidate(["effect = 3"], 0, 10)]);

            Assert.Equal(tab.BaselineText.Replace("\na\n", "\na\n  effect = 3\n", StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(head + 1, caret.Line);
            Assert.Equal(view.Editor.Document.GetLineByNumber(head + 1).EndOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Insert_below_caret_skips_a_blank_line_inside_the_row() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var row = ExactLineOf(view, "  effect = 1");
            var field = ExactLineOf(view, "    scope = p1");
            document.Insert(document.GetLineByNumber(field).EndOffset, "\n\n    note = x");
            caret.Offset = document.GetLineByNumber(row).Offset + 4;

            tab.RequestInsertCandidates([Candidate(["effect = 3"], 0, 10)]);

            // Behind the last field line of the row, not at the blank line.
            Assert.Equal(tab.BaselineText.Replace("    scope = p1\n", "    scope = p1\n\n    note = x\n  effect = 3\n", StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(row + 4, caret.Line);
            Assert.Equal(document.GetLineByNumber(row + 4).EndOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    // A units section of sentence rows "allows {unit}" over the schema of CaretFieldTests; the tab finds the graph like an object tab does.
    private static ObjectTabViewModel UnitsTab()
    {
        var order = new LoadOrder([Vanilla], null, []);
        static ObjectRow UnitRow(string unit) => new([Plain("building", "a"), Plain("unit", unit)], new RowProvenance(Vanilla, [], false, false), null, null);
        var root = new ObjectRow([Plain("level_name", "a")], new RowProvenance(Vanilla, [], false, false), null, null);
        var view = new ObjectView(Id("a"), root, [], [new ObjectSection("units_tables", "building", false, [UnitRow("wh_a"), UnitRow("wh_z")])], [], order,
            [Table]);
        var tab = Tab(new ObjectBuildResult(view, order, CaretFieldTests.Category, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), [])));
        tab.GraphSource = () => CaretFieldTests.Graph;
        return tab;
    }

    private static CandidateInsert Unit(string key) =>
        new(key, "unit", ObjectText.RenderCandidateLine(CaretFieldTests.Graph, CaretFieldTests.Category, "units_tables", "building", "unit", key));

    // The case of the acceptance: the caret on an unfinished row whose field lines stand below it.
    [Fact] public void Insert_fills_the_empty_place_of_the_caret_row_and_puts_the_others_below_its_field_lines() => Sta.Run(() =>
    {
        var tab = UnitsTab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var row = ExactLineOf(view, "  allows wh_a");
            document.Insert(document.GetLineByNumber(row).EndOffset, "\n allows \n    XP = 0\n    key = 1");
            var before = view.Editor.Text;
            caret.Offset = document.GetLineByNumber(row + 1).EndOffset;
            var changes = 0;
            tab.PropertyChanged += (_, e) => changes += e.PropertyName == nameof(ObjectTabViewModel.Text) ? 1 : 0;

            tab.RequestInsertCandidates([Unit("wh_b"), Unit("wh_c")]);

            Assert.Equal(before.Replace(" allows \n    XP = 0\n    key = 1\n", " allows wh_b\n    XP = 0\n    key = 1\n  allows wh_c\n", StringComparison.Ordinal),
                view.Editor.Text);
            Assert.Equal(view.Editor.Text, tab.Text);
            // One change of the text; the caret behind the filled value.
            Assert.Equal(1, changes);
            Assert.Equal(row + 1, caret.Line);
            Assert.Equal(document.GetLineByNumber(row + 1).EndOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Insert_on_a_new_row_line_writes_the_whole_row_there() => Sta.Run(() =>
    {
        var tab = UnitsTab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var row = ExactLineOf(view, "  allows wh_a");
            document.Insert(document.GetLineByNumber(row).EndOffset, "\n  al");
            var before = view.Editor.Text;
            caret.Offset = document.GetLineByNumber(row + 1).EndOffset;

            tab.RequestInsertCandidates([Unit("wh_b")]);

            Assert.Equal(before.Replace("\n  al\n", "\n  allows wh_b\n", StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(document.GetLineByNumber(row + 1).EndOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    // The same unfinished row head without field lines below it: it takes the whole row, the others go below that.
    [Fact] public void Insert_on_a_row_head_without_field_lines_writes_the_whole_row_there() => Sta.Run(() =>
    {
        var tab = UnitsTab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var row = ExactLineOf(view, "  allows wh_a");
            document.Insert(document.GetLineByNumber(row).EndOffset, "\n  allows ");
            var before = view.Editor.Text;
            caret.Offset = document.GetLineByNumber(row + 1).EndOffset;
            var (first, cursorOffset) = InsertText.Row(Unit("wh_b").Lines, ObjectText.RowIndentSpaces);
            var (second, _) = InsertText.Row(Unit("wh_c").Lines, ObjectText.RowIndentSpaces);

            tab.RequestInsertCandidates([Unit("wh_b"), Unit("wh_c")]);

            Assert.Equal(before.Replace("\n  allows \n", "\n" + first + "\n" + second + "\n", StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(document.GetLineByNumber(row + 1).Offset + cursorOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    // The caret stays at the end of the value it inserted; the next candidate is a row of its own, not a replacement.
    [Fact] public void Inserting_one_candidate_after_the_other_adds_a_row_each() => Sta.Run(() =>
    {
        var tab = UnitsTab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            caret.Offset = document.GetLineByNumber(ExactLineOf(view, "  allows wh_z")).EndOffset;

            tab.RequestInsertCandidates([Unit("wh_b")]);
            tab.RequestInsertCandidates([Unit("wh_c")]);

            Assert.EndsWith("  allows wh_z\n  allows wh_b\n  allows wh_c", view.Editor.Text, StringComparison.Ordinal);
            Assert.Equal(document.TextLength, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    // The units section of the acceptance (CaretFieldTests' units_allowed_tables): one row with its field lines XP, key, conditions, enabled.
    private static ObjectTabViewModel AllowedTab()
    {
        var order = new LoadOrder([Vanilla], null, []);
        static FieldValue Typed(string name, FieldType type, string text, bool key = false) =>
            new(name, type, text, null, ReferenceResolution.None, null, null, key);
        var row = new ObjectRow(
        [
            Plain("building", "a"), Plain("unit", "wh2_dlc09_tmb_inf_skeleton_warriors_0"), Typed("XP", FieldType.I32, "0"),
            Typed("key", FieldType.I32, "554616651", key: true), Typed("conditions", FieldType.I32, "0"), Typed("faction", FieldType.OptionalStringU8, ""),
            Typed("enabled", FieldType.Boolean, "false"),
        ], new RowProvenance(Vanilla, [], false, false), null, null);
        var root = new ObjectRow([Plain("level_name", "a")], new RowProvenance(Vanilla, [], false, false), null, null);
        var view = new ObjectView(Id("a"), root, [], [new ObjectSection("units_allowed_tables", "building", false, [row])], [], order, [Table]);
        var tab = Tab(new ObjectBuildResult(view, order, CaretFieldTests.Category, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), [])));
        tab.GraphSource = () => CaretFieldTests.Graph;
        return tab;
    }

    private static CandidateInsert AllowedUnit(string key) =>
        new(key, "unit", ObjectText.RenderCandidateLine(CaretFieldTests.Graph, CaretFieldTests.Category, "units_allowed_tables", "building", "unit", key));

    // Acceptance A3, case 1 of the user: Enter behind a field line left 4 spaces, "allows wh2" was typed there. Double-click on "Reichsgarde"
    // replaces that line by the whole new row at row indent; the next double-click adds a second row below it.
    [Fact] public void Insert_on_a_started_row_head_at_field_line_indent_writes_the_whole_row_and_the_next_insert_goes_below() => Sta.Run(() =>
    {
        var tab = AllowedTab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var enabled = ExactLineOf(view, "    enabled = false");
            Assert.Equal("  allows wh2_dlc09_tmb_inf_skeleton_warriors_0", document.GetText(document.GetLineByNumber(enabled - 4)));
            document.Insert(document.GetLineByNumber(enabled).EndOffset,
                "\n\n    allows wh2\n  allows wh_main_emp_cha_balthasar_gelt_0\n  allows wh_main_emp_cha_balthasar_gelt_2\n\n  allows wh_main_emp_art_great_cannon");
            var before = view.Editor.Text;
            var started = enabled + 2;
            caret.Offset = document.GetLineByNumber(started).EndOffset;

            tab.RequestInsertCandidates([AllowedUnit("wh_main_emp_cav_reiksguard")]);

            const string Reiksguard = "  allows wh_main_emp_cav_reiksguard\n    XP = 0\n    conditions = 0\n    enabled = false\n";
            var first = before.Replace("\n    allows wh2\n", "\n" + Reiksguard, StringComparison.Ordinal);
            Assert.Equal(first, view.Editor.Text);
            Assert.Equal(view.Editor.Text, tab.Text);
            Assert.Equal(document.GetLineByNumber(started).EndOffset, caret.Offset);

            tab.RequestInsertCandidates([AllowedUnit("wh_main_emp_inf_swordsmen")]);

            const string Swordsmen = "  allows wh_main_emp_inf_swordsmen\n    XP = 0\n    conditions = 0\n    enabled = false\n";
            Assert.Equal(first.Replace(Reiksguard, Reiksguard + Swordsmen, StringComparison.Ordinal), view.Editor.Text);
            Assert.Equal(document.GetLineByNumber(started + 4).EndOffset, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    private static void Paste(ObjectEditorView view) => ApplicationCommands.Paste.Execute(null, view.Editor.TextArea);

    [Fact] public void Paste_takes_the_indent_of_the_target_line() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var clipboard = new FakeClipboard { Text = "  head\r\n    a = 1\r\n\r\n    b = 2" };
            view.Clipboard = clipboard;
            var document = view.Editor.Document;
            document.Insert(document.TextLength, "\n    ");
            view.Editor.TextArea.Caret.Offset = document.TextLength;

            Paste(view);

            // The blank line Enter leaves behind a field line (indent 4): the copied row lands at row indent, its fields below it.
            Assert.EndsWith("\n  head\n    a = 1\n\n    b = 2", view.Editor.Text, StringComparison.Ordinal);
            Assert.Equal(view.Editor.Text, tab.Text);

            // In the middle of a line a single line stays as it is.
            clipboard.Text = "  mid";
            view.Editor.TextArea.Caret.Offset = document.TextLength;
            Paste(view);
            Assert.EndsWith("\n    b = 2  mid", view.Editor.Text, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Paste_on_the_read_only_head_changes_nothing() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            view.Clipboard = new FakeClipboard { Text = "x\n  y" };
            var before = view.Editor.Text;
            view.Editor.TextArea.Caret.Offset = 1;

            Paste(view);

            Assert.Equal(before, view.Editor.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Paste_without_text_keeps_the_default() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            // The default paste (AvalonEdit's, from the real clipboard) is not touched; its data object is cut off here so that the test does not
            // depend on what the machine holds.
            DataObject.AddPastingHandler(view.Editor.TextArea, (_, e) => e.CancelCommand());
            view.Clipboard = new FakeClipboard { Text = null };
            var before = view.Editor.Text;
            view.Editor.TextArea.Caret.Offset = view.Editor.Document.TextLength;

            Paste(view);

            Assert.Equal(before, view.Editor.Text);
            Assert.Equal(before, tab.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Whole_line_paste_is_left_to_the_editor() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            // The default paste is cut off so that the test does not depend on what the real clipboard holds.
            DataObject.AddPastingHandler(view.Editor.TextArea, (_, e) => e.CancelCommand());
            view.Clipboard = new FakeClipboard { Text = "  whole line\n", WholeLine = true };
            var before = view.Editor.Text;
            view.Editor.TextArea.Caret.Offset = view.Editor.Document.TextLength;

            // Our paste declines directly, and the command is not claimed (the editor's own CanExecute decides).
            Assert.False(view.TryPaste());
            Paste(view);

            Assert.Equal(before, view.Editor.Text);
            Assert.Equal(before, tab.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Empty_clipboard_text_does_not_delete_the_selection() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            DataObject.AddPastingHandler(view.Editor.TextArea, (_, e) => e.CancelCommand());
            view.Clipboard = new FakeClipboard { Text = string.Empty };
            var before = view.Editor.Text;
            var line = view.Editor.Document.GetLineByNumber(ExactLineOf(view, "  effect = 1"));
            view.Editor.Select(line.Offset + 2, 6);

            Assert.False(view.TryPaste());
            Paste(view);

            Assert.Equal(before, view.Editor.Text);
            Assert.Equal(6, view.Editor.SelectionLength);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Paste_over_a_backward_selection_uses_its_start_line() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            view.Clipboard = new FakeClipboard { Text = "h\n  a" };
            var document = view.Editor.Document;
            document.Insert(document.TextLength, "\n    abc\n  def");
            var first = document.GetLineByNumber(document.LineCount - 1);
            var second = document.GetLineByNumber(document.LineCount);

            // From inside the last line back to the start of the text of the line above: the start line has the indent 4.
            var area = view.Editor.TextArea;
            area.Selection = Selection.Create(area, second.Offset + 2, first.Offset + 4);
            Assert.Equal(first.Offset + 4, area.Selection.SurroundingSegment.Offset);

            Assert.True(view.TryPaste());

            Assert.EndsWith("\n    h\n      adef", view.Editor.Text, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Paste_leaves_the_caret_at_the_end_of_the_pasted_text_and_in_view() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            view.Clipboard = new FakeClipboard { Text = string.Join("\n", Enumerable.Range(0, 60).Select(i => "line" + i)) };
            var document = view.Editor.Document;
            document.Insert(document.TextLength, "\n    ");
            view.Editor.TextArea.Caret.Offset = document.TextLength - 2;
            view.Editor.TextArea.Caret.Offset = document.TextLength;
            Pump(window);

            Paste(view);
            Pump(window);

            Assert.Equal(document.TextLength, view.Editor.TextArea.Caret.Offset);
            Assert.EndsWith("line59", view.Editor.Text, StringComparison.Ordinal);
            Assert.True(view.Editor.VerticalOffset > 0);
            var visible = view.Editor.TextArea.TextView.VisualLines.Select(l => l.FirstDocumentLine.LineNumber);
            Assert.Contains(document.LineCount, visible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Jump_to_block_line_moves_the_caret_to_the_head() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            var section = tab.Block!.Sections[0];
            document.Insert(document.GetLineByNumber(2).EndOffset, "\n  extra = 1");
            caret.Offset = 0;

            tab.RequestJumpToBlockLine(section.HeadLine);
            Assert.Equal(section.HeadLine + 2, caret.Line);
            Assert.Equal(document.GetLineByNumber(section.HeadLine + 2).Offset, caret.Offset);

            // A row line: behind its indent.
            tab.RequestJumpToBlockLine(section.FirstLine);
            Assert.Equal(document.GetLineByNumber(section.FirstLine + 2).Offset + 2, caret.Offset);

            // A changed line has no place in the document any more: nothing happens.
            var changed = document.GetLineByNumber(section.FirstLine + 2);
            document.Replace(changed.Offset, changed.Length, "  effect = 9");
            caret.Offset = 0;
            tab.RequestJumpToBlockLine(section.FirstLine);
            Assert.Equal(0, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Append_section_head_adds_a_blank_line_head_and_row_line() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var caret = view.Editor.TextArea.Caret;
            caret.Offset = 0;

            tab.RequestAppendSectionHead("b");

            Assert.Equal(tab.BaselineText + "\n\nb\n  ", view.Editor.Text);
            Assert.Equal(view.Editor.Text, tab.Text);
            Assert.Equal(document.LineCount, caret.Line);
            Assert.Equal(document.TextLength, caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_view_that_is_no_longer_shown_does_not_perform_requests() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (_, firstWindow) = Create(tab);
        firstWindow.Close();
        var (view, window) = Create(tab);
        try
        {
            tab.RequestAppendSectionHead("b");

            Assert.Equal(tab.BaselineText + "\n\nb\n  ", view.Editor.Text);
            Assert.Equal(view.Editor.Text, tab.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Caret_changes_reach_the_tab_after_the_delay() => Sta.Run(() =>
    {
        var tab = Tab(RowsResult());
        var (view, window) = Create(tab);
        try
        {
            // The view reports the caret as soon as it is shown.
            Assert.Equal(new CaretPosition(1, null, false), tab.Caret);

            var row = ExactLineOf(view, "  effect = 1");
            var watch = Stopwatch.StartNew();
            view.Editor.TextArea.Caret.Offset = view.Editor.Document.GetLineByNumber(row).Offset;
            Assert.Equal(1, tab.Caret!.Line);

            PumpUntil(window, () => tab.Caret!.Line == row);
            var reported = watch.Elapsed;
            // 20 ms for the coarse clock of the timer. Load can only make the report later.
            Assert.True(reported >= ObjectEditorView.CaretDelay - TimeSpan.FromMilliseconds(20), $"reported after {reported.TotalMilliseconds:F1} ms");
            Assert.Equal(new CaretPosition(row, new TotalWarModTool.Catalog.SectionKey("a_tables", "building"), false), tab.Caret);
        }
        finally
        {
            window.Close();
        }
    });

    // ---- the row target: an opened tab puts the caret on one row -------------------------------------------------------------------

    private static readonly ObjectId TargetRootId = new(Table, ["a"]);

    private static ObjectId RowKey(int row) => new("a_tables", ["r" + row]);

    private static ObjectRow TargetRow(ObjectId id, string value) =>
        new([Plain("effect", value), Plain("scope", "p" + value)], new RowProvenance(Vanilla, [], false, false), id, null);

    // Like LongResult, but every row has an id and two fields, so the target's second field stands on a line of its own.
    private static ObjectBuildResult TargetResult()
    {
        var order = new LoadOrder([Vanilla], null, []);
        var rows = Enumerable.Range(0, 25).Select(i => TargetRow(RowKey(i), "r" + i)).ToArray();
        var view = new ObjectView(Id("a"), TargetRow(TargetRootId, "v"), [], [new ObjectSection("a_tables", "building", false, rows)], [], order,
            [Table]);
        return new ObjectBuildResult(view, order, null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
    }

    private static ObjectTabViewModel IdleTab() =>
        new(Texts, _ => { }, [new ObjectRef(Table, ["a"], null)], 0, key => key);

    // The document line of the field "scope" of row 12; while the text is the baseline it is the block line plus one.
    private static void AssertCaretOnScopeOfRow12(ObjectTabViewModel tab, ObjectEditorView view)
    {
        var range = tab.Block!.Sections[0].Rows[12];
        var caret = view.Editor.TextArea.Caret;
        var line = view.Editor.Document.GetLineByNumber(caret.Line);
        Assert.Equal(range.FirstLine + 2, caret.Line);
        Assert.Equal("scope = pr12", view.Editor.Document.GetText(line).Trim());
        Assert.True(tab.IsSectionExpanded(0));
        Assert.False(Assert.Single(view.Foldings.AllFoldings).IsFolded);
        // Scrolled into view: line 43 does not fit into the window without it.
        Assert.Contains(caret.Line, view.Editor.TextArea.TextView.VisualLines.Select(l => l.FirstDocumentLine.LineNumber));
    }

    // The real order: the view stands already (empty) when the build delivers.
    [Fact] public void The_caret_lands_on_the_field_line_of_the_target_row() => Sta.Run(() =>
    {
        var tab = IdleTab();
        var (view, window) = Create(tab);
        try
        {
            tab.SetRowTarget(new RowTarget(RowKey(12), "scope"));
            tab.BeginBuild();
            tab.ApplyResult(TargetResult());
            Pump(window);

            AssertCaretOnScopeOfRow12(tab, view);
            Assert.Null(tab.TakePendingBlockLine());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_caret_lands_on_the_root_field_line() => Sta.Run(() =>
    {
        var tab = IdleTab();
        var (view, window) = Create(tab);
        try
        {
            tab.SetRowTarget(new RowTarget(TargetRootId, "scope"));
            tab.BeginBuild();
            tab.ApplyResult(TargetResult());
            Pump(window);

            var line = view.Editor.Document.GetLineByNumber(view.Editor.TextArea.Caret.Line);
            Assert.Equal("scope = pv", view.Editor.Document.GetText(line).Trim());
            Assert.Equal(3, line.LineNumber);
            Assert.False(tab.IsSectionExpanded(0));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_target_set_before_the_view_is_loaded_is_reached_on_load() => Sta.Run(() =>
    {
        var tab = IdleTab();
        tab.SetRowTarget(new RowTarget(RowKey(12), "scope"));
        tab.BeginBuild();
        tab.ApplyResult(TargetResult());

        var (view, window) = Create(tab);
        try
        {
            AssertCaretOnScopeOfRow12(tab, view);
            Assert.Null(tab.TakePendingBlockLine());
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Typing_after_the_jump_does_not_jump_again() => Sta.Run(() =>
    {
        var tab = IdleTab();
        tab.SetRowTarget(new RowTarget(RowKey(12), "scope"));
        tab.BeginBuild();
        tab.ApplyResult(TargetResult());
        var (first, firstWindow) = Create(tab);
        try
        {
            AssertCaretOnScopeOfRow12(tab, first);
            first.Editor.TextArea.Caret.Offset = first.Editor.Document.TextLength;
            first.Editor.Document.Insert(first.Editor.Document.TextLength, "\n  x = 1");
            Pump(firstWindow);
            Assert.Equal(first.Editor.Document.LineCount, first.Editor.TextArea.Caret.Line);

            // Back to the baseline, so that the next view shows the block again and only the used-up line keeps it from jumping.
            var added = "\n  x = 1".Length;
            first.Editor.Document.Remove(first.Editor.Document.TextLength - added, added);
            Assert.False(tab.HasUnappliedText);
        }
        finally
        {
            firstWindow.Close();
        }

        // The view made again for the same tab (a tab switch) does not go back to the row.
        var (view, window) = Create(tab);
        try
        {
            Assert.Equal(1, view.Editor.TextArea.Caret.Line);
        }
        finally
        {
            window.Close();
        }
    });
}
