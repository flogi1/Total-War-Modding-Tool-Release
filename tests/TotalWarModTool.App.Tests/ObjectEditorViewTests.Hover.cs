using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Rendering;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

// The tool tips over field names and values: the data comes from a real assist over a temp game (x_tables k1, k2; y_tables with two rows on k1).
public partial class ObjectEditorViewTests
{
    private sealed record HoverGame(TestGame Game, ObjectsController Controller, ObjectTabViewModel Tab) : IDisposable
    {
        public EditorAssist Assist => Controller.Assist()!;

        public void Dispose() => Game.Dispose();
    }

    // The same game the assist tests use, with the object of the key open in a tab that is built. arrange runs after the default packs are written.
    private static async Task<HoverGame> OpenHoverGameAsync(string table, string key, Action<TestGame>? arrange = null)
    {
        var game = new TestGame(withSchema: false);
        ObjectsTestSchema.WriteSchema(game);
        ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        ObjectsTestSchema.WriteLocPack(game);
        arrange?.Invoke(game);
        var workspace = game.NewController(profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        var controller = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        main.Main.Tabs.ObjectOpener = controller;
        controller.EnsureStores();
        var tab = controller.OpenObject(new ObjectRef(table, [key], null));
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.NotNull(tab.AssistSource?.Invoke());
        return new HoverGame(game, controller, tab);
    }

    private static void StopHover(ObjectEditorView view) =>
        view.Editor.TextArea.TextView.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = TextView.MouseHoverStoppedEvent });

    [Fact] public void Hover_over_a_field_name_shows_type_and_explanation_marked_unverified() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var tab = hover.Tab;
        var category = new CategoryDefinition("x_tables", "title", [], [new Explanation("x_tables", "label", "explain.label", false)]);
        tab.ApplyResult(tab.Result! with { Category = category });
        var (view, window) = Create(tab);
        try
        {
            var line = LineOf(view, "label = First");

            var text = await view.ToolTipAtAsync(PointOf(view, line, 5));

            var lines = text!.Split('\n');
            Assert.Equal(tab.Texts.AssistFieldHead("label", "StringU8"), lines[0]);
            Assert.Equal("explain.label " + tab.Texts.AssistFieldUnverified, lines[^1]);
            Assert.Empty(hover.Game.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_over_a_reference_value_shows_table_key_and_source() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            // A typed row under the y section: its line is not intact, so it is no link and the value tells about itself.
            var document = view.Editor.Document;
            var head = document.Lines.First(l => document.GetText(l) == "y").LineNumber;
            document.Insert(document.GetLineByNumber(head).EndOffset, "\n  x = k2  value = 3");
            Pump(window);
            var line = head + 1;

            var text = await view.ToolTipAtAsync(PointOf(view, line, 8));

            Assert.Equal(string.Join("\n", hover.Tab.Texts.AssistValueRow("x", "k2"), hover.Tab.Texts.AssistValueSource("Vanilla", "data.pack")), text);
        }
        finally
        {
            window.Close();
        }
    });

    private const string KeyedSchema = """
        (
            version: 5,
            definitions: {
                "x_tables": [(version: 0, fields: [
                    (name: "key", field_type: StringU8, is_key: true, is_reference: None),
                    (name: "label", field_type: StringU8, is_key: false, is_reference: None),
                ], localised_fields: [])],
                "y_tables": [(version: 0, fields: [
                    (name: "x", field_type: StringU8, is_key: false, is_reference: Some(("x", "key"))),
                    (name: "value", field_type: I32, is_key: false, is_reference: None),
                ], localised_fields: [])],
                "n_tables": [(version: 0, fields: [
                    (name: "key", field_type: I32, is_key: true, is_reference: None),
                    (name: "name", field_type: StringU8, is_key: false, is_reference: None),
                ], localised_fields: [])],
            },
            patches: {},
        )
        """;

    // The game of the default packs with n_tables, whose key is an integer, as a second vanilla pack.
    private static void WriteIntegerKeyTable(TestGame game)
    {
        File.WriteAllText(Path.Combine(game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile), KeyedSchema);
        var table = new TableDefinition(0,
        [
            new FieldDefinition("key", FieldType.I32, nameof(FieldType.I32), true, null),
            new FieldDefinition("name", FieldType.StringU8, nameof(FieldType.StringU8), false, null),
        ]);
        new PackBuilder(packType: 1).AddEntry("db/n_tables/data__", DbTableEncoder.Encode(table, 0, null, [[5, "five"]])).WriteTo(Path.Combine(game.DataPath, "n.pack"));
    }

    [Fact] public void Hover_over_an_empty_integer_key_shows_the_open_key_hint() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("n_tables", "5", WriteIntegerKeyTable);
        var (view, window) = Create(hover.Tab);
        try
        {
            var line = view.Editor.Document.GetLineByNumber(LineOf(view, "key = 5"));
            view.Editor.Document.Replace(line.Offset, line.Length, "  key = ");
            Pump(window);

            // Right behind the equals sign: the empty value.
            var text = await view.ToolTipAtAsync(PointOf(view, line.LineNumber, 9));

            var texts = hover.Tab.Texts;
            Assert.Equal(string.Join("\n", texts.AssistFieldHead("key", "I32"), texts.AssistFieldKey, texts.AssistFieldOpenKey), text);

            // With a value in it, the hint is gone.
            view.Editor.Document.Replace(line.Offset, line.Length, "  key = 7");
            Pump(window);
            var filled = await view.ToolTipAtAsync(PointOf(view, line.LineNumber, 9));
            Assert.DoesNotContain(texts.AssistFieldOpenKey, filled);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_over_the_name_of_an_empty_integer_key_shows_the_open_key_hint() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("n_tables", "5", WriteIntegerKeyTable);
        var (view, window) = Create(hover.Tab);
        try
        {
            var line = view.Editor.Document.GetLineByNumber(LineOf(view, "key = 5"));
            view.Editor.Document.Replace(line.Offset, line.Length, "  key =   name = x");
            Pump(window);
            var texts = hover.Tab.Texts;
            var hint = string.Join("\n", texts.AssistFieldHead("key", "I32"), texts.AssistFieldKey, texts.AssistFieldOpenKey);

            Assert.Equal(hint, await view.ToolTipAtAsync(PointOf(view, line.LineNumber, 4)));

            // A value behind the name takes the hint away.
            view.Editor.Document.Replace(line.Offset, line.Length, "  key = 7  name = x");
            Pump(window);
            Assert.DoesNotContain(texts.AssistFieldOpenKey, await view.ToolTipAtAsync(PointOf(view, line.LineNumber, 4)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_over_an_empty_reference_value_describes_the_field() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            var document = view.Editor.Document;
            var head = document.Lines.First(l => document.GetText(l) == "y").LineNumber;
            document.Insert(document.GetLineByNumber(head).EndOffset, "\n  x = ");
            Pump(window);

            // Right behind the equals sign: nothing typed yet, so the field is described, not a value.
            var text = await view.ToolTipAtAsync(PointOf(view, head + 1, 8));

            var texts = hover.Tab.Texts;
            Assert.Equal(string.Join("\n", texts.AssistFieldHead("x", "StringU8"), texts.AssistFieldReference("x", "key")), text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_right_of_the_end_of_a_line_describes_nothing() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            var document = view.Editor.Document;
            var head = document.Lines.First(l => document.GetText(l) == "y").LineNumber;
            document.Insert(document.GetLineByNumber(head).EndOffset, "\n  x = k2  value = 5");
            Pump(window);
            var line = head + 1;
            var textView = view.Editor.TextArea.TextView;
            var behind = PointOf(view, line, "  x = k2  value = 5".Length + 1) + new Vector(80, 0);
            Assert.True(textView.GetPositionFloor(behind + textView.ScrollOffset)?.IsAtEndOfLine);

            Assert.Null(await view.ToolTipAtAsync(behind));

            // On the value itself it still describes the field.
            Assert.StartsWith(hover.Tab.Texts.AssistFieldHead("value", "I32"), await view.ToolTipAtAsync(PointOf(view, line, 19)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_over_the_trailing_of_an_intact_line_describes_nothing() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            // A row of the y section: its trailing tells the row's provenance.
            var line = LineOf(view, "value = 1");
            var length = view.Editor.Document.GetLineByNumber(line).Length;
            Assert.NotEmpty(TrailingsOf(view, line));
            var onTrailing = PointOf(view, line, length + 1) + new Vector(4, 0);
            var textView = view.Editor.TextArea.TextView;
            Assert.False(textView.GetPositionFloor(onTrailing + textView.ScrollOffset)?.IsAtEndOfLine);

            Assert.Null(await view.ToolTipAtAsync(onTrailing));
        }
        finally
        {
            window.Close();
        }
    });

    private const string JunctionSchema = """
        (
            version: 5,
            definitions: {
                "x_tables": [(version: 0, fields: [
                    (name: "key", field_type: StringU8, is_key: true, is_reference: None),
                    (name: "label", field_type: StringU8, is_key: false, is_reference: None),
                ], localised_fields: [])],
                "y_tables": [(version: 0, fields: [
                    (name: "x", field_type: StringU8, is_key: false, is_reference: Some(("x", "key"))),
                    (name: "value", field_type: I32, is_key: false, is_reference: None),
                ], localised_fields: [])],
                "z_tables": [(version: 0, fields: [
                    (name: "key", field_type: StringU8, is_key: true, is_reference: None),
                ], localised_fields: [])],
                "j_tables": [(version: 0, fields: [
                    (name: "x", field_type: StringU8, is_key: true, is_reference: Some(("x", "key"))),
                    (name: "z", field_type: StringU8, is_key: true, is_reference: Some(("z", "key"))),
                ], localised_fields: [])],
            },
            patches: {},
        )
        """;

    // The game of the default packs with z_tables (z1, z2) and the junction j_tables between x and z (k1 to z1), as a second vanilla pack.
    private static void WriteJunctionTable(TestGame game)
    {
        File.WriteAllText(Path.Combine(game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile), JunctionSchema);
        var junction = new TableDefinition(0,
        [
            new FieldDefinition("x", FieldType.StringU8, nameof(FieldType.StringU8), true, new TableReference("x", "key")),
            new FieldDefinition("z", FieldType.StringU8, nameof(FieldType.StringU8), true, new TableReference("z", "key")),
        ]);
        new PackBuilder(packType: 1)
            .AddEntry("db/z_tables/data__", DbTableEncoder.Encode(ObjectsTestSchema.Z, 0, null, [["z1"], ["z2"]]))
            .AddEntry("db/j_tables/data__", DbTableEncoder.Encode(junction, 0, null, [["k1", "z1"]]))
            .WriteTo(Path.Combine(game.DataPath, "j.pack"));
    }

    // A sentence line deeper than a row line (Enter behind a field line) is a started row head when nothing of a row follows it: hovering its
    // value describes the candidate field. Inside the block of a row, with that row's field lines below it, it describes nothing (acceptance A3).
    [Fact] public void Hover_over_a_deeper_sentence_line_describes_the_field_only_on_a_started_row_head() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var tab = hover.Tab;
        var rule = new SectionRule("y_tables", null, null, SectionMode.Sentence, "worth {value}", false,
            Candidates: new CandidateRule("value", null, null, null, null, []));
        tab.ApplyResult(tab.Result! with { Category = new CategoryDefinition("x_tables", "title", [rule], []) });
        var (view, window) = Create(tab);
        try
        {
            var document = view.Editor.Document;
            var first = ExactLineOf(view, "  worth 1");
            document.Insert(document.GetLineByNumber(first).EndOffset, "\n    worth 77\n    x = k1");
            var last = ExactLineOf(view, "  worth 2");
            document.Insert(document.GetLineByNumber(last).EndOffset, "\n    worth 77");
            Pump(window);

            Assert.Null(await view.ToolTipAtAsync(PointOf(view, first + 1, 11)));
            Assert.StartsWith(tab.Texts.AssistFieldHead("value", "I32"), await view.ToolTipAtAsync(PointOf(view, last + 1, 11)));
            Assert.Empty(hover.Game.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    // A junction row is the bare key of its other end: hovering it describes that key like a reference value.
    [Fact] public void Hover_over_a_bare_key_of_a_junction_row_describes_the_value() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1", WriteJunctionTable);
        var (view, window) = Create(hover.Tab);
        try
        {
            var document = view.Editor.Document;
            var head = document.Lines.First(l => document.GetText(l) == "j").LineNumber;
            document.Insert(document.GetLineByNumber(head).EndOffset, "\n  z2");
            Pump(window);

            var text = await view.ToolTipAtAsync(PointOf(view, head + 1, 4));

            var texts = hover.Tab.Texts;
            Assert.Equal(string.Join("\n", texts.AssistValueRow("z", "z2"), texts.AssistValueSource("Vanilla", "j.pack")), text);
            Assert.Empty(hover.Game.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    // A fault of the hover (here the test hook in front of the assist) is logged by its type only, closes the tool tip and leaves no faulted task.
    [Fact] public void Hover_with_a_failing_assist_is_logged_and_closes_the_tool_tip() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var diagnostics = new[] { new BlockDiagnostic(3, DiagnosticSeverity.Error, DiagnosticKind.InvalidValue, "expected text") };
        hover.Tab.CheckHandler = _ => new ObjectChanges([], [], diagnostics);
        var (view, window) = Create(hover.Tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            hover.Tab.Check();
            Pump(window);
            view.BeforeAssist = () => throw new InvalidOperationException("First");

            // The diagnostic opens the tool tip at once; the failing assist closes it.
            Assert.True(view.ShowHoverAt(PointOf(view, 3, 5)));
            var pending = view.PendingHover!;
            await pending;

            Assert.True(pending.IsCompletedSuccessfully);
            Assert.False(view.HoverToolTip.IsOpen);
            var error = Assert.Single(hover.Game.Log.Errors);
            Assert.Contains(nameof(InvalidOperationException), error, StringComparison.Ordinal);
            Assert.DoesNotContain("First", error, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_result_after_a_tab_change_is_dropped() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;

            view.ShowHoverAt(PointOf(view, LineOf(view, "label = First"), 5));
            var pending = view.PendingHover!;
            view.DataContext = null;
            gate.SetResult();
            await pending;

            Assert.False(view.HoverToolTip.IsOpen);
            Assert.Null(view.HoverToolTip.Content);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_result_after_the_hover_stopped_is_dropped() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            var point = PointOf(view, LineOf(view, "label = First"), 5);
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;

            view.ShowHoverAt(point);
            var pending = view.PendingHover!;
            Assert.False(pending.IsCompleted);
            StopHover(view);
            gate.SetResult();
            await pending;

            Assert.False(view.HoverToolTip.IsOpen);
            Assert.Null(view.HoverToolTip.Content);

            // The same hover that is not held shows its tool tip: the drop above was the stop, not a broken hover.
            view.BeforeAssist = null;
            view.ShowHoverAt(point);
            await view.PendingHover!;
            Assert.True(view.HoverToolTip.IsOpen);
            Assert.Contains(hover.Tab.Texts.AssistFieldHead("label", "StringU8"), Assert.IsType<string>(view.HoverToolTip.Content));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_result_after_a_text_change_is_dropped() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var (view, window) = Create(hover.Tab);
        try
        {
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;

            view.ShowHoverAt(PointOf(view, LineOf(view, "label = First"), 5));
            var pending = view.PendingHover!;
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            gate.SetResult();
            await pending;

            Assert.False(view.HoverToolTip.IsOpen);
            Assert.Null(view.HoverToolTip.Content);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Hover_shows_the_sync_lines_at_once_and_the_assist_lines_after_them() => Sta.RunAsync(async () =>
    {
        using var hover = await OpenHoverGameAsync("x_tables", "k1");
        var diagnostics = new[] { new BlockDiagnostic(3, DiagnosticSeverity.Error, DiagnosticKind.InvalidValue, "expected text") };
        hover.Tab.CheckHandler = _ => new ObjectChanges([], [], diagnostics);
        var (view, window) = Create(hover.Tab);
        try
        {
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            hover.Tab.Check();
            Pump(window);
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;
            var point = PointOf(view, 3, 5);
            var sync = view.ToolTipAt(point);
            Assert.NotNull(sync);

            Assert.True(view.ShowHoverAt(point));
            Assert.Equal(sync, view.HoverToolTip.Content);
            gate.SetResult();
            await view.PendingHover!;

            var text = Assert.IsType<string>(view.HoverToolTip.Content);
            Assert.StartsWith(sync + "\n" + hover.Tab.Texts.AssistFieldHead("label", "StringU8"), text);
        }
        finally
        {
            window.Close();
        }
    });
}
