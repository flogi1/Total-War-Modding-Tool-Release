using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.Objects.Tests;
using TotalWarModTool.Operations;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Workspace;
using static TotalWarModTool.ProjectCheck.Tests.CheckFixture;

namespace TotalWarModTool.ProjectCheck.Tests;

public sealed class ProjectCheckerTests : IDisposable
{
    private readonly CheckFixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class SyncProgress(Action<OperationProgress> report) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => report(value);
    }

    private TableSource Vanilla() => _fixture.Vanilla(("units_tables", [Unit("u1")]));

    private LaunchProjectInfo Project(string name, string table, params object?[][] rows)
    {
        var project = _fixture.Project(name);
        Write(project, table, rows);
        return project;
    }

    private ProjectCheckResult Check(LaunchProjectInfo project, params TableSource[] before) =>
        _fixture.Run(Pass([project], [.. before, Source(project)]));

    private static CheckedRow[] Rows(ProjectCheckResult result) => result.Projects.SelectMany(p => p.Rows).ToArray();

    private static CheckFinding SingleFinding(ProjectCheckResult result) => Assert.Single(Assert.Single(Rows(result)).Findings);

    // ---- rating ----

    [Fact]
    public void A_missing_reference_is_an_alert()
    {
        var project = Project("A", "allowed_tables", Allowed(7, unit: "u_gone"));

        var result = Check(project, Vanilla());

        var finding = SingleFinding(result);
        Assert.Equal(new RowFinding(RowFindingKind.ReferenceNotFound, "unit", "u_gone", "units_tables", "unit", true), finding.Finding);
        Assert.Equal(CheckLevel.Alert, finding.Level);
        var row = Assert.Single(Rows(result));
        Assert.Equal("allowed_tables", row.Table);
        Assert.Equal(["7"], row.KeyValues);
        Assert.Equal(Source(project), row.Row.Provenance.Source);
        Assert.Same(project, Assert.Single(result.Projects).Project);
        Assert.Empty(result.Problems);
        Assert.Empty(result.UncertainBecause);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_missing_reference_behind_an_unreadable_pack_is_a_hint(bool fileMissing)
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone", alt: "u_gone2"));
        var path = _fixture.File("bad.pack");
        if (!fileMissing)
        {
            File.WriteAllBytes(path, [1, 2, 3]);
        }

        var bad = TestSources.Mod(path);

        var result = Check(project, Vanilla(), bad);

        Assert.All(Assert.Single(Rows(result)).Findings, f => Assert.Equal(CheckLevel.Hint, f.Level));
        Assert.Equal(2, Assert.Single(Rows(result)).Findings.Count);
        var problem = Assert.Single(result.UncertainBecause);
        Assert.Equal(bad, problem.Source);
        Assert.Equal("", problem.EntryPath);
        Assert.Equal([problem], result.Problems);
    }

    [Fact]
    public void An_undecodable_table_makes_only_references_into_it_uncertain()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var vanilla = Vanilla();
        TableSource Broken(string name, string table)
        {
            var builder = new PackBuilder();
            builder.AddEntry($"db/{table}/{name}", [1, 2, 3]);
            return TestSources.Mod(builder.WriteTo(_fixture.File(name + ".pack")));
        }

        var other = Check(project, vanilla, Broken("other", "plain_tables"));
        var target = Check(project, vanilla, Broken("target", "units_tables"));

        Assert.Equal(CheckLevel.Alert, SingleFinding(other).Level);
        Assert.Empty(other.UncertainBecause);
        Assert.Equal(CheckLevel.Hint, SingleFinding(target).Level);
        Assert.Equal("db/units_tables/target", Assert.Single(target.UncertainBecause).EntryPath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_empty_required_field_is_an_alert(bool certain)
    {
        var project = Project("A", "allowed_tables", Allowed(1));

        var result = _fixture.Run(new CheckPlan([Pass([project], Vanilla(), Source(project))], []),
            required: [new RequiredField("allowed_tables", "unit", certain)]);

        var finding = SingleFinding(result);
        Assert.Equal(RowFindingKind.RequiredValueEmpty, finding.Finding.Kind);
        Assert.Equal(certain, finding.Finding.Certain);
        Assert.Equal(CheckLevel.Alert, finding.Level);
        Assert.Empty(result.UncertainBecause);
    }

    [Fact]
    public void A_duplicate_key_and_an_older_version_are_hints()
    {
        var project = Project("A", "allowed_tables", Allowed(1), Allowed(1));
        Write(project, "units_tables", [["u_old_layout"]], version: 1);

        var result = Check(project, Vanilla());

        var findings = Rows(result).SelectMany(r => r.Findings).ToArray();
        Assert.Equal([RowFindingKind.DuplicateKey, RowFindingKind.DuplicateKey, RowFindingKind.OlderTableVersion],
            findings.Select(f => f.Finding.Kind));
        Assert.All(findings, f => Assert.Equal(CheckLevel.Hint, f.Level));
    }

    [Fact]
    public void Unchecked_references_are_only_counted()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u1", note: "n", ghost: "g"));

        var result = Check(project, Vanilla());

        var checkedProject = Assert.Single(result.Projects);
        Assert.Equal(2, checkedProject.UncheckedReferences);
        Assert.Equal(1, checkedProject.RowCount);
        Assert.Empty(checkedProject.Rows);
    }

    // ---- vanilla pairs ----

    [Theory]
    [InlineData(2)]
    [InlineData(1)]
    public void A_value_that_is_missing_in_vanilla_too_is_no_finding(int projectKey)
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var project = Project("A", "allowed_tables", Allowed(projectKey, unit: "u_old"));

        var result = Check(project, vanilla);

        Assert.Equal(1, Assert.Single(result.Projects).RowCount);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void The_same_value_in_another_field_stays_an_alert()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var project = Project("A", "allowed_tables", Allowed(2, alt: "u_old"));

        var finding = SingleFinding(Check(project, vanilla));

        Assert.Equal("alt", finding.Finding.Field);
        Assert.Equal(CheckLevel.Alert, finding.Level);
    }

    private TableSource ModReplacingVanillaUnits(params object?[][] rows) => TestSources.Mod(
        TestSources.WritePackEntries(_fixture.File("replace.pack"), CheckFixture.Schema, ("vanilla", "units_tables", 2, rows)));

    [Fact]
    public void A_value_vanilla_resolves_is_an_alert_when_a_mod_removes_the_target()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1"), Unit("u_x")]), ("allowed_tables", [Allowed(1, unit: "u_x")]));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_x"));

        var finding = SingleFinding(Check(project, vanilla, ModReplacingVanillaUnits(Unit("u1"))));

        Assert.Equal(CheckLevel.Alert, finding.Level);
    }

    [Fact]
    public void A_value_missing_in_vanilla_is_acquitted_when_a_mod_replaces_the_target_file()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_old"));

        var result = Check(project, vanilla, ModReplacingVanillaUnits(Unit("u_new")));

        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_target_table_that_is_empty_in_vanilla_acquits_the_vanilla_value()
    {
        var vanilla = _fixture.Vanilla(("allowed_tables", [Allowed(1, unit: "u_old")]));
        var mod = _fixture.Mod("filler", ("units_tables", [Unit("u1")]));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_old"));

        var result = Check(project, vanilla, mod);

        Assert.Equal(1, Assert.Single(result.Projects).RowCount);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_vanilla_pair_is_acquitted_although_a_pack_cannot_be_read()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_old"));
        var bad = TestSources.Mod(_fixture.File("gone.pack"));

        var result = Check(project, vanilla, bad);

        Assert.Empty(Rows(result));
        Assert.Empty(result.UncertainBecause);
        Assert.Equal(bad, Assert.Single(result.Problems).Source);
    }

    [Fact]
    public void An_acquitted_finding_does_not_make_the_check_incomplete()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_old"));
        var builder = new PackBuilder();
        builder.AddEntry("db/units_tables/broken", [1, 2, 3]);
        var broken = TestSources.Mod(builder.WriteTo(_fixture.File("broken.pack")));

        var result = _fixture.Run(new CheckPlan([Pass([project], vanilla, broken, Source(project))], []),
            required: [new RequiredField("allowed_tables", "alt", true)]);

        Assert.Equal(RowFindingKind.RequiredValueEmpty, SingleFinding(result).Finding.Kind);
        Assert.Empty(result.UncertainBecause);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void A_vanilla_target_that_is_not_read_completely_acquits_nothing()
    {
        var vanilla = _fixture.Vanilla(("units_tables", [Unit("u1")]), ("allowed_tables", [Allowed(1, unit: "u_old")]));
        var builder = new PackBuilder();
        builder.AddEntry("db/units_tables/broken", [1, 2, 3]);
        var broken = TestSources.Vanilla(builder.WriteTo(_fixture.File("broken.pack")));
        var project = Project("A", "allowed_tables", Allowed(2, unit: "u_old"));

        var finding = SingleFinding(Check(project, vanilla, broken));

        Assert.Equal(CheckLevel.Hint, finding.Level);
    }

    // ---- passes and rows ----

    [Fact]
    public void A_project_is_matched_to_its_source_ignoring_case_and_a_trailing_separator()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var source = new TableSource(SourceKind.Project, "A", project.Folder.ToUpperInvariant() + Path.DirectorySeparatorChar);

        var result = _fixture.Run(Pass([project], Vanilla(), source));

        Assert.Equal(1, Assert.Single(result.Projects).RowCount);
        Assert.Single(Rows(result));
    }

    [Fact]
    public void A_row_of_another_project_of_the_pass_satisfies_a_reference()
    {
        var a = Project("A", "allowed_tables", Allowed(1, unit: "u_b"));
        var b = Project("B", "units_tables", Unit("u_b"));

        var result = _fixture.Run(Pass([a, b], Vanilla(), Source(a), Source(b)));

        Assert.Equal([a, b], result.Projects.Select(p => p.Project));
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_row_that_only_the_active_project_outside_the_playset_has_does_not()
    {
        var a = Project("A", "allowed_tables", Allowed(1, unit: "u_c"));
        var c = Project("C", "units_tables", Unit("u_c"));
        var vanilla = Vanilla();

        var result = _fixture.Run(Pass([a], vanilla, Source(a)), Pass([c], vanilla, Source(a), Source(c)));

        Assert.Equal([a, c], result.Projects.Select(p => p.Project));
        Assert.Equal("u_c", Assert.Single(Assert.Single(result.Projects[0].Rows).Findings).Finding.Value);
        Assert.Empty(result.Projects[1].Rows);
        Assert.Equal(1, result.Projects[1].RowCount);
    }

    [Fact]
    public void A_row_a_later_source_overrides_is_not_checked()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var mod = _fixture.Mod("later", ("allowed_tables", [Allowed(1, unit: "u1")]));

        var result = _fixture.Run(Pass([project], Vanilla(), Source(project), mod));

        Assert.Equal(0, Assert.Single(result.Projects).RowCount);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_file_another_project_replaces_is_not_checked()
    {
        var a = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var b = Project("B", "allowed_tables", Allowed(2, unit: "u1"));

        var result = _fixture.Run(Pass([a, b], Vanilla(), Source(a), Source(b)));

        Assert.Equal([0, 1], result.Projects.Select(p => p.RowCount));
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_table_folder_in_another_spelling_is_checked_under_the_name_of_the_schema()
    {
        var project = _fixture.Project("A");
        Write(project, "Units_Tables", [["u_old_layout"]], version: 1);

        var result = Check(project, Vanilla());

        var row = Assert.Single(Rows(result));
        Assert.Equal("units_tables", row.Table);
        Assert.Equal("units_tables", Assert.Single(row.Findings).Identity.Table, StringComparer.Ordinal);
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void A_table_folder_without_the_suffix_is_a_problem_and_not_skipped()
    {
        var project = _fixture.Project("A");
        WriteText(project, "units", "a.tsv", "anything");

        var result = Check(project, Vanilla());

        var problem = Assert.Single(result.Problems);
        Assert.Equal(SourceProblemKind.NotInSchema, problem.Kind);
        Assert.Equal(Path.Combine("pack", "db", "units", "a.tsv"), problem.EntryPath);
        Assert.Equal(0, Assert.Single(result.Projects).RowCount);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_broken_tsv_is_a_problem_and_the_others_are_checked()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        WriteText(project, "allowed_tables", "b.tsv", "not a table");
        Write(project, "plain_tables", [["u_gone"]]);

        var result = Check(project, Vanilla());

        var problem = Assert.Single(result.Problems);
        Assert.Equal(SourceProblemKind.TsvInvalid, problem.Kind);
        Assert.Equal(Path.Combine("pack", "db", "allowed_tables", "b.tsv"), problem.EntryPath);
        Assert.Equal(["allowed_tables", "plain_tables"], Rows(result).Select(r => r.Table));
    }

    [Fact]
    public void A_table_outside_the_schema_is_a_problem()
    {
        var project = _fixture.Project("A");
        WriteText(project, "nope_tables", "a.tsv", "anything");

        var result = Check(project, Vanilla());

        Assert.Equal(SourceProblemKind.NotInSchema, Assert.Single(result.Problems).Kind);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_reference_to_a_row_that_a_binary_file_could_hold_is_a_hint()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_binary"));
        WriteText(project, "units_tables", "data__", "binary");

        var result = Check(project, Vanilla());

        Assert.Equal(CheckLevel.Hint, SingleFinding(result).Level);
        var problem = Assert.Single(result.UncertainBecause);
        Assert.Equal(Path.Combine("pack", "db", "units_tables", "data__"), problem.EntryPath);
        Assert.Equal([problem], result.Problems);
    }

    [Fact]
    public void A_project_with_only_a_binary_table_names_the_file()
    {
        var project = _fixture.Project("A");
        WriteText(project, "allowed_tables", "data__", "binary");

        var result = Check(project, Vanilla());

        var problem = Assert.Single(result.Problems);
        Assert.Equal(Path.Combine("pack", "db", "allowed_tables", "data__"), problem.EntryPath);
        Assert.Equal(SourceProblemKind.DecodeFailed, problem.Kind);
        Assert.Equal(0, Assert.Single(result.Projects).RowCount);
        Assert.Empty(Rows(result));
    }

    [Fact]
    public void A_project_whose_folder_is_gone_is_a_problem()
    {
        var project = _fixture.Project("A");

        var result = Check(project, Vanilla());

        var problem = Assert.Single(result.Problems);
        Assert.Equal(Source(project), problem.Source);
        Assert.Equal("", problem.EntryPath);
        Assert.Equal(SourceProblemKind.Unreadable, problem.Kind);
        Assert.Equal(0, Assert.Single(result.Projects).RowCount);
    }

    [Fact]
    public void A_row_of_a_table_without_key_is_told_apart_by_the_row_itself()
    {
        var project = Project("A", "plain_tables", ["u_x"], ["u_y"]);

        var rows = Rows(Check(project, Vanilla()));

        Assert.All(rows, r => Assert.Empty(r.KeyValues));
        Assert.Equal(["u_x", "u_y"], rows.Select(r => (string)r.Row.Cells[0]!));
    }

    [Fact]
    public void A_project_of_a_pass_without_a_source_is_refused()
    {
        var a = Project("A", "allowed_tables", Allowed(1));
        var b = Project("B", "allowed_tables", Allowed(2));

        var exception = Assert.Throws<ArgumentException>(() => _fixture.Run(Pass([a, b], Vanilla(), Source(a))));

        Assert.Contains("B", exception.Message);
    }

    [Fact]
    public void Two_projects_with_the_same_folder_stay_merged()
    {
        var a = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var twin = _fixture.Project("A");

        var result = _fixture.Run(Pass([a, twin], Vanilla(), Source(a), Source(twin)));

        Assert.Same(a, Assert.Single(result.Projects).Project);
    }

    [Fact]
    public void A_table_folder_in_two_spellings_counts_each_row_once()
    {
        var a = _fixture.Project("A");
        Write(a, "units_tables", [Unit("u_a")], file: "a");
        var b = _fixture.Project("B");
        Write(b, "Units_Tables", [Unit("u_b")], file: "b");

        var result = _fixture.Run(Pass([a, b], Vanilla(), Source(a), Source(b)));

        Assert.Equal([1, 1], result.Projects.Select(p => p.RowCount));
        Assert.Empty(result.Problems);
    }

    [Fact]
    public void The_projects_come_in_the_order_of_the_sources()
    {
        var a = Project("A", "units_tables", Unit("u_a"));
        var b = Project("B", "plain_tables", ["u1"]);

        var result = _fixture.Run(Pass([a, b], Vanilla(), Source(b), Source(a)));

        Assert.Equal([b, a], result.Projects.Select(p => p.Project));
    }

    [Fact]
    public void Rows_come_by_table_then_as_read()
    {
        var project = Project("A", "plain_tables", ["u_p"]);
        Write(project, "allowed_tables", [Allowed(2, unit: "u_x"), Allowed(1, unit: "u_y")]);

        var result = Check(project, Vanilla());

        Assert.Equal(["u_x", "u_y", "u_p"], Rows(result).Select(r => Assert.Single(r.Findings).Finding.Value));
        Assert.Equal(3, Assert.Single(result.Projects).RowCount);
    }

    [Theory]
    [InlineData(true, "allowed_tables", "3")]
    [InlineData(false, "units_tables", "u1")]
    public void A_row_has_at_most_one_object_target(bool hasCategory, string table, string key)
    {
        var project = Project("A", "allowed_tables", Allowed(3, unit: "u1", alt: "u_gone"));

        var result = _fixture.Run(new CheckPlan([Pass([project], Vanilla(), Source(project))], []),
            categories: hasCategory ? ["allowed_tables"] : []);

        var target = Assert.Single(Assert.Single(Rows(result)).ObjectTargets);
        Assert.Equal(new ObjectId(table, [key]), target);
    }

    [Fact]
    public void A_cached_table_of_a_renamed_project_is_still_checked()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_gone"));
        var vanilla = Vanilla();
        Check(project, vanilla);

        var result = Check(project with { Name = "Renamed" }, vanilla);

        Assert.Equal(1, Assert.Single(result.Projects).RowCount);
        Assert.Single(Rows(result));
    }

    // ---- identity ----

    [Fact]
    public void The_identity_names_table_key_field_value_and_kind()
    {
        var project = Project("A", "allowed_tables", Allowed(7, unit: "u_gone"));

        var identity = SingleFinding(Check(project, Vanilla())).Identity;

        Assert.Equal(new FindingIdentity("allowed_tables", ["7"], null, "unit", "u_gone", RowFindingKind.ReferenceNotFound), identity);
        Assert.Null(identity.EntryPath);
    }

    [Fact]
    public void A_table_without_key_is_identified_by_its_file()
    {
        var project = Project("A", "plain_tables", ["u_gone"]);

        var result = Check(project, Vanilla());

        var identity = SingleFinding(result).Identity;
        Assert.Empty(identity.KeyValues);
        Assert.Equal(Path.Combine("pack", "db", "plain_tables", "a.tsv"), identity.EntryPath);
        Assert.Empty(Assert.Single(Rows(result)).KeyValues);
    }

    [Theory]
    [InlineData("T_TABLES", "k", "pack\\a.tsv", "field", "v", true)]
    [InlineData("t_tables", "k", "pack\\a.tsv", "FIELD", "v", true)]
    [InlineData("t_tables", "k", "PACK\\A.tsv", "field", "v", true)]
    [InlineData("t_tables", "K", "pack\\a.tsv", "field", "v", false)]
    [InlineData("t_tables", "k", "pack\\a.tsv", "field", "V", false)]
    public void Identities_compare_names_ignoring_case_and_values_exactly(string table, string key, string path, string field, string value,
        bool equal)
    {
        var one = new FindingIdentity("t_tables", ["k"], "pack\\a.tsv", "field", "v", RowFindingKind.ReferenceNotFound);
        var other = new FindingIdentity(table, [key], path, field, value, RowFindingKind.ReferenceNotFound);

        Assert.Equal(equal, one.Equals(other));
        if (equal)
        {
            Assert.Equal(one.GetHashCode(), other.GetHashCode());
        }
    }

    [Fact]
    public void Identities_compare_key_values_not_lists_and_tell_kinds_apart()
    {
        var one = new FindingIdentity("t_tables", ["a", "b"], null, null, "", RowFindingKind.DuplicateKey);
        var same = new FindingIdentity("t_tables", new List<string> { "a", "b" }, null, null, "", RowFindingKind.DuplicateKey);

        Assert.Equal(one, same);
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(one, one with { KeyValues = ["a"] });
        Assert.NotEqual(one, one with { Kind = RowFindingKind.OlderTableVersion });
        Assert.NotEqual(one, one with { EntryPath = "pack\\a.tsv" });
        Assert.NotEqual(one, one with { Field = "unit" });
    }

    [Fact]
    public void OpenAlerts_counts_alerts_that_are_not_ignored()
    {
        var project = Project("A", "allowed_tables", Allowed(1, unit: "u_x"), Allowed(2, unit: "u_y"));
        Write(project, "units_tables", [["u_old_layout"]], version: 1);

        var result = Check(project, Vanilla());

        var checkedProject = Assert.Single(result.Projects);
        Assert.Equal(3, checkedProject.Rows.Count);
        Assert.Equal(2, checkedProject.OpenAlerts(_ => false));
        Assert.Equal(1, checkedProject.OpenAlerts(identity => identity.Value == "u_x"));
    }

    // ---- the run ----

    [Fact]
    public void Progress_counts_the_tables_of_all_passes()
    {
        var a = Project("A", "plain_tables", ["u1"]);
        Write(a, "allowed_tables", [Allowed(1, unit: "u1")]);
        var c = Project("C", "units_tables", Unit("u_c"));
        var vanilla = Vanilla();
        var reports = new List<OperationProgress>();

        _fixture.Run(new CheckPlan([Pass([a], vanilla, Source(a)), Pass([c], vanilla, Source(a), Source(c))], []),
            progress: new SyncProgress(reports.Add));

        Assert.Equal(
            [new OperationProgress(1, 3, "allowed_tables"), new OperationProgress(2, 3, "plain_tables"), new OperationProgress(3, 3, "units_tables")],
            reports);
    }

    [Fact]
    public void Cancellation_is_passed_through()
    {
        var a = Project("A", "allowed_tables", Allowed(1, unit: "u1"));
        using var cancellation = new CancellationTokenSource();
        var plan = new CheckPlan([Pass([a], Vanilla(), Source(a))], []);

        Assert.ThrowsAny<OperationCanceledException>(() => _fixture.Run(plan,
            progress: new SyncProgress(_ => cancellation.Cancel()), cancellationToken: cancellation.Token));
    }

    [Fact]
    public void A_plan_without_passes_gives_an_empty_result()
    {
        var missing = new ResolvedEntry(PlaysetEntry.Pack("gone.pack", null), "gone.pack", null, null, LaunchEntryProblem.PackMissing);

        var result = _fixture.Run(new CheckPlan([], [missing]));

        Assert.Empty(result.Projects);
        Assert.Empty(result.Problems);
        Assert.Empty(result.UncertainBecause);
        Assert.Equal([missing], result.MissingEntries);
    }
}
