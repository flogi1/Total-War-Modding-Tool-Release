namespace TotalWarModTool.Objects.Tests;

public class CategoryDefinitionsTests
{
    private const string ValidFile = """
        {
          "schemaVersion": 1,
          "rootTable": "building_levels_tables",
          "titleKey": "objects.category.building",
          "sections": [
            { "table": "building_effects_junction_tables", "titleKey": "objects.section.effects", "mode": "list" },
            { "table": "building_level_required_technology_junctions_tables", "titleKey": "objects.section.requirements",
              "mode": "sentence", "pattern": "requires technology {technology_key}" },
            { "table": "cai_construction_system_synergies_tables", "hidden": true }
          ]
        }
        """;

    private static CategoryLoadResult Load(TempDir tmp, params (string Name, string Content)[] files)
    {
        foreach (var (name, content) in files)
        {
            File.WriteAllText(tmp.File(name), content);
        }

        return CategoryDefinitions.LoadAll(tmp.Path);
    }

    [Fact]
    public void A_valid_file_is_loaded_with_defaults()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("building.json", ValidFile));

        Assert.Empty(result.Problems);
        var category = result.ByRootTable["building_levels_tables"];
        Assert.Equal("objects.category.building", category.TitleKey);
        Assert.Equal(3, category.Sections.Count);
        Assert.Equal(SectionMode.List, category.Sections[0].Mode);
        Assert.Equal("objects.section.effects", category.Sections[0].TitleKey);
        Assert.Equal(SectionMode.Sentence, category.Sections[1].Mode);
        Assert.Equal("requires technology {technology_key}", category.Sections[1].Pattern);
        Assert.True(category.Sections[2].Hidden);
        Assert.Equal(SectionMode.List, category.Sections[2].Mode);
        Assert.Null(category.Sections[2].TitleKey);
        Assert.All(category.Sections, rule => Assert.Null(rule.FieldName));
        Assert.False(category.Sections[0].Hidden);
    }

    [Fact]
    public void A_section_with_copy_owned_loads()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("owned.json",
            """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "copy": "owned" }, { "table": "y" }, { "table": "z", "copy": null } ] }"""));

        Assert.Empty(result.Problems);
        var sections = result.ByRootTable["a_tables"].Sections;
        Assert.True(sections[0].CopyOwned);
        Assert.False(sections[1].CopyOwned);
        Assert.False(sections[2].CopyOwned);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("Owned ")]
    public void A_copy_value_other_than_owned_is_a_problem(string value)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad_copy.json",
            "{ \"schemaVersion\": 1, \"rootTable\": \"a_tables\", \"titleKey\": \"t\", \"sections\": [ { \"table\": \"x\", \"copy\": \"" + value + "\" } ] }"));

        Assert.Empty(result.ByRootTable);
        var problem = Assert.Single(result.Problems);
        Assert.Contains("copy must be \"owned\".", problem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_copy_value_that_is_not_text_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("number_copy.json",
            """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "copy": true } ] }"""));

        Assert.Contains("copy must be \"owned\".", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hidden_section_cannot_be_copied()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("hidden_owned.json",
            """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "hidden": true, "copy": "owned" } ] }"""));

        Assert.Empty(result.ByRootTable);
        Assert.Contains("a hidden section cannot be copied.", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_through_rule_is_read()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("through.json",
            """
            { "schemaVersion": 2, "rootTable": "r_tables", "titleKey": "t", "sections": [
              { "table": "b_tables", "field": "a", "through": { "table": "a_tables" } },
              { "table": "c_tables", "field": "a", "through": { "table": "A", "field": "root" } },
              { "table": "a_tables", "copy": "owned" }
            ] }
            """));

        Assert.Empty(result.Problems);
        var sections = result.ByRootTable["r_tables"].Sections;
        Assert.Equal(new ThroughRule("a_tables", null), sections[0].Through);
        Assert.Equal(new ThroughRule("A", "root"), sections[1].Through);
        Assert.Null(sections[2].Through);
    }

    private const string Parent = """{ "table": "a_tables", "copy": "owned" }""";
    private const string NoParent = "through.table needs a section rule with copy \"owned\" that is not passed through itself.";

    [Theory]
    [InlineData("""{ "table": "b", "field": "a", "through": "a_tables" }""", Parent, "through must be an object.")]
    [InlineData("""{ "table": "b", "field": "a", "through": { } }""", Parent, "through.table is missing")]
    [InlineData("""{ "table": "b", "through": { "table": "a_tables" } }""", Parent, "through needs field.")]
    [InlineData("""{ "table": "b", "field": "a", "hidden": true, "through": { "table": "a_tables" } }""", Parent, "a hidden section cannot be passed through.")]
    [InlineData("""{ "table": "b", "field": "a", "copy": "owned", "through": { "table": "a_tables" } }""", Parent, "a passed-through section cannot be copied.")]
    [InlineData("""{ "table": "b", "field": "a", "mode": "sentence", "pattern": "needs {a}", "through": { "table": "a_tables" } }""", Parent, "a passed-through section must be a list.")]
    [InlineData("""{ "table": "b", "field": "a", "through": { "table": "x_tables" } }""", Parent, NoParent)]
    [InlineData("""{ "table": "b", "field": "a", "through": { "table": "a_tables" } }""", """{ "table": "a_tables" }""", NoParent)]
    [InlineData("""{ "table": "b", "field": "a", "through": { "table": "a_tables", "field": "root" } }""", """{ "table": "a_tables", "field": "other", "copy": "owned" }""", NoParent)]
    [InlineData("""{ "table": "b", "field": "a", "through": { "table": "c_tables" } }""", """{ "table": "c_tables", "field": "a", "through": { "table": "a_tables" } }, { "table": "a_tables", "copy": "owned" }""", NoParent)]
    public void A_through_rule_that_cannot_work_is_a_problem(string rule, string others, string detail)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad_through.json",
            "{ \"schemaVersion\": 2, \"rootTable\": \"r_tables\", \"titleKey\": \"t\", \"sections\": [ " + rule + ", " + others + " ] }"));

        Assert.Empty(result.ByRootTable);
        var problem = Assert.Single(result.Problems);
        Assert.StartsWith("sections[0]: ", problem.Detail, StringComparison.Ordinal);
        Assert.Contains(detail, problem.Detail, StringComparison.Ordinal);
    }

    private const string Version2File = """
        {
          "schemaVersion": 2,
          "rootTable": "building_levels_tables",
          "titleKey": "objects.category.building",
          "sections": [
            { "table": "building_units_allowed_tables", "field": "unit",
              "candidates": {
                "field": "unit",
                "nameText": { "table": "land_units_tables", "column": "onscreen_name", "via": "land_unit" },
                "categoryField": "caste",
                "factionPath": [ { "table": "units_custom_battle_permissions_tables", "join": "unit", "take": "faction" } ]
              } },
            { "table": "building_effects_junction_tables", "field": "effect",
              "candidates": { "field": "effect", "categoryKeyMarker": "_effect_" } }
          ],
          "explanations": [
            { "table": "building_levels_tables", "field": "value_damaged", "textKey": "objects.explain.value_damaged", "certain": false }
          ]
        }
        """;

    [Fact]
    public void A_version_1_file_still_loads_with_empty_candidates_and_explanations()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("building.json", ValidFile));

        Assert.Empty(result.Problems);
        var category = result.ByRootTable["building_levels_tables"];
        Assert.All(category.Sections, rule => Assert.Null(rule.Candidates));
        Assert.Empty(category.Explanations);
    }

    [Fact]
    public void A_version_2_file_loads_candidates_and_explanations()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("building.json", Version2File));

        Assert.Empty(result.Problems);
        var category = result.ByRootTable["building_levels_tables"];
        var units = Assert.IsType<CandidateRule>(category.Sections[0].Candidates);
        Assert.Equal("unit", units.FieldName);
        Assert.Equal("land_units_tables", units.NameText!.Table);
        Assert.Equal("onscreen_name", units.NameText.Column);
        Assert.Equal("land_unit", units.NameVia);
        Assert.Equal("caste", units.CategoryField);
        Assert.Null(units.CategoryKeyMarker);
        var hop = Assert.Single(units.FactionPath);
        Assert.Equal(new FactionHop("units_custom_battle_permissions_tables", "unit", "faction"), hop);

        var effects = Assert.IsType<CandidateRule>(category.Sections[1].Candidates);
        Assert.Equal("effect", effects.FieldName);
        Assert.Null(effects.NameText);
        Assert.Null(effects.NameVia);
        Assert.Null(effects.CategoryField);
        Assert.Equal("_effect_", effects.CategoryKeyMarker);
        Assert.Empty(effects.FactionPath);

        var explanation = Assert.Single(category.Explanations);
        Assert.Equal("building_levels_tables", explanation.Table);
        Assert.Equal("value_damaged", explanation.Field);
        Assert.Equal("objects.explain.value_damaged", explanation.TextKey);
        Assert.False(explanation.Certain);
    }

    // Both tables hang on the building level and have an integer key of their own. Copied with the value of the template, the insert
    // collides with the row of the template and the wizard refuses the copy (every building with a garrison).
    [Theory]
    [InlineData("building_units_allowed_tables", "building")]
    [InlineData("building_level_armed_citizenry_junctions_tables", "building_level")]
    public void The_shipped_building_category_copies_rows_with_an_integer_key_of_their_own_under_new_keys(string table, string field)
    {
        var building = CategoryDefinitions.LoadAll(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", "objects")).ByRootTable["building_levels_tables"];

        var rule = ObjectText.RuleFor(building, table, field);

        Assert.NotNull(rule);
        Assert.True(rule.CopyOwned);
        Assert.False(rule.Hidden);
    }

    [Fact]
    public void Root_key_rows_load()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("a.json", """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "rootKeyRows": [ "a_info_tables" ] }"""),
            ("b.json", """{ "schemaVersion": 1, "rootTable": "b_tables", "titleKey": "t", "rootKeyRows": null }"""));

        Assert.Empty(result.Problems);
        Assert.Equal(["a_info_tables"], result.ByRootTable["a_tables"].RootKeyRows);
        Assert.Empty(result.ByRootTable["b_tables"].RootKeyRows);
    }

    [Theory]
    [InlineData("\"x_tables\"")]
    [InlineData("[1]")]
    [InlineData("[\" \"]")]
    public void A_malformed_root_key_rows_entry_is_a_problem(string value)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("a.json", $$"""{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "rootKeyRows": {{value}} }"""));

        Assert.Contains("rootKeyRows", Assert.Single(result.Problems).Detail);
        Assert.Empty(result.ByRootTable);
    }

    [Fact]
    public void The_shipped_category_files_load_without_problems_and_declare_candidates()
    {
        var result = CategoryDefinitions.LoadAll(Path.Combine(RepoRoot.Find(), "profiles", "warhammer_3", "objects"));

        Assert.Empty(result.Problems);
        Assert.Equal(2, result.ByRootTable.Count);

        var building = result.ByRootTable["building_levels_tables"];
        var withCandidates = building.Sections.Where(rule => rule.Candidates != null).ToList();
        Assert.Equal(7, withCandidates.Count);
        Assert.Equal(2, building.TextFields.Count);

        var units = withCandidates.Single(rule => rule.Table == "building_units_allowed_tables").Candidates!;
        Assert.Equal("unit", units.FieldName);
        Assert.Equal("land_units_tables", units.NameText!.Table);
        Assert.Equal("land_unit", units.NameVia);
        Assert.Equal("caste", units.CategoryField);
        Assert.Null(units.CategoryKeyMarker);
        Assert.Equal([new FactionHop("units_custom_battle_permissions_tables", "unit", "faction")], units.FactionPath);

        var effects = withCandidates.Single(rule => rule.Table == "building_effects_junction_tables").Candidates!;
        Assert.Equal("effect", effects.FieldName);
        Assert.Equal("effects_tables", effects.NameText!.Table);
        Assert.Null(effects.CategoryField);
        Assert.Equal("_effect_", effects.CategoryKeyMarker);
        Assert.Empty(effects.FactionPath);
        Assert.True(effects.Prefill);
        Assert.False(units.Prefill);

        var technologies = withCandidates.Single(rule => rule.Table == "building_level_required_technology_junctions_tables").Candidates!;
        Assert.Equal("technology_key", technologies.FieldName);
        Assert.Equal("technologies_tables", technologies.NameText!.Table);
        Assert.Equal(
            [new FactionHop("technology_nodes_tables", "technology_key", "technology_node_set"), new FactionHop("technology_node_sets_tables", "key", "culture")],
            technologies.FactionPath);

        var upgradesRule = withCandidates.Single(rule => rule.Table == "building_upgrades_junction_tables");
        Assert.Equal("from", upgradesRule.FieldName);
        Assert.Equal("to", upgradesRule.Candidates!.FieldName);
        Assert.Null(upgradesRule.Candidates.NameText);
        Assert.Empty(upgradesRule.Candidates.FactionPath);

        var sets = building.Sections.Single(rule => rule.Table == "building_set_to_building_junctions_tables");
        Assert.Equal("building_level", sets.FieldName);
        Assert.Equal("objects.section.sets", sets.TitleKey);
        Assert.Equal(SectionMode.List, sets.Mode);
        Assert.Equal("building_set", sets.Candidates!.FieldName);
        Assert.Equal(("building_sets_tables", "onscreen_name"), (sets.Candidates.NameText!.Table, sets.Candidates.NameText.Column));
        Assert.Equal("required", withCandidates.Single(rule => rule.Table == "building_level_required_buildings_tables").Candidates!.FieldName);
        Assert.Equal("to", withCandidates.Single(rule => rule.Table == "building_downgrade_junctions_tables").Candidates!.FieldName);

        var trait = result.ByRootTable["character_traits_tables"];
        Assert.Equal("objects.category.trait", trait.TitleKey);
        // The levels belong to the trait whatever their key looks like: copied as sub-objects, not left out as rows that only point at it.
        Assert.Equal(2, trait.Sections.Count);
        var levels = trait.Sections[0];
        Assert.Equal(("character_trait_levels_tables", true, false), (levels.Table, levels.CopyOwned, levels.Hidden));
        Assert.Null(levels.Candidates);
        // The effects hang on the levels, not on the trait: passed through to the trait block.
        var levelEffects = trait.Sections[1];
        Assert.Equal(("trait_level_effects_tables", "trait_level"), (levelEffects.Table, levelEffects.FieldName));
        Assert.Equal(new ThroughRule("character_trait_levels_tables", null), levelEffects.Through);
        Assert.Equal(("objects.section.effects", SectionMode.List), (levelEffects.TitleKey, levelEffects.Mode));
        Assert.Equal("effect", levelEffects.Candidates!.FieldName);
        Assert.Equal(("effects_tables", "description"), (levelEffects.Candidates.NameText!.Table, levelEffects.Candidates.NameText.Column));
        Assert.Equal(("_effect_", true), (levelEffects.Candidates.CategoryKeyMarker, levelEffects.Candidates.Prefill));
        Assert.Empty(levelEffects.Candidates.FactionPath);
        Assert.Equal(9, trait.Explanations.Count);

        // The game stops at an empty effect_scope; vanilla leaves it empty in none of its rows.
        Assert.True(building.IsRequired("building_effects_junction_tables", "effect_scope"));
        Assert.False(building.IsRequired("building_effects_junction_tables", "context_requirement"));
    }

    [Fact]
    public void Required_fields_load_with_certain_false_by_default_and_are_matched_ignoring_case()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "requiredFields": [ { "table": "t_tables", "field": "a" }, { "table": "t_tables", "field": "b", "certain": true } ] }"""));

        Assert.Empty(result.Problems);
        var category = result.ByRootTable["a_tables"];
        Assert.Equal([new RequiredField("t_tables", "a", false), new RequiredField("t_tables", "b", true)], category.RequiredFields);
        Assert.True(category.IsRequired("T_TABLES", "A"));
        Assert.False(category.IsRequired("t_tables", "c"));
    }

    [Fact]
    public void A_file_without_required_fields_has_none()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json", """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t" }"""));

        Assert.Empty(result.ByRootTable["a_tables"].RequiredFields);
    }

    [Theory]
    [InlineData("\"requiredFields\": { }", "requiredFields must be an array")]
    [InlineData("\"requiredFields\": [ 1 ]", "requiredFields[0]: must be an object")]
    [InlineData("\"requiredFields\": [ { \"table\": \"t\" } ]", "requiredFields[0]: ")]
    [InlineData("\"requiredFields\": [ { \"table\": \"t\", \"field\": \"f\", \"certain\": 1 } ]", "certain must be true or false")]
    public void A_bad_required_field_is_a_problem(string required, string detailContains)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json", "{ \"schemaVersion\": 2, \"rootTable\": \"a_tables\", \"titleKey\": \"t\", " + required + " }"));

        Assert.Empty(result.ByRootTable);
        Assert.Contains(detailContains, Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    private const string TextFieldsJson = """
        "textFields": [
          { "table": "building_culture_variants_tables", "field": "short_description",
            "text": { "table": "building_short_description_texts", "column": "short_description" } },
          { "table": "building_culture_variants_tables", "field": "description",
            "text": { "table": "building_description_texts", "column": "long_description" } }
        ]
        """;

    private static string WithTextFields(string textFields) =>
        "{ \"schemaVersion\": 2, \"rootTable\": \"a_tables\", \"titleKey\": \"t\", " + textFields + " }";

    [Fact]
    public void Text_fields_are_read_with_their_prefix()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json", WithTextFields(TextFieldsJson)));

        Assert.Empty(result.Problems);
        var fields = result.ByRootTable["a_tables"].TextFields;
        Assert.Equal(2, fields.Count);
        Assert.Equal("building_short_description_texts_short_description_", fields[0].Prefix);
        Assert.Equal("building_description_texts_long_description_", fields[1].Prefix);
        Assert.Equal(["short_description"], result.ByRootTable["a_tables"].FieldsWithPrefix("BUILDING_CULTURE_VARIANTS_TABLES", "building_short_description_texts_short_description_"));
    }

    [Fact]
    public void A_text_table_with_tables_suffix_gives_the_same_prefix()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json", WithTextFields("\"textFields\": [ { \"table\": \"t\", \"field\": \"f\", \"text\": { \"table\": \"x_tables\", \"column\": \"c\" } } ]")));

        Assert.Equal("x_c_", Assert.Single(result.ByRootTable["a_tables"].TextFields).Prefix);
    }

    [Fact]
    public void Missing_text_fields_are_empty()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json", """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t" }"""));

        Assert.Empty(result.ByRootTable["a_tables"].TextFields);
    }

    [Theory]
    [InlineData("\"textFields\": { }", "textFields must be an array")]
    [InlineData("\"textFields\": [ 1 ]", "textFields[0]: must be an object")]
    [InlineData("\"textFields\": [ { \"field\": \"f\", \"text\": { \"table\": \"x\", \"column\": \"c\" } } ]", "textFields[0]: ")]
    [InlineData("\"textFields\": [ { \"table\": \"t\", \"text\": { \"table\": \"x\", \"column\": \"c\" } } ]", "textFields[0]: ")]
    [InlineData("\"textFields\": [ { \"table\": \"t\", \"field\": \"f\" } ]", "textFields[0]: ")]
    [InlineData("\"textFields\": [ { \"table\": \"t\", \"field\": \"f\", \"text\": { \"table\": \"x\" } } ]", "textFields[0]: ")]
    public void A_broken_text_field_is_a_problem(string textFields, string detailContains)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json", WithTextFields(textFields)));

        Assert.Empty(result.ByRootTable);
        Assert.Contains(detailContains, Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_text_field_twice_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json", WithTextFields(
            "\"textFields\": [ { \"table\": \"t\", \"field\": \"f\", \"text\": { \"table\": \"x\", \"column\": \"c\" } }, { \"table\": \"T\", \"field\": \"F\", \"text\": { \"table\": \"y\", \"column\": \"d\" } } ]")));

        Assert.Empty(result.ByRootTable);
        Assert.Contains("textFields[1]: ", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Text_field_lookup_ignores_case()
    {
        using var tmp = new TempDir();
        var category = Load(tmp, ("c.json", WithTextFields(TextFieldsJson))).ByRootTable["a_tables"];

        Assert.Equal("description", category.TextFieldOf("Building_Culture_Variants_Tables", "DESCRIPTION")?.Field);
        Assert.Null(category.TextFieldOf("building_culture_variants_tables", "other"));
        Assert.Empty(category.FieldsWithPrefix("other_tables", "building_description_texts_long_description_"));
    }

    [Fact]
    public void Certain_defaults_to_false_and_reads_true()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "explanations": [ { "table": "t", "field": "a", "textKey": "k1" }, { "table": "t", "field": "b", "textKey": "k2", "certain": true }, { "table": "t", "field": "c", "textKey": "k3", "certain": null } ] }"""));

        Assert.Empty(result.Problems);
        var explanations = result.ByRootTable["a_tables"].Explanations;
        Assert.False(explanations[0].Certain);
        Assert.True(explanations[1].Certain);
        Assert.False(explanations[2].Certain);
    }

    [Fact]
    public void Prefill_defaults_to_false_and_reads_true_and_null()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("c.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "candidates": { "field": "a" } }, { "table": "y", "candidates": { "field": "a", "prefill": true } }, { "table": "z", "candidates": { "field": "a", "prefill": null } } ] }"""));

        Assert.Empty(result.Problems);
        var sections = result.ByRootTable["a_tables"].Sections;
        Assert.Equal([false, true, false], sections.Select(s => s.Candidates!.Prefill).ToArray());
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"yes\"")]
    public void A_bad_prefill_is_a_problem(string value)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json",
            "{ \"schemaVersion\": 2, \"rootTable\": \"a_tables\", \"titleKey\": \"t\", \"sections\": [ { \"table\": \"x\", \"candidates\": { \"field\": \"a\", \"prefill\": " + value + " } } ] }"));

        Assert.Empty(result.ByRootTable);
        var problem = Assert.Single(result.Problems);
        Assert.StartsWith("sections[0]: ", problem.Detail, StringComparison.Ordinal);
        Assert.Contains("candidates.prefill must be true or false.", problem.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"candidates\": { }", "candidates.field")]
    [InlineData("\"candidates\": { \"field\": \"unit\", \"categoryField\": \"caste\", \"categoryKeyMarker\": \"_x_\" }", "categoryField")]
    [InlineData("\"candidates\": { \"field\": \"unit\", \"factionPath\": [ { \"table\": \"t\", \"join\": \"j\" } ] }", "take")]
    [InlineData("\"candidates\": { \"field\": \"unit\", \"factionPath\": [ {\"table\":\"a\",\"join\":\"j\",\"take\":\"t\"}, {\"table\":\"b\",\"join\":\"j\",\"take\":\"t\"}, {\"table\":\"c\",\"join\":\"j\",\"take\":\"t\"}, {\"table\":\"d\",\"join\":\"j\",\"take\":\"t\"} ] }", "3")]
    [InlineData("\"candidates\": { \"field\": \"unit\", \"nameText\": { \"table\": \"x\" } }", "nameText")]
    public void A_bad_candidates_block_is_a_problem(string candidates, string detailContains)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json",
            "{ \"schemaVersion\": 2, \"rootTable\": \"a_tables\", \"titleKey\": \"t\", \"sections\": [ { \"table\": \"x\", " + candidates + " } ] }"));

        Assert.Empty(result.ByRootTable);
        var problem = Assert.Single(result.Problems);
        Assert.StartsWith("sections[0]: ", problem.Detail, StringComparison.Ordinal);
        Assert.Contains(detailContains, problem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bad_explanation_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("bad.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "explanations": [ { "table": "t" } ] }"""));

        Assert.Empty(result.ByRootTable);
        Assert.Contains("explanations[0]", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_hidden_section_cannot_have_candidates()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("hidden.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "hidden": true, "candidates": { "field": "unit" } } ] }"""));

        Assert.Empty(result.ByRootTable);
        Assert.Contains("a hidden section cannot have candidates.", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_version_3_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("v3.json", """{ "schemaVersion": 3, "rootTable": "a_tables", "titleKey": "t" }"""));

        Assert.Empty(result.ByRootTable);
        Assert.Contains("schemaVersion is missing or not 1 to 2.", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_name_text_with_a_blank_via_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("via.json",
            """{ "schemaVersion": 2, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "candidates": { "field": "unit", "nameText": { "table": "a", "column": "b", "via": " " } } } ] }"""));

        Assert.Contains("via", Assert.Single(result.Problems).Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no_root.json", """{ "schemaVersion": 1, "titleKey": "t" }""")]
    [InlineData("sections_object.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": {} }""")]
    [InlineData("bad_mode.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "foo" } ] }""")]
    [InlineData("no_pattern.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "sentence" } ] }""")]
    [InlineData("open_brace.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "sentence", "pattern": "needs {tech" } ] }""")]
    [InlineData("adjacent.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "sentence", "pattern": "{a}{b}" } ] }""")]
    [InlineData("no_table.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "mode": "list" } ] }""")]
    [InlineData("hidden_text.json", """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "hidden": "yes" } ] }""")]
    [InlineData("array_root.json", "[]")]
    [InlineData("broken.json", "{")]
    public void Missing_fields_wrong_types_and_schema_versions_are_problems(string name, string content)
    {
        using var tmp = new TempDir();

        var result = Load(tmp, (name, content));

        Assert.Empty(result.ByRootTable);
        var problem = Assert.Single(result.Problems);
        Assert.Equal(name, problem.FileName);
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail));
    }

    [Fact]
    public void Adjacent_placeholders_are_rejected_with_a_detail()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("adjacent.json",
            """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "sentence", "pattern": "needs {a}{b}" } ] }"""));

        var problem = Assert.Single(result.Problems);
        Assert.Contains("two placeholders without text between them", problem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Placeholders_with_text_between_them_are_accepted()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("ok.json",
            """{ "schemaVersion": 1, "rootTable": "a_tables", "titleKey": "t", "sections": [ { "table": "x", "mode": "sentence", "pattern": "{a} to {b}" } ] }"""));

        Assert.Empty(result.Problems);
        Assert.Single(result.ByRootTable);
    }

    [Fact]
    public void A_second_file_for_the_same_root_table_is_a_problem()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("b.json", ValidFile.Replace("objects.category.building", "second")), ("a.json", ValidFile));

        Assert.Single(result.ByRootTable);
        Assert.Equal("objects.category.building", result.ByRootTable["building_levels_tables"].TitleKey);
        var problem = Assert.Single(result.Problems);
        Assert.Equal("b.json", problem.FileName);
    }

    [Fact]
    public void A_broken_file_does_not_hide_the_good_ones()
    {
        using var tmp = new TempDir();

        var result = Load(tmp, ("a.json", "{"), ("b.json", ValidFile));

        Assert.Single(result.ByRootTable);
        Assert.Equal("a.json", Assert.Single(result.Problems).FileName);
    }

    [Fact]
    public void A_missing_folder_gives_an_empty_result()
    {
        using var tmp = new TempDir();

        var result = CategoryDefinitions.LoadAll(tmp.File("nope"));

        Assert.Empty(result.ByRootTable);
        Assert.Empty(result.Problems);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_folder_gives_an_empty_result(string folder)
    {
        var result = CategoryDefinitions.LoadAll(folder);

        Assert.Empty(result.ByRootTable);
        Assert.Empty(result.Problems);
    }
}
