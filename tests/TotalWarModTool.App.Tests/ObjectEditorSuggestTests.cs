using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit.Document;
using TotalWarModTool.Catalog;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Settings;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

// The suggestions while typing in the object editor, from a real assist over a temp game with a building, its effects and their scopes.
public class ObjectEditorSuggestTests
{
    private const string Levels = "building_levels_tables";
    private const string Junction = "building_effects_junction_tables";
    private const string Trade = "wh_main_effect_economy_gdp_mod_trade";

    private static readonly TableDefinition LevelsDefinition = new(0,
    [
        new FieldDefinition("level_name", FieldType.StringU8, nameof(FieldType.StringU8), true, null),
        new FieldDefinition("enabled", FieldType.Boolean, nameof(FieldType.Boolean), false, null),
    ]);

    private static readonly TableDefinition EffectsDefinition = new(0, [new FieldDefinition("effect", FieldType.StringU8, nameof(FieldType.StringU8), true, null)]);

    private static readonly TableDefinition ScopesDefinition = new(0, [new FieldDefinition("key", FieldType.StringU8, nameof(FieldType.StringU8), true, null)]);

    // Three references (as in the game), so the section is no graph junction: a new row is a list row with field lines.
    private static readonly TableDefinition JunctionDefinition = new(0,
    [
        new FieldDefinition("building", FieldType.StringU8, nameof(FieldType.StringU8), true, new TableReference("building_levels", "level_name")),
        new FieldDefinition("effect", FieldType.StringU8, nameof(FieldType.StringU8), true, new TableReference("effects", "effect")),
        new FieldDefinition("effect_scope", FieldType.StringU8, nameof(FieldType.StringU8), false, new TableReference("campaign_effect_scopes", "key")),
        new FieldDefinition("value", FieldType.I32, nameof(FieldType.I32), false, null),
    ]);

    private const string SchemaText = """
        (
            version: 5,
            definitions: {
                "building_levels_tables": [(version: 0, fields: [
                    (name: "level_name", field_type: StringU8, is_key: true, is_reference: None),
                    (name: "enabled", field_type: Boolean, is_key: false, is_reference: None),
                ], localised_fields: [])],
                "effects_tables": [(version: 0, fields: [
                    (name: "effect", field_type: StringU8, is_key: true, is_reference: None),
                ], localised_fields: [])],
                "campaign_effect_scopes_tables": [(version: 0, fields: [
                    (name: "key", field_type: StringU8, is_key: true, is_reference: None),
                ], localised_fields: [])],
                "building_effects_junction_tables": [(version: 0, fields: [
                    (name: "building", field_type: StringU8, is_key: true, is_reference: Some(("building_levels", "level_name"))),
                    (name: "effect", field_type: StringU8, is_key: true, is_reference: Some(("effects", "effect"))),
                    (name: "effect_scope", field_type: StringU8, is_key: false, is_reference: Some(("campaign_effect_scopes", "key"))),
                    (name: "value", field_type: I32, is_key: false, is_reference: None),
                ], localised_fields: [])],
            },
            patches: {},
        )
        """;

    private const string CategoryJson = """
        {
          "schemaVersion": 2,
          "rootTable": "building_levels_tables",
          "titleKey": "cat.building",
          "sections": [
            { "table": "building_effects_junction_tables", "titleKey": "section.effects", "mode": "list",
              "candidates": { "field": "effect", "nameText": { "table": "effects_tables", "column": "description" } } }
          ]
        }
        """;

    // Only with OpenAsync(withUnits: true): a units section of sentence rows "allows {unit}" shaped like the game's building_units_allowed_tables
    // (six fields, so no junction), whose new rows have the field lines XP, conditions and enabled.
    private static readonly TableDefinition MainUnitsDefinition = new(0, [new FieldDefinition("unit", FieldType.StringU8, nameof(FieldType.StringU8), true, null)]);

    private static readonly TableDefinition UnitsAllowedDefinition = new(0,
    [
        new FieldDefinition("building", FieldType.StringU8, nameof(FieldType.StringU8), false, new TableReference("building_levels", "level_name")),
        new FieldDefinition("unit", FieldType.StringU8, nameof(FieldType.StringU8), false, new TableReference("main_units", "unit")),
        new FieldDefinition("XP", FieldType.I32, nameof(FieldType.I32), false, null),
        new FieldDefinition("key", FieldType.I32, nameof(FieldType.I32), true, null),
        new FieldDefinition("conditions", FieldType.I32, nameof(FieldType.I32), false, null),
        new FieldDefinition("enabled", FieldType.Boolean, nameof(FieldType.Boolean), false, null),
    ]);

    private const string UnitsSchemaText = """
        "main_units_tables": [(version: 0, fields: [
            (name: "unit", field_type: StringU8, is_key: true, is_reference: None),
        ], localised_fields: [])],
        "building_units_allowed_tables": [(version: 0, fields: [
            (name: "building", field_type: StringU8, is_key: false, is_reference: Some(("building_levels", "level_name"))),
            (name: "unit", field_type: StringU8, is_key: false, is_reference: Some(("main_units", "unit"))),
            (name: "XP", field_type: I32, is_key: false, is_reference: None),
            (name: "key", field_type: I32, is_key: true, is_reference: None),
            (name: "conditions", field_type: I32, is_key: false, is_reference: None),
            (name: "enabled", field_type: Boolean, is_key: false, is_reference: None),
        ], localised_fields: [])],

        """;

    private const string UnitsSectionJson = """
        { "table": "building_units_allowed_tables", "titleKey": "section.units", "mode": "sentence", "pattern": "allows {unit}",
          "candidates": { "field": "unit" } },
        """;

    private const string TombGuard = "wh2_dlc09_tmb_inf_tomb_guard";

    private static readonly string[] Scopes = ["faction_to_region_own", "faction_to_province_own", "building_to_building_own"];

    private sealed record Game(TestGame Test, ObjectsController Controller, ObjectTabViewModel Tab) : IDisposable
    {
        public ReferenceGraph Graph => Controller.Assist()!.Stores.Graph;

        public void Dispose() => Test.Dispose();
    }

    // Level b1 (enabled) with one effect row (e_food, faction_to_region_own, 5); the trade effect with a loc name, 250 more effects, three scopes.
    // withUnits adds the units section with one row of b1 (wh_main_emp_inf_x, XP 0, key 1, conditions 0, not enabled) and three units.
    // prefill: the effects section fills a new row from the template of its candidate (e_food: faction_to_region_own, 5).
    private static async Task<Game> OpenAsync(bool withUnits = false, bool prefill = false)
    {
        var game = new TestGame(withSchema: false);
        Directory.CreateDirectory(game.Paths.SchemasDirectory);
        var schema = withUnits ? SchemaText.Replace("\"building_effects_junction_tables\": [", UnitsSchemaText + "\"building_effects_junction_tables\": [", StringComparison.Ordinal) : SchemaText;
        File.WriteAllText(Path.Combine(game.Paths.SchemasDirectory, ObjectsTestSchema.Profile.SchemaFile), schema);
        object?[][] effects = [[Trade], ["e_food"], .. Enumerable.Range(0, 250).Select(i => new object?[] { $"e_bulk_{i:000}" })];
        var pack = new PackBuilder(packType: 1)
            .AddEntry("db/building_levels_tables/data__", DbTableEncoder.Encode(LevelsDefinition, 0, null, [["b1", true]]))
            .AddEntry("db/effects_tables/data__", DbTableEncoder.Encode(EffectsDefinition, 0, null, effects))
            .AddEntry("db/campaign_effect_scopes_tables/data__", DbTableEncoder.Encode(ScopesDefinition, 0, null, Scopes.Select(s => new object?[] { s }).ToArray()))
            .AddEntry("db/building_effects_junction_tables/data__", DbTableEncoder.Encode(JunctionDefinition, 0, null, [["b1", "e_food", "faction_to_region_own", 5]]));
        if (withUnits)
        {
            pack.AddEntry("db/main_units_tables/data__",
                    DbTableEncoder.Encode(MainUnitsDefinition, 0, null, [["wh_main_emp_inf_x"], [TombGuard], ["wh_main_emp_cav_reiksguard"]]))
                .AddEntry("db/building_units_allowed_tables/data__",
                    DbTableEncoder.Encode(UnitsAllowedDefinition, 0, null, [["b1", "wh_main_emp_inf_x", 0, 1, 0, false]]));
        }

        pack.WriteTo(Path.Combine(game.DataPath, "data.pack"));
        // As in the game: effects are named only under "description", which the category names as the candidates' name text.
        ObjectsTestSchema.WriteLocPack(game, new LocRow("effects_description_" + Trade, "Einkommen aus Handel", false));
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        var objectsFolder = Path.Combine(game.Paths.ProfilesDirectory, ObjectsTestSchema.Profile.Id, "objects");
        Directory.CreateDirectory(objectsFolder);
        var category = prefill
            ? CategoryJson.Replace("\"column\": \"description\" } }", "\"column\": \"description\" }, \"prefill\": true }", StringComparison.Ordinal)
            : CategoryJson;
        File.WriteAllText(Path.Combine(objectsFolder, Levels + ".json"),
            withUnits ? category.Replace("\"sections\": [", "\"sections\": [\n" + UnitsSectionJson, StringComparison.Ordinal) : category);

        var workspace = game.NewController(profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        var controller = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        main.Main.Tabs.ObjectOpener = controller;
        controller.EnsureStores();
        var tab = controller.OpenObject(new ObjectRef(Levels, ["b1"], null));
        Assert.Equal(ObjectTabState.Ready, tab.State);
        Assert.NotNull(tab.AssistSource?.Invoke());
        return new Game(game, controller, tab);
    }

    private static void Press(ObjectEditorView view, Key key)
    {
        var area = view.Editor.TextArea;
        var source = PresentationSource.FromVisual(area)!;
        var preview = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        area.RaiseEvent(preview);
        if (!preview.Handled)
        {
            area.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        }
    }

    // Past the delay: the typing has started its request, which is awaited.
    private static async Task AfterDelayAsync(ObjectEditorView view, Window window)
    {
        await Task.Delay(ObjectEditorView.SuggestDelay + TimeSpan.FromMilliseconds(100));
        Assert.NotNull(view.PendingSuggest);
        await view.PendingSuggest!;
        ObjectEditorViewTests.Pump(window);
    }

    private static List<string> Items(ObjectEditorView view) =>
        view.SuggestWindow!.CompletionList.CompletionData.Select(data => data.Text).ToList();

    private static DocumentLine Line(ObjectEditorView view, string text) =>
        view.Editor.Document.GetLineByNumber(ObjectEditorViewTests.LineOf(view, text));

    private static void CaretAtEnd(ObjectEditorView view, string lineText) => view.Editor.TextArea.Caret.Offset = Line(view, lineText).EndOffset;

    // The value of the scope line emptied, the caret in it.
    private static DocumentLine EmptyScopeValue(ObjectEditorView view)
    {
        var line = Line(view, "effect_scope = faction_to_region_own");
        view.Editor.Document.Replace(line.Offset, line.Length, "    effect_scope = ");
        view.Editor.TextArea.Caret.Offset = line.EndOffset;
        return line;
    }

    // A new line with the indent below the line that holds the text, the caret at its end.
    private static DocumentLine NewLineBelow(ObjectEditorView view, string text, string indent) => NewLineBelow(view, Line(view, text), indent);

    private static DocumentLine NewLineBelow(ObjectEditorView view, DocumentLine line, string indent)
    {
        view.Editor.Document.Insert(line.EndOffset, "\n" + indent);
        var added = line.NextLine!;
        view.Editor.TextArea.Caret.Offset = added.EndOffset;
        return added;
    }

    [Fact] public void Typing_in_a_reference_value_opens_the_list_after_the_delay() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);

            view.Editor.TextArea.PerformTextInput("prov");
            Assert.Null(view.SuggestWindow);
            await AfterDelayAsync(view, window);

            Assert.NotNull(view.SuggestWindow);
            Assert.Equal(["faction_to_province_own"], Items(view));
            Assert.Empty(game.Test.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_the_catalog_setting_typing_opens_no_list_and_ctrl_space_still_does() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        game.Controller.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);

            view.Editor.TextArea.PerformTextInput("prov");
            await Task.Delay(ObjectEditorView.SuggestDelay + TimeSpan.FromMilliseconds(100));
            ObjectEditorViewTests.Pump(window);

            Assert.Null(view.PendingSuggest);
            Assert.Null(view.SuggestWindow);

            await view.SuggestAsync(explicitRequest: true);

            Assert.Equal(Scopes.Order(), Items(view).Order());
        }
        finally
        {
            window.Close();
        }
    });

    // Review focus 5: with the catalog setting, an empty new line still gets its whole row through Ctrl+Space.
    [Fact] public void With_the_catalog_setting_ctrl_space_on_an_empty_line_still_writes_the_whole_row() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        game.Controller.SetSuggestionDisplay(SuggestionDisplay.Catalog);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "building_effects_junction", "  ");
            var start = line.Offset;

            view.Editor.TextArea.PerformTextInput("Ein");
            await Task.Delay(ObjectEditorView.SuggestDelay + TimeSpan.FromMilliseconds(100));
            ObjectEditorViewTests.Pump(window);
            Assert.Null(view.PendingSuggest);
            Assert.Null(view.SuggestWindow);

            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(Trade, Items(view)[0]);
            Press(view, Key.Return);

            var (text, cursorOffset) = InsertText.Row(
                ObjectText.RenderCandidateLine(game.Graph, game.Tab.Result!.Category, Junction, "building", "effect", Trade), ObjectText.RowIndentSpaces);
            var document = view.Editor.Document;
            Assert.Equal(text, document.GetText(start, text.Length));
            Assert.Equal(start + cursorOffset, view.Editor.TextArea.Caret.Offset);
            var caretLine = document.GetLineByOffset(view.Editor.TextArea.Caret.Offset);
            Assert.EndsWith("effect_scope = ", document.GetText(caretLine.Offset, view.Editor.TextArea.Caret.Offset - caretLine.Offset));
            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_both_typing_opens_the_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        game.Controller.SetSuggestionDisplay(SuggestionDisplay.Both);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);

            view.Editor.TextArea.PerformTextInput("prov");
            await AfterDelayAsync(view, window);

            Assert.Equal(["faction_to_province_own"], Items(view));
        }
        finally
        {
            window.Close();
        }
    });

    // Review focus 1: the loc name of a row is part of what the typed text is matched against, also while the list is open.
    [Fact] public void Typing_loc_text_finds_the_row_by_its_detail() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "building_effects_junction", "  ");

            view.Editor.TextArea.PerformTextInput("Ein");
            await AfterDelayAsync(view, window);
            Assert.Equal([Trade], Items(view));

            view.Editor.TextArea.PerformTextInput("k");
            ObjectEditorViewTests.Pump(window);
            Assert.Equal([Trade], Items(view));
            Assert.Equal(Trade, view.SuggestWindow!.CompletionList.SelectedItem?.Text);

            Press(view, Key.Return);

            Assert.Equal("  effect = " + Trade, view.Editor.Document.GetText(view.Editor.Document.GetLineByNumber(line.LineNumber)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Typing_on_while_the_list_is_open_filters_it_and_closes_it_when_nothing_matches() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);
            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(Scopes.Length, Items(view).Count);

            view.Editor.TextArea.PerformTextInput("region");
            ObjectEditorViewTests.Pump(window);
            Assert.Equal(["faction_to_region_own"], Items(view));

            view.Editor.TextArea.PerformTextInput("xyz");
            ObjectEditorViewTests.Pump(window);
            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Enter_replaces_only_the_value() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = EmptyScopeValue(view);
            view.Editor.TextArea.PerformTextInput("prov");
            await AfterDelayAsync(view, window);
            var before = view.Editor.Document.Text.Split('\n');

            Press(view, Key.Return);

            var after = view.Editor.Document.Text.Split('\n');
            Assert.Equal(before.Length, after.Length);
            for (var i = 0; i < before.Length; i++)
            {
                Assert.Equal(i == line.LineNumber - 1 ? "    effect_scope = faction_to_province_own" : before[i], after[i]);
            }

            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Escape_closes_without_change() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);
            view.Editor.TextArea.PerformTextInput("prov");
            await AfterDelayAsync(view, window);
            var before = view.Editor.Document.Text;

            Press(view, Key.Escape);

            Assert.Null(view.SuggestWindow);
            Assert.Equal(before, view.Editor.Document.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Ctrl_space_opens_the_unfiltered_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            // The value names one scope; typed, it would find only that one.
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            var binding = view.Editor.InputBindings.OfType<KeyBinding>().Single(b => b.Key == Key.Space && b.Modifiers == ModifierKeys.Control);

            binding.Command.Execute(null);
            Assert.NotNull(view.PendingSuggest);
            await view.PendingSuggest!;

            Assert.Equal(Scopes, Items(view));
            Assert.Equal(Scopes[0], view.SuggestWindow!.CompletionList.SelectedItem?.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Ctrl_space_on_a_number_field_shows_the_field_tool_tip() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "value = 5");

            await view.SuggestAsync(explicitRequest: true);

            Assert.Null(view.SuggestWindow);
            Assert.True(view.HoverToolTip.IsOpen);
            Assert.StartsWith(game.Tab.Texts.AssistFieldHead("value", "I32"), Assert.IsType<string>(view.HoverToolTip.Content));

            // The tool tip belongs to the caret place: moving the caret closes it.
            view.Editor.TextArea.Caret.Offset -= 1;
            Assert.False(view.HoverToolTip.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Typing_in_a_number_field_shows_nothing() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "value = 5");

            view.Editor.TextArea.PerformTextInput("0");
            await AfterDelayAsync(view, window);

            Assert.Null(view.SuggestWindow);
            Assert.False(view.HoverToolTip.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_bool_field_offers_true_and_false() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "enabled = true");

            await view.SuggestAsync(explicitRequest: true);

            Assert.Equal(["true", "false"], Items(view));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void An_empty_line_in_the_effects_section_offers_candidates_and_inserts_a_whole_row() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "building_effects_junction", "  ");
            var start = line.Offset;
            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(Trade, Items(view)[0]);
            Assert.Contains("e_bulk_000", Items(view));

            Press(view, Key.Return);

            var (text, cursorOffset) = InsertText.Row(
                ObjectText.RenderCandidateLine(game.Graph, game.Tab.Result!.Category, Junction, "building", "effect", Trade), ObjectText.RowIndentSpaces);
            var document = view.Editor.Document;
            Assert.Equal(text, document.GetText(start, text.Length));
            Assert.Equal(start + cursorOffset, view.Editor.TextArea.Caret.Offset);
            var caretLine = document.GetLineByOffset(view.Editor.TextArea.Caret.Offset);
            Assert.EndsWith("effect_scope = ", document.GetText(caretLine.Offset, view.Editor.TextArea.Caret.Offset - caretLine.Offset));
            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_new_row_on_a_line_indented_like_a_field_line_lands_at_row_indent() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            // Enter behind a field line keeps its indent of 4.
            var line = NewLineBelow(view, "value = 5", "    ");
            await view.SuggestAsync(explicitRequest: true);

            Press(view, Key.Return);

            var document = view.Editor.Document;
            var lines = document.Text.Split('\n');
            Assert.Equal("  effect = " + Trade, lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = ", lines[line.LineNumber]);
            Assert.Equal("    value = 0", lines[line.LineNumber + 1]);
            var parsed = ObjectTextParser.Parse(document.Text, game.Tab.Result!.View, game.Tab.Result.Category, game.Graph);
            var rows = Assert.Single(parsed.Sections).Rows;
            Assert.Equal(2, rows.Count);
            Assert.Equal(Trade, rows[1].Fields.Single(f => f.Name == "effect").Text);
        }
        finally
        {
            window.Close();
        }
    });

    // Enter behind a field line gives the new line its indent of 4; typing there offers the candidates all the same.
    [Fact] public void Typing_on_a_new_line_indented_like_a_field_line_opens_candidates() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "value = 5", "    ");

            view.Editor.TextArea.PerformTextInput("Ein");
            await AfterDelayAsync(view, window);
            Assert.Equal([Trade], Items(view));
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = " + Trade, lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = ", lines[line.LineNumber]);
            Assert.Equal("    value = 0", lines[line.LineNumber + 1]);
        }
        finally
        {
            window.Close();
        }
    });

    // Spec 5.5: a row head (the candidate field of the section) without field lines below it takes the whole row, empty or partly typed.
    [Fact] public void Typing_at_a_row_head_without_field_lines_inserts_the_whole_row() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "value = 5", "  effect = ");

            view.Editor.TextArea.PerformTextInput("Ein");
            await AfterDelayAsync(view, window);
            Assert.Equal([Trade], Items(view));
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = " + Trade, lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = ", lines[line.LineNumber]);
            Assert.Equal("    value = 0", lines[line.LineNumber + 1]);
            var caretLine = view.Editor.Document.GetLineByOffset(view.Editor.TextArea.Caret.Offset);
            Assert.Equal(line.LineNumber + 1, caretLine.LineNumber);
        }
        finally
        {
            window.Close();
        }
    });

    // The same with Ctrl+Space on the empty value: the list is not filtered, the choice writes the whole row.
    [Fact] public void With_prefill_a_new_row_on_an_empty_line_takes_the_template_of_its_candidate() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(prefill: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "building_effects_junction", "  ");

            view.Editor.TextArea.PerformTextInput("e_fo");
            await AfterDelayAsync(view, window);
            Assert.Equal(["e_food"], Items(view));
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = e_food", lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = faction_to_region_own", lines[line.LineNumber]);
            Assert.Equal("    value = 5", lines[line.LineNumber + 1]);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_prefill_a_row_head_without_field_lines_takes_the_template_too() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(prefill: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "value = 5", "  effect = ");

            view.Editor.TextArea.PerformTextInput("e_fo");
            await AfterDelayAsync(view, window);
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = e_food", lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = faction_to_region_own", lines[line.LineNumber]);
            Assert.Equal("    value = 5", lines[line.LineNumber + 1]);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_prefill_the_tool_tip_over_a_value_ends_with_the_template_statistics() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(prefill: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var texts = game.Tab.Texts;
            var value = Line(view, "value = 5").LineNumber;
            var scope = Line(view, "effect_scope = faction_to_region_own").LineNumber;

            var overValue = await view.ToolTipAtAsync(ObjectEditorViewTests.PointOf(view, value, 13));
            var overScope = await view.ToolTipAtAsync(ObjectEditorViewTests.PointOf(view, scope, 22));
            var overName = await view.ToolTipAtAsync(ObjectEditorViewTests.PointOf(view, value, 6));

            Assert.EndsWith("\n" + texts.AssistTemplateNumber("5", 1, 1, "5", "5"), overValue);
            Assert.EndsWith("\n" + texts.AssistTemplateText("faction_to_region_own", 1, 1), overScope);
            Assert.EndsWith("\n" + texts.AssistTemplateNumber("5", 1, 1, "5", "5"), overName);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Without_prefill_the_tool_tip_has_no_template_statistics() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var value = Line(view, "value = 5").LineNumber;

            var text = await view.ToolTipAtAsync(ObjectEditorViewTests.PointOf(view, value, 13));

            Assert.DoesNotContain(game.Tab.Texts.AssistTemplateNumber("5", 1, 1, "5", "5"), text);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_prefill_a_row_with_an_empty_candidate_shows_no_template_statistics() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(prefill: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var head = NewLineBelow(view, "value = 5", "  effect = ").LineNumber;
            var document = view.Editor.Document;
            document.Insert(document.GetLineByNumber(head).EndOffset, "\n    value = 5");
            ObjectEditorViewTests.Pump(window);

            var text = await view.ToolTipAtAsync(ObjectEditorViewTests.PointOf(view, head + 1, 13));

            Assert.DoesNotContain(game.Tab.Texts.AssistTemplateNumber("5", 1, 1, "5", "5"), text ?? string.Empty);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void With_prefill_a_candidate_without_template_writes_the_row_as_before() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(prefill: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "value = 5", "  effect = ");

            view.Editor.TextArea.PerformTextInput("Ein");
            await AfterDelayAsync(view, window);
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = " + Trade, lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = ", lines[line.LineNumber]);
            Assert.Equal("    value = 0", lines[line.LineNumber + 1]);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Ctrl_space_at_an_empty_row_head_without_field_lines_inserts_the_whole_row() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = NewLineBelow(view, "value = 5", "  effect = ");
            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(Trade, Items(view)[0]);

            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  effect = " + Trade, lines[line.LineNumber - 1]);
            Assert.Equal("    effect_scope = ", lines[line.LineNumber]);
            Assert.Equal("    value = 0", lines[line.LineNumber + 1]);
        }
        finally
        {
            window.Close();
        }
    });

    // Acceptance A3: Enter behind a field line leaves 4 spaces, "allows wh2" typed there is a started row head; the pick writes the whole row at
    // row indent with its field lines, the caret behind the unit.
    [Fact] public void Typing_a_sentence_row_at_field_line_indent_inserts_the_whole_row_at_row_indent() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(withUnits: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var number = NewLineBelow(view, "enabled = false", "    ").LineNumber;

            view.Editor.TextArea.PerformTextInput("allows wh2");
            await AfterDelayAsync(view, window);
            Assert.Equal([TombGuard], Items(view));
            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  allows " + TombGuard, lines[number - 1]);
            Assert.Equal("    XP = 0", lines[number]);
            Assert.Equal("    conditions = 0", lines[number + 1]);
            Assert.Equal("    enabled = false", lines[number + 2]);
            Assert.Equal(view.Editor.Document.GetLineByNumber(number).EndOffset, view.Editor.TextArea.Caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    // The same sentence typed on a 4-space line inside the block of a row (Enter behind "    XP = 0", "    key = 1" below): it belongs to the
    // row above, so it opens no list, typed or with Ctrl+Space, as before acceptance A3.
    [Fact] public void Typing_a_sentence_row_inside_the_block_of_a_row_opens_no_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync(withUnits: true);
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            NewLineBelow(view, "XP = 0", "    ");
            Assert.Equal("    key = 1", view.Editor.Document.GetText(Line(view, "XP = 0").NextLine!.NextLine!));

            view.Editor.TextArea.PerformTextInput("allows wh2");
            await AfterDelayAsync(view, window);
            Assert.Null(view.SuggestWindow);

            await view.SuggestAsync(explicitRequest: true);
            Assert.Null(view.SuggestWindow);
            Assert.False(view.HoverToolTip.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    // With field lines below the row head, only the value changes (they belong to the row).
    [Fact] public void Typing_at_a_row_head_with_field_lines_below_changes_only_the_value() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var head = Line(view, "effect = e_food");
            view.Editor.Document.Replace(head.Offset, head.Length, "  effect = ");
            view.Editor.TextArea.Caret.Offset = head.EndOffset;
            var before = view.Editor.Document.Text.Split('\n');

            view.Editor.TextArea.PerformTextInput("Ein");
            await AfterDelayAsync(view, window);
            Press(view, Key.Return);

            var after = view.Editor.Document.Text.Split('\n');
            Assert.Equal(before.Length, after.Length);
            for (var i = 0; i < before.Length; i++)
            {
                Assert.Equal(i == head.LineNumber - 1 ? "  effect = " + Trade : before[i], after[i]);
            }
        }
        finally
        {
            window.Close();
        }
    });

    // A newer request drops an older one even when it ends early itself (here: the tab has no assist any more).
    [Fact] public void A_newer_request_supersedes_an_older_one() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;
            var older = view.SuggestAsync(explicitRequest: true);
            var assist = game.Tab.AssistSource;
            game.Tab.AssistSource = () => null;

            await view.SuggestAsync(explicitRequest: true);
            game.Tab.AssistSource = assist;
            gate.SetResult();
            await older;

            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    // Review focus 2: an answer that comes after the caret moved belongs to another place.
    [Fact] public void A_result_after_the_caret_moved_is_dropped() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;

            var pending = view.SuggestAsync(explicitRequest: true);
            Assert.False(pending.IsCompleted);
            CaretAtEnd(view, "enabled = true");
            gate.SetResult();
            await pending;
            Assert.Null(view.SuggestWindow);

            // The same request that is not held opens the list: the drop above was the caret, not a broken request.
            view.BeforeAssist = null;
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await view.SuggestAsync(explicitRequest: true);
            Assert.NotNull(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_result_after_a_text_change_is_dropped() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;
            var caret = view.Editor.TextArea.Caret.Offset;

            var pending = view.SuggestAsync(explicitRequest: true);
            view.Editor.Document.Insert(view.Editor.Document.TextLength, "\n");
            Assert.Equal(caret, view.Editor.TextArea.Caret.Offset);
            gate.SetResult();
            await pending;

            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_result_after_a_tab_switch_is_dropped() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "value = 5");
            var gate = new TaskCompletionSource();
            view.BeforeAssist = () => gate.Task;

            // A number field: the answer would be the tool tip of the field.
            var pending = view.SuggestAsync(explicitRequest: true);
            view.DataContext = null;
            gate.SetResult();
            await pending;

            Assert.Null(view.SuggestWindow);
            Assert.False(view.HoverToolTip.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_tab_switch_closes_the_open_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await view.SuggestAsync(explicitRequest: true);
            var list = view.SuggestWindow!;

            view.DataContext = null;

            Assert.Null(view.SuggestWindow);
            Assert.False(list.IsVisible);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Typing_and_moving_the_caret_away_opens_no_late_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            EmptyScopeValue(view);
            view.Editor.TextArea.PerformTextInput("prov");
            CaretAtEnd(view, "enabled = true");

            await Task.Delay(ObjectEditorView.SuggestDelay + TimeSpan.FromMilliseconds(100));
            if (view.PendingSuggest is { } pending)
            {
                await pending;
            }

            Assert.Null(view.SuggestWindow);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void No_suggestions_on_the_head_line() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            view.Editor.TextArea.Caret.Offset = view.Editor.Document.GetLineByNumber(1).EndOffset;

            await view.SuggestAsync(explicitRequest: true);

            Assert.Null(view.SuggestWindow);
            Assert.False(view.HoverToolTip.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void At_most_200_items() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            NewLineBelow(view, "building_effects_junction", "  ");

            await view.SuggestAsync(explicitRequest: true);

            Assert.Equal(200, SuggestionSource.MaxShown);
            Assert.Equal(SuggestionSource.MaxShown, Items(view).Count);
        }
        finally
        {
            window.Close();
        }
    });

    // A fault of the request (here the test hook in front of the assist) is logged by its type only, closes the list and leaves no faulted task.
    [Fact] public void A_failing_request_is_logged_and_closes_the_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await view.SuggestAsync(explicitRequest: true);
            Assert.NotNull(view.SuggestWindow);
            view.BeforeAssist = () => throw new InvalidOperationException("faction_to_region_own");

            var pending = view.SuggestAsync(explicitRequest: true);
            await pending;

            Assert.True(pending.IsCompletedSuccessfully);
            Assert.Null(view.SuggestWindow);
            var error = Assert.Single(game.Test.Log.Errors);
            Assert.Contains(nameof(InvalidOperationException), error, StringComparison.Ordinal);
            Assert.DoesNotContain("faction_to_region_own", error, StringComparison.Ordinal);
        }
        finally
        {
            window.Close();
        }
    });

    // Puts the caret and waits until the view told the tab about it.
    private static async Task RestCaretAsync(Window window)
    {
        await Task.Delay(ObjectEditorView.CaretDelay + TimeSpan.FromMilliseconds(100));
        ObjectEditorViewTests.Pump(window);
    }

    private static CaretValueField ScopeField => new(Junction, 2, "effect_scope");

    [Fact] public void The_caret_in_a_value_reports_the_value_field() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await RestCaretAsync(window);
            Assert.Equal(ScopeField, game.Tab.Caret!.Value);

            view.Editor.TextArea.Caret.Offset = view.Editor.Document.GetLineByNumber(1).EndOffset;
            await RestCaretAsync(window);
            Assert.Null(game.Tab.Caret!.Value);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Replace_value_replaces_only_the_value_at_the_caret() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            var line = Line(view, "effect_scope = faction_to_region_own");
            var number = line.LineNumber;
            view.Editor.TextArea.Caret.Offset = line.EndOffset;
            var before = view.Editor.Document.Text.Split('\n');

            game.Tab.RequestReplaceValue(ScopeField, "building_to_building_own");

            var after = view.Editor.Document.Text.Split('\n');
            Assert.Equal(before.Length, after.Length);
            for (var i = 0; i < before.Length; i++)
            {
                Assert.Equal(i == number - 1 ? "    effect_scope = building_to_building_own" : before[i], after[i]);
            }

            Assert.Equal(view.Editor.Document.GetLineByNumber(number).EndOffset, view.Editor.TextArea.Caret.Offset);
            Assert.Equal(view.Editor.Text, game.Tab.Text);
        }
        finally
        {
            window.Close();
        }
    });

    // Review focus 2: the tools hear the caret late, so a request can name a field the caret already left.
    [Fact] public void Replace_value_for_another_field_than_the_one_at_the_caret_writes_nothing() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "value = 5");
            var before = view.Editor.Document.Text;
            var caret = view.Editor.TextArea.Caret.Offset;

            game.Tab.RequestReplaceValue(ScopeField, "building_to_building_own");

            Assert.Equal(before, view.Editor.Document.Text);
            Assert.Equal(caret, view.Editor.TextArea.Caret.Offset);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Replace_value_closes_an_open_suggestion_list() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await view.SuggestAsync(explicitRequest: true);
            var list = view.SuggestWindow!;

            game.Tab.RequestReplaceValue(ScopeField, "building_to_building_own");

            Assert.Null(view.SuggestWindow);
            Assert.False(list.IsVisible);
            Line(view, "effect_scope = building_to_building_own");
        }
        finally
        {
            window.Close();
        }
    });

    // A trait whose effects point at one of its levels (the game of the catalog tests): t1 has l1 (e_gold) and l2 (e_food), t2 has no level.
    private static async Task<(CatalogControllerTests.Setup Setup, ObjectTabViewModel Tab)> OpenTraitAsync(string trait)
    {
        var setup = await CatalogControllerTests.CreateTraitsAsync();
        var tab = CatalogControllerTests.Open(setup, trait, "traits_tables");
        Assert.NotNull(tab.AssistSource?.Invoke());
        return (setup, tab);
    }

    [Fact] public void A_new_row_of_a_passed_through_section_takes_the_level_above_the_caret() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t1");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            // Below the field line of the effect of the second level.
            var line = NewLineBelow(view, Line(view, "effect = e_food").NextLine!, "  ");
            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(["e_gold", "e_food", "e_unit"], Items(view));

            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  level = l2  effect = e_gold", lines[line.LineNumber - 1]);
            Assert.Equal("    scope = ", lines[line.LineNumber]);
            Assert.Empty(setup.Game.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    // The text typed so far is no row of its own, which would have no level.
    [Fact] public void A_typed_start_of_a_new_row_takes_the_level_above_it_too() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t1");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            var line = NewLineBelow(view, Line(view, "effect = e_food").NextLine!, "  ");

            view.Editor.TextArea.PerformTextInput("e_un");
            await AfterDelayAsync(view, window);
            Assert.Equal(["e_unit"], Items(view));
            Press(view, Key.Return);

            Assert.Equal("  level = l2  effect = e_unit", view.Editor.Document.GetText(view.Editor.Document.GetLineByNumber(line.LineNumber)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_row_head_without_field_lines_keeps_its_level() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t1");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            // Below the effect of the first level.
            var line = NewLineBelow(view, Line(view, "effect = e_gold").NextLine!, "  level = l2  effect = ");
            await view.SuggestAsync(explicitRequest: true);

            Press(view, Key.Return);

            var lines = view.Editor.Document.Text.Split('\n');
            Assert.Equal("  level = l2  effect = e_gold", lines[line.LineNumber - 1]);
            Assert.Equal("    scope = ", lines[line.LineNumber]);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_row_head_with_a_level_the_block_does_not_have_keeps_it_and_every_entry_says_so() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t1");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            var line = NewLineBelow(view, Line(view, "effect = e_gold").NextLine!, "  level = l7  effect = ");
            await view.SuggestAsync(explicitRequest: true);
            var notice = setup.Texts.CatalogNoticeUnknownParent("section.levels", "l7");
            Assert.All(view.SuggestWindow!.CompletionList.CompletionData,
                data => Assert.EndsWith(notice, Assert.IsType<string>(data.Description), StringComparison.Ordinal));

            Press(view, Key.Return);

            Assert.Equal("  level = l7  effect = e_gold", view.Editor.Document.Text.Split('\n')[line.LineNumber - 1]);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void Without_a_level_no_whole_row_is_offered() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t2");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            var document = view.Editor.Document;
            foreach (var typed in new[] { "  ", "  effect = " })
            {
                var before = document.TextLength;
                document.Insert(before, "\n\nlevel_effects\n" + typed);
                var caret = document.TextLength;
                view.Editor.TextArea.Caret.Offset = caret;

                await view.SuggestAsync(explicitRequest: true);
                Assert.Null(view.SuggestWindow);

                // The same place with a level in the text offers the row.
                document.Insert(caret, "\n\ntrait_levels\n  key = l9");
                view.Editor.TextArea.Caret.Offset = caret;
                await view.SuggestAsync(explicitRequest: true);
                Assert.Equal(["e_gold", "e_food", "e_unit"], Items(view));
                Press(view, Key.Escape);
                document.Remove(before, document.TextLength - before);
            }

            Assert.Empty(setup.Game.Log.Errors);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void The_parent_field_offers_the_levels_of_the_block() => Sta.RunAsync(async () =>
    {
        var (setup, tab) = await OpenTraitAsync("t1");
        using var _ = setup;
        var (view, window) = ObjectEditorViewTests.Create(tab);
        try
        {
            var document = view.Editor.Document;
            NewLineBelow(view, "key = l2", "  key = l9");
            var line = Line(view, "effect = e_food");
            view.Editor.TextArea.Caret.Offset = line.Offset + "  level = l2".Length;

            await view.SuggestAsync(explicitRequest: true);

            // With the typed level, without l8 of another trait.
            Assert.Equal(["l1", "l2", "l9"], Items(view));

            Press(view, Key.Return);

            Assert.Equal("  level = l1  effect = e_food", document.GetText(line));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact] public void A_building_section_is_suggested_as_before() => Sta.RunAsync(async () =>
    {
        using var game = await OpenAsync();
        var (view, window) = ObjectEditorViewTests.Create(game.Tab);
        try
        {
            CaretAtEnd(view, "effect_scope = faction_to_region_own");
            await view.SuggestAsync(explicitRequest: true);
            Assert.Equal(Scopes, Items(view));
            Press(view, Key.Escape);

            var line = NewLineBelow(view, "value = 5", "  ");
            await view.SuggestAsync(explicitRequest: true);
            Press(view, Key.Return);

            // No parent on the row head: the row points at the building itself.
            Assert.Equal("  effect = " + Trade, view.Editor.Document.GetText(view.Editor.Document.GetLineByNumber(line.LineNumber)));
        }
        finally
        {
            window.Close();
        }
    });
}
