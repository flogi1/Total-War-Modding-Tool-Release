using TotalWarModTool.Catalog;
using TotalWarModTool.GameProfiles;
using TotalWarModTool.Objects;
using TotalWarModTool.Tables;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class EditorAssistTests
{
    private sealed record Setup(TestGame Game, WorkspaceController Workspace, ObjectsController Controller, LoadOrder Order) : IDisposable
    {
        public FakeAppLog Log => Game.Log;

        public void Dispose() => Game.Dispose();
    }

    // A loaded game with a vanilla pack (x_tables k1, k2; y_tables with two rows on k1) and an object controller; the stores are made on demand.
    private static async Task<Setup> CreateAsync()
    {
        var game = new TestGame(withSchema: false);
        ObjectsTestSchema.WriteSchema(game);
        var vanilla = ObjectsTestSchema.WriteVanillaPack(game, "data.pack", ObjectsTestSchema.XRows, ObjectsTestSchema.YRows);
        File.WriteAllText(Path.Combine(game.InstallPath, LoadOrderResolver.UsedModsFileName), string.Empty);
        ObjectsTestSchema.WriteLocPack(game);
        var workspace = game.NewController(profile: ObjectsTestSchema.Profile);
        await workspace.LoadAsync();
        var main = game.NewMain(workspace, withDocuments: true);
        var controller = new ObjectsController(workspace, main.Projects, main.Documents, main.Main.Tabs, game.Runner, game.Paths, game.Log, game.Texts,
            key => key, main.Main.OpenEntryAsync, main.Main.OpenProjectFileAsync);
        var order = new LoadOrder([new TableSource(SourceKind.Vanilla, "data.pack", vanilla)], null, []);
        return new Setup(game, workspace, controller, order);
    }

    private static EditorAssist NewAssist(Setup setup) => new(setup.Controller.EnsureStores()!, setup.Log);

    [Fact] public async Task Suggestions_come_from_the_reference_table()
    {
        using var setup = await CreateAsync();

        // y_tables.x points at x_tables.key.
        var suggestions = await NewAssist(setup).SuggestionsAsync("y_tables", 0, setup.Order, CancellationToken.None);

        Assert.Equal(SuggestionKind.Reference, suggestions.Kind);
        Assert.Equal(["k1", "k2"], suggestions.Items.Select(item => item.Text));
        Assert.Empty(setup.Log.Errors);
    }

    [Fact] public async Task A_candidate_rule_names_the_suggestions_like_the_catalog()
    {
        using var setup = await CreateAsync();
        var loc = ObjectsTestSchema.WriteLocPack(setup.Game, new LocRow("x_label_k1", "First by label", false));
        var order = setup.Order with { LocPack = new TableSource(SourceKind.Vanilla, ObjectsTestSchema.LocPackName, loc) };
        var names = new CandidateRule("x", new TextRef("x_tables", "label"), null, null, null, []);
        var assist = NewAssist(setup);

        var named = await assist.SuggestionsAsync("y_tables", 0, order, CancellationToken.None, names);
        var plain = await assist.SuggestionsAsync("y_tables", 0, order, CancellationToken.None);

        Assert.Equal(["First by label", null], named.Items.Select(item => item.Detail));
        Assert.Equal([null, null], plain.Items.Select(item => item.Detail));
    }

    [Fact] public async Task A_field_and_a_value_are_described_from_the_tables()
    {
        using var setup = await CreateAsync();
        var assist = NewAssist(setup);

        var field = await assist.DescribeFieldAsync("y_tables", 0, null, setup.Order, CancellationToken.None);
        var value = await assist.DescribeValueAsync("y_tables", 0, "k2", setup.Order, CancellationToken.None);

        Assert.Equal(("x", "x_tables", "key"), (field!.Name, field.ReferenceTable, field.ReferenceColumn));
        Assert.Equal(("x_tables", "k2", SourceKind.Vanilla, "data.pack"), (value!.Table, value.Key, value.Source, value.PackName));
    }

    // The stores report a pack they cannot read as a problem instead of throwing, so no broken pack reaches the catch. A load order without its
    // source list does: the table store fails on it, which is the failure the assist has to log and survive.
    [Fact] public async Task A_failing_store_is_logged_and_gives_no_suggestions()
    {
        using var setup = await CreateAsync();
        var assist = NewAssist(setup);
        var broken = new LoadOrder(null!, null, []);

        var suggestions = await assist.SuggestionsAsync("y_tables", 0, broken, CancellationToken.None);
        var field = await assist.DescribeFieldAsync("y_tables", 0, null, broken, CancellationToken.None);
        var value = await assist.DescribeValueAsync("y_tables", 0, "SECRET_VALUE", broken, CancellationToken.None);

        Assert.Equal(SuggestionKind.None, suggestions.Kind);
        Assert.Empty(suggestions.Items);
        Assert.Equal(("x", "x_tables"), (field!.Name, field.ReferenceTable));
        Assert.Null(value);
        Assert.Equal(2, setup.Log.Errors.Count);
        Assert.All(setup.Log.Errors, message =>
        {
            Assert.Contains("y_tables", message);
            Assert.EndsWith("Exception", message);
            Assert.DoesNotContain("SECRET_VALUE", message);
        });
    }

    [Fact] public async Task Cancellation_is_passed_through()
    {
        using var setup = await CreateAsync();
        var assist = NewAssist(setup);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => assist.SuggestionsAsync("y_tables", 0, setup.Order, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => assist.DescribeFieldAsync("y_tables", 0, null, setup.Order, cts.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => assist.DescribeValueAsync("y_tables", 0, "k1", setup.Order, cts.Token));
        Assert.Empty(setup.Log.Errors);
    }

    [Fact] public async Task Assist_is_rebuilt_when_the_stores_change()
    {
        using var setup = await CreateAsync();
        Assert.Null(setup.Controller.Assist());

        var stores = setup.Controller.EnsureStores();
        var assist = setup.Controller.Assist();
        Assert.NotNull(assist);
        Assert.Same(stores, assist.Stores);
        Assert.Same(assist, setup.Controller.Assist());

        // Another table in the game's packs is another content: the stores are dropped, and with them the assist.
        ObjectsTestSchema.WriteZPack(setup.Game, "extra.pack", [["z1"]]);
        await setup.Workspace.RefreshAsync();
        Assert.Null(setup.Controller.Stores);
        Assert.Null(setup.Controller.Assist());

        var newStores = setup.Controller.EnsureStores();
        var newAssist = setup.Controller.Assist();
        Assert.NotSame(stores, newStores);
        Assert.NotSame(assist, newAssist);
        Assert.Same(newStores, newAssist!.Stores);
    }
}
