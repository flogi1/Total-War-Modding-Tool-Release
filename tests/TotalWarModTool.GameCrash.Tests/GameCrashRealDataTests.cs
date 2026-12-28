using System.Diagnostics;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Schema;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;
using Xunit.Abstractions;

namespace TotalWarModTool.GameCrash.Tests;

/// <summary>Resolves the crash report of this machine against the installed game. Only reads; prints what it found to the test output.</summary>
public class GameCrashRealDataTests
{
    private readonly ITestOutputHelper _output;

    public GameCrashRealDataTests(ITestOutputHelper output) => _output = output;

    [BadModsReportFact] public void The_report_of_this_machine_resolves_to_exactly_one_state()
    {
        var root = RepoRoot.Find();
        var profile = BadModsReportFactAttribute.LoadProfile(root);
        var reportPath = BadModsReportFactAttribute.ReportPath(profile)!;

        var read = BadModsReportFile.Read(reportPath);
        _output.WriteLine($"Report: {read.Status}{(read.Detail is null ? string.Empty : " (" + read.Detail + ")")}, written {read.Fingerprint?.LastWriteTimeUtc:u}");
        Assert.True(read.Status is ReportReadStatus.Ok or ReportReadStatus.NotAReport, $"Read status {read.Status}: {read.Detail}");
        if (read.Report is not { } report)
        {
            return;
        }

        _output.WriteLine($"Named: record {report.Record ?? "none"}, table {report.Table ?? "none"}, pack {report.PackFile ?? "none"}; {report.BadMods.Count} bad mods");

        var setup = Stopwatch.StartNew();
        var catalog = PackCatalog.Scan(profile, RealData.Wh3Dir!, RealData.Wh3Workshop, null, CancellationToken.None);
        LoadOrder BuildOrder(string? rootPackPath) =>
            LoadOrderResolver.Resolve(new LoadOrderRequest(profile, RealData.Wh3Dir!, catalog, null, null, rootPackPath));
        var order = BuildOrder(null);
        _output.WriteLine($"Load order setup: {setup.ElapsedMilliseconds} ms, {order.Sources.Count} sources ({order.Sources.Count(s => s.Kind == SourceKind.Mod)} mods), {order.Warnings.Count} warnings, no active project");

        setup.Restart();
        var schema = SchemaLoader.Load(Path.Combine(root, "schemas", "schema_wh3.ron")).Schema!;
        var versions = GameTableVersionsReader.Read(catalog.Packs, CancellationToken.None);
        Assert.NotNull(versions.Versions);
        var graph = ReferenceGraph.Build(schema, versions.Versions);
        var categories = CategoryDefinitions.LoadAll(Path.Combine(root, "profiles", profile.Id, "objects")).ByRootTable;
        _output.WriteLine($"Schema, table versions and categories: {setup.ElapsedMilliseconds} ms, {categories.Count} categories");

        LoadOrder? OrderWithPack(string packName) =>
            catalog.Packs.FirstOrDefault(p => string.Equals(p.Name, packName, StringComparison.OrdinalIgnoreCase)) is { } pack
                ? BuildOrder(pack.Path)
                : null;
        var request = new CrashResolveRequest(report, order, [], OrderWithPack, new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            categories.Values.SelectMany(c => c.RequiredFields).ToList(), categories.Keys.ToList());
        var tables = new TableStore(schema, graph);

        var watch = Stopwatch.StartNew();
        var result = CrashReportResolver.Resolve(request, tables, graph, CancellationToken.None);
        watch.Stop();

        Print(result, watch.ElapsedMilliseconds);
        Assert.Equal(result.State == CrashResolveState.RowFound, result.Rows.Count > 0);
    }

    private void Print(CrashResolveResult result, long milliseconds)
    {
        _output.WriteLine($"Resolve (cold table store): {milliseconds} ms");
        _output.WriteLine($"State: {result.State}, not found reason: {result.NotFoundReason}");
        _output.WriteLine($"Table: {result.Table ?? "none"}");
        _output.WriteLine($"Source: {(result.Source is null ? "none" : result.Source.Kind + " " + result.Source.Name)}, pack added: {result.PackAdded}");
        _output.WriteLine($"Source problems: {result.Problems.Count}");
        _output.WriteLine($"Rows: {result.Rows.Count}");
        foreach (var row in result.Rows)
        {
            var overriddenBy = row.OverriddenBy is null ? "none" : row.OverriddenBy.Kind + " " + row.OverriddenBy.Name;
            _output.WriteLine($"  row {Describe(row.RowId)}: overridden by {overriddenBy}, key uncertain: {row.KeyUncertain}");
            _output.WriteLine($"    findings: {row.Findings.Count}");
            foreach (var finding in row.Findings)
            {
                var target = finding.TargetTable is null ? string.Empty : $" -> {finding.TargetTable}.{finding.TargetColumn}";
                _output.WriteLine($"      {finding.Kind}: field {finding.Field ?? "(row)"}, value '{finding.Value}'{target}, certain: {finding.Certain}");
            }

            _output.WriteLine($"    jump targets: {row.ObjectTargets.Count}");
            foreach (var id in row.ObjectTargets)
            {
                _output.WriteLine($"      {Describe(id)}");
            }
        }
    }

    private static string Describe(ObjectId id) => $"{id.Table} [{string.Join(", ", id.KeyValues)}]";
}

/// <summary>A fact that is skipped without the game data (TWMT_WH3_DIR) or without a bad mods report on this machine.</summary>
public sealed class BadModsReportFactAttribute : FactAttribute
{
    public BadModsReportFactAttribute()
    {
        if (RealData.Wh3Dir is null)
        {
            Skip = "TWMT_WH3_DIR is not set or its data folder does not exist.";
        }
        else if (ReportPath(LoadProfile(RepoRoot.Find())) is not { } path || !File.Exists(path))
        {
            Skip = "The game has not written a bad mods report on this machine.";
        }
    }

    internal static GameProfile LoadProfile(string repoRoot) =>
        GameProfileLoader.LoadAll(Path.Combine(repoRoot, "profiles")).Profiles.Single(p => p.Id == "warhammer_3");

    internal static string? ReportPath(GameProfile profile) =>
        profile.CrashReport?.ReportPath(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
}
