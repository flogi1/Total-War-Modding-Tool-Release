using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.CodeCompletion;
using TotalWarModTool.Catalog;
using TotalWarModTool.Localization;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;

namespace TotalWarModTool.App.Tests;

// Assumption 5 of the spec: the AvalonEdit CompletionWindow works over the read-only head line, the trailing elements and the foldings.
public class EditorCompletionTests
{
    private const string Table = "building_levels_tables";
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly TableSource Vanilla = new(SourceKind.Vanilla, "db.pack", @"D:\game\db.pack");

    private sealed class FakeSystemTheme : ISystemThemeSource { public bool IsDark() => false; }

    private static FieldValue Key(string name, string text) => new(name, FieldType.StringU8, text, null, ReferenceResolution.None, null, null, true);

    // A row whose head line holds two key fields: "effect = <effect>  effect_scope = <scope>".
    private static ObjectRow Row(string effect, string scope) =>
        new([Key("effect", effect), Key("effect_scope", scope)], new RowProvenance(Vanilla, [], false, false), null, null);

    // The first section is long, so it is folded behind the preview rows; the second one follows the folding and its lines carry a trailing.
    private static ObjectTabViewModel Tab()
    {
        var order = new LoadOrder([Vanilla], null, []);
        var rows = Enumerable.Range(0, 25).Select(i => Row("e" + i, "s" + i)).ToArray();
        var view = new ObjectView(
            new ObjectId(Table, ["a"]), new ObjectRow([Key("effect", "v")], new RowProvenance(Vanilla, [], false, false), null, null), [],
            [new ObjectSection("a_tables", "building", false, rows), new ObjectSection("b_tables", "building", false, [Row("a", "b"), Row("c", "d")])],
            [], order, [Table]);
        var result = new ObjectBuildResult(view, order, null, new Dictionary<string, string> { [Table] = "sig" }, "loc",
            new LocTable(new Dictionary<string, LocText>(), []));
        var tab = new ObjectTabViewModel(Texts, _ => { }, [new ObjectRef(Table, ["a"], null)], 0, key => key);
        tab.ApplyResult(result);
        return tab;
    }

    private static (ObjectEditorView View, Window Window) Create(ObjectTabViewModel tab)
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

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static Func<string, Brush?> BrushOf(ObjectEditorView view) => key => view.Editor.TryFindResource(key) as Brush;

    private static SuggestionCompletionData Data(ObjectEditorView view, string text, string? detail = null, SourceKind? source = null, string? sourceText = null) =>
        new(new Suggestion(text, detail, source), sourceText, BrushOf(view));

    // The value after "effect_scope = " on the first line of the second section, with its offsets.
    private static (int Line, int Start, int End) ScopeValueOfSecondSection(ObjectEditorView view)
    {
        var document = view.Editor.Document;
        var line = document.Lines.First(l => document.GetText(l) == "  effect = a  effect_scope = b");
        var start = line.Offset + document.GetText(line).IndexOf("b", StringComparison.Ordinal);
        return (line.LineNumber, start, start + 1);
    }

    private static List<TrailingElement> TrailingsOf(ObjectEditorView view, int number)
    {
        var line = view.Editor.Document.GetLineByNumber(number);
        return view.Editor.TextArea.TextView.GetOrConstructVisualLine(line).Elements.OfType<TrailingElement>().ToList();
    }

    [Fact] public void Completing_replaces_only_the_value_span_on_a_line_with_trailing() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var folding = Assert.Single(view.Foldings.AllFoldings, f => f.IsFolded);
            var (number, start, end) = ScopeValueOfSecondSection(view);
            Assert.True(number > document.GetLineByOffset(folding.EndOffset).LineNumber, "the line must stand behind the folding");
            Assert.Single(TrailingsOf(view, number));
            var before = document.Text.Split('\n');
            var foldingsBefore = view.Foldings.AllFoldings.Count();
            var head = document.GetText(0, tab.HeadLineLength);

            view.Editor.TextArea.Caret.Offset = end;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, end,
                [Data(view, "faction_to_region_own"), Data(view, "faction_to_province_own")]);
            Pump(window);
            Assert.True(completion.IsVisible);
            completion.CompletionList.SelectedItem = completion.CompletionList.CompletionData[1];
            completion.CompletionList.RequestInsertion(EventArgs.Empty);
            Pump(window);

            var after = document.Text.Split('\n');
            Assert.Equal(before.Length, after.Length);
            for (var i = 0; i < before.Length; i++)
            {
                Assert.Equal(i == number - 1 ? "  effect = a  effect_scope = faction_to_province_own" : before[i], after[i]);
            }

            Assert.Equal(foldingsBefore, view.Foldings.AllFoldings.Count());
            Assert.True(Assert.Single(view.Foldings.AllFoldings, f => f.IsFolded).IsFolded);
            Assert.Equal(head, document.GetText(0, tab.HeadLineLength));
            Assert.False(completion.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Completing_works_on_the_read_only_head_line_end_and_before_the_folding() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            // The value of the first row of the first section stands in front of the folding.
            var line = document.Lines.First(l => document.GetText(l) == "  effect = e0  effect_scope = s0");
            var start = line.Offset + document.GetText(line).IndexOf("s0", StringComparison.Ordinal);
            view.Editor.TextArea.Caret.Offset = start + 2;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, start + 2, [Data(view, "scope_x")]);
            Pump(window);
            completion.CompletionList.RequestInsertion(EventArgs.Empty);
            Assert.Equal("  effect = e0  effect_scope = scope_x", document.GetText(document.GetLineByNumber(line.LineNumber)));
            Assert.Single(view.Foldings.AllFoldings, f => f.IsFolded);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Built_in_filter_is_off_so_detail_matches_stay_listed() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var (_, start, end) = ScopeValueOfSecondSection(view);
            view.Editor.TextArea.Caret.Offset = end;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, end,
                [Data(view, "wh_main_effect_economy_gdp_mod_trade", "Einkommen aus Handel", SourceKind.Vanilla, "db.pack"), Data(view, "other")]);
            Pump(window);

            Assert.False(completion.CompletionList.IsFiltering);
            view.Editor.TextArea.PerformTextInput("Eink");
            Pump(window);

            Assert.Contains(completion.CompletionList.CompletionData, data => data.Text == "wh_main_effect_economy_gdp_mod_trade");
            Assert.Equal(2, completion.CompletionList.ListBox!.Items.Count);
            completion.Close();
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Refill_replaces_the_items_and_selects_the_first() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var (_, start, end) = ScopeValueOfSecondSection(view);
            view.Editor.TextArea.Caret.Offset = end;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, end, [Data(view, "one"), Data(view, "two")]);
            Pump(window);
            Assert.Equal("one", completion.CompletionList.SelectedItem!.Text);
            completion.CompletionList.SelectedItem = completion.CompletionList.CompletionData[1];

            EditorCompletion.Refill(completion, [Data(view, "three"), Data(view, "four"), Data(view, "five")]);
            Pump(window);

            Assert.Equal(["three", "four", "five"], completion.CompletionList.CompletionData.Select(d => d.Text));
            Assert.Equal("three", completion.CompletionList.SelectedItem!.Text);
            Assert.Equal(3, completion.CompletionList.ListBox!.Items.Count);
            completion.Close();
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_window_closes_when_the_caret_leaves_the_span() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var (number, start, end) = ScopeValueOfSecondSection(view);
            var caret = view.Editor.TextArea.Caret;
            caret.Offset = end;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, end, [Data(view, "one")]);
            Pump(window);
            Assert.True(completion.IsVisible);

            caret.Offset = start;
            Pump(window);
            Assert.True(completion.IsVisible, "the caret at the start of the span is still inside it");

            caret.Offset = view.Editor.Document.GetLineByNumber(number).Offset;
            Pump(window);
            Assert.False(completion.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    // The window is a window of its own: it reaches the theme of the app, not the resources of the view. The test gives it the theme after Open,
    // so the brushes can only be right when they are resource references to the theme tokens.
    [Fact] public void The_window_list_and_selected_item_take_the_theme_and_the_width_follows_the_content() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var (_, start, end) = ScopeValueOfSecondSection(view);
            view.Editor.TextArea.Caret.Offset = end;
            var completion = EditorCompletion.Open(view.Editor.TextArea, start, end, [Data(view, "one"), Data(view, "two")]);
            Assert.True(DependencyPropertyHelper.GetValueSource(completion, Control.BackgroundProperty).IsExpression);

            var theme = new ResourceDictionary();
            new ThemeManager(theme, new FakeSystemTheme()).Apply(ThemeChoice.Dark);
            completion.Resources.MergedDictionaries.Add(theme);
            Pump(window);
            completion.UpdateLayout();

            var list = completion.CompletionList.ListBox!;
            Assert.Same(theme["Theme.PanelBackground"], completion.Background);
            Assert.Same(theme["Theme.Text"], completion.Foreground);
            Assert.Same(theme["Theme.ControlBorder"], completion.BorderBrush);
            Assert.Same(theme["Theme.PanelBackground"], list.Background);
            Assert.Same(theme["Theme.Text"], list.Foreground);
            Assert.Same(view.TryFindResource(EditorCompletion.ItemStyleKey), list.ItemContainerStyle);
            var selected = Assert.IsType<ListBoxItem>(list.ItemContainerGenerator.ContainerFromIndex(0));
            Assert.True(selected.IsSelected);
            var border = Assert.IsType<Border>(selected.Template.FindName("Bd", selected));
            Assert.Same(theme["Theme.Selection"], border.Background);
            Assert.Same(theme["Theme.SelectionText"], selected.Foreground);

            // Short entries: the narrowest width. A long entry widens the window, an overlong one stops at the widest.
            Assert.Equal(SizeToContent.WidthAndHeight, completion.SizeToContent);
            Assert.Equal(EditorCompletion.MinListWidth, completion.MinWidth);
            Assert.Equal(EditorCompletion.MaxListWidth, completion.MaxWidth);
            Assert.Equal(EditorCompletion.MinListWidth, completion.ActualWidth);
            completion.Close();

            completion = EditorCompletion.Open(view.Editor.TextArea, start, end, [Data(view, "wh_main_effect_economy_gdp_mod_trade", "Einkommen aus Handel", SourceKind.Vanilla, "db.pack")]);
            Pump(window);
            completion.UpdateLayout();
            Assert.InRange(completion.ActualWidth, EditorCompletion.MinListWidth + 1, EditorCompletion.MaxListWidth);
            completion.Close();

            completion = EditorCompletion.Open(view.Editor.TextArea, start, end, [Data(view, new string('x', 300))]);
            Pump(window);
            completion.UpdateLayout();
            Assert.Equal(EditorCompletion.MaxListWidth, completion.ActualWidth);
            completion.Close();
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_data_shows_text_detail_and_source_and_completes_by_replacing_the_segment() => Sta.Run(() =>
    {
        var tab = Tab();
        var (view, window) = Create(tab);
        try
        {
            var plain = Data(view, "key");
            Assert.Equal("key", plain.Text);
            Assert.Null(plain.Description);
            Assert.Equal(0, plain.Priority);

            var full = Data(view, "key", "Name of key", SourceKind.Mod, "my.pack");
            var block = Assert.IsType<System.Windows.Controls.TextBlock>(full.Content);
            var shown = string.Concat(block.Inlines.OfType<System.Windows.Documents.Run>().Select(run => run.Text));
            Assert.Contains("key", shown, StringComparison.Ordinal);
            Assert.Contains("Name of key", shown, StringComparison.Ordinal);
            Assert.Contains("my.pack", shown, StringComparison.Ordinal);
            var badge = block.Inlines.OfType<System.Windows.Documents.Run>().Last();
            Assert.Same(view.Editor.TryFindResource("Theme.ObjectMod"), badge.Foreground);
            Assert.Equal("Name of key\nmy.pack", full.Description);
            Assert.Equal("Name of key", Data(view, "key", "Name of key").Description);
            Assert.Equal("my.pack", Data(view, "key", null, SourceKind.Mod, "my.pack").Description);

            var document = view.Editor.Document;
            var (_, start, end) = ScopeValueOfSecondSection(view);
            full.Complete(view.Editor.TextArea, new ICSharpCode.AvalonEdit.Document.TextSegment { StartOffset = start, EndOffset = end }, EventArgs.Empty);
            Assert.Equal("key", document.GetText(start, 3));
        }
        finally
        {
            window.Close();
        }
    });
}
