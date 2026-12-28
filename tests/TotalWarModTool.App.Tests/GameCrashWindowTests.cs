using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using static TotalWarModTool.App.Tests.GameCrashFixture;

namespace TotalWarModTool.App.Tests;

public class GameCrashWindowTests
{
    // The fixture builds and installs a project: more than the default 10 seconds on a slow machine.
    private const int Timeout = 40;

    // Adds the styles of Controls.xaml (the test host has no Application, as in PlaysetsWindowTests), shows the window and lets it lay out.
    private static GameCrashWindow Show(GameCrashViewModel model, Setup setup)
    {
        var window = new GameCrashWindow(model, setup.Game.Settings) { ShowActivated = false };
        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        window.Show();
        Pump(window);
        return window;
    }

    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static T Find<T>(Window window, string name) where T : class => Assert.IsAssignableFrom<T>(window.FindName(name));

    // A named part of the template of the item at index of a plain ItemsControl; without a name the root of the template.
    private static T Part<T>(ItemsControl list, int index, string? name) where T : FrameworkElement
    {
        var container = Assert.IsType<ContentPresenter>(list.ItemContainerGenerator.ContainerFromIndex(index));
        return Assert.IsType<T>(name is null ? VisualTreeHelper.GetChild(container, 0) : container.ContentTemplate.FindName(name, container));
    }

    private static void AssertText(Window window, string name, string expected)
    {
        var block = Find<TextBlock>(window, name);
        Assert.Equal(expected, block.Text);
        Assert.True(block.IsVisible, name);
    }

    private static void AssertHidden(Window window, params string[] names)
    {
        foreach (var name in names)
        {
            Assert.False(Find<FrameworkElement>(window, name).IsVisible, name);
        }
    }

    // The case of the spec resolved: one row of upgrades_tables with one broken reference.
    private static async Task<(Setup Setup, GameCrashViewModel Model)> CreateRowFoundAsync()
    {
        var (setup, _) = await CreateProjectCaseAsync();
        await setup.Controller.ResolveAsync();
        return (setup, new GameCrashViewModel(setup.Controller, setup.Game.Texts));
    }

    [Fact]
    public void The_window_shows_report_findings_and_buttons() => Sta.RunAsync(async () =>
    {
        var (setup, model) = await CreateRowFoundAsync();
        using var owned = setup;
        var texts = setup.Game.Texts;

        var window = Show(model, setup);

        Assert.Equal(texts.GameCrashTitle, window.Title);
        AssertText(window, "HeaderText", model.Header);
        AssertText(window, "OrderText", model.OrderText);
        var refresh = Find<Button>(window, "RefreshButton");
        Assert.Equal(texts.GameCrashRefresh, refresh.Content);
        Assert.Same(model.RefreshCommand, refresh.Command);
        AssertText(window, "ReportedHeading", texts.GameCrashReported);
        AssertText(window, "ReportedPackLabel", texts.GameCrashReportedPack);
        AssertText(window, "ReportedPackText", model.ReportedPack);
        AssertText(window, "ReportedTableLabel", texts.GameCrashReportedTable);
        AssertText(window, "ReportedTableText", model.ReportedTable);
        AssertText(window, "ReportedRowLabel", texts.GameCrashReportedRow);
        AssertText(window, "ReportedRowText", model.ReportedRow);
        AssertHidden(window, "BadModsText", "StateText", "JumpText", "ProblemsHeading", "ProblemList");

        // The table has several key fields: the window and the row both say that the row is uncertain.
        var hint = Assert.Single(model.Hints);
        Assert.Equal(hint, Part<TextBlock>(Find<ItemsControl>(window, "HintList"), 0, null).Text);
        var rows = Find<ItemsControl>(window, "RowList");
        var row = Assert.Single(model.Rows);
        Assert.Equal(Assert.Single(row.Hints), Part<TextBlock>(Part<ItemsControl>(rows, 0, "RowHintList"), 0, null).Text);
        Assert.Equal(texts.GameCrashFindings, Part<TextBlock>(rows, 0, "FindingsHeading").Text);
        var findings = Part<ItemsControl>(rows, 0, "FindingList");
        var finding = Assert.Single(row.Findings);
        Assert.Equal(finding.Field, Part<TextBlock>(findings, 0, "FindingField").Text);
        Assert.Equal(finding.Sentence, Part<TextBlock>(findings, 0, "FindingSentence").Text);
        Assert.False(Part<TextBlock>(rows, 0, "UncheckedText").IsVisible);
        Assert.False(Part<TextBlock>(rows, 0, "NoFindingsText").IsVisible);

        var targets = Part<ItemsControl>(rows, 0, "TargetList");
        Assert.NotEmpty(row.Targets);
        var target = Part<Button>(targets, 0, "TargetButton");
        Assert.Same(row.Targets[0].Command, target.Command);
        Assert.Equal(row.Targets[0].Label, Assert.IsType<TextBlock>(target.Content).Text);
        var showInTable = Part<Button>(rows, 0, "ShowInTableButton");
        Assert.Equal(texts.FindingShowInTable, showInTable.Content);
        Assert.Same(row.ShowInTableCommand, showInTable.Command);

        var expander = Find<Expander>(window, "RawExpander");
        Assert.Equal(texts.GameCrashRawText, expander.Header);
        window.Close();
    }, Timeout);

    [Fact]
    public void Empty_parts_take_no_room() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        await setup.Controller.ResolveAsync();
        var model = new GameCrashViewModel(setup.Controller, setup.Game.Texts);

        var window = Show(model, setup);

        AssertText(window, "StateText", model.StateText);
        Assert.True(Find<Button>(window, "RefreshButton").IsVisible);
        AssertHidden(window, "HeaderText", "OrderText", "HintList", "ReportedBlock", "BadModsText", "RowList", "JumpText",
            "ProblemsHeading", "ProblemList", "RawExpander");

        // A report that names no row has a pack, but no table and no row: their labels go too.
        setup.WriteReport("unknown.pack", "a.pack");
        await setup.Controller.ResolveAsync();
        Pump(window);

        AssertText(window, "ReportedPackText", "unknown.pack");
        AssertText(window, "BadModsText", model.BadModsText);
        AssertHidden(window, "ReportedTableLabel", "ReportedTableText", "ReportedRowLabel", "ReportedRowText", "RowList");
        window.Close();
    }, Timeout);

    [Fact]
    public void The_raw_text_can_be_selected_but_not_edited() => Sta.RunAsync(async () =>
    {
        var (setup, model) = await CreateRowFoundAsync();
        using var owned = setup;
        var window = Show(model, setup);
        Find<Expander>(window, "RawExpander").IsExpanded = true;
        Pump(window);

        var box = Find<TextBox>(window, "RawBox");
        box.SelectAll();

        Assert.True(box.IsVisible);
        Assert.True(box.IsReadOnly);
        Assert.True(box.IsEnabled);
        Assert.Equal(model.RawText, box.Text);
        Assert.Equal(model.RawText, box.SelectedText);
        window.Close();
    }, Timeout);

    [Fact]
    public void The_placement_is_stored_on_close() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var window = Show(new GameCrashViewModel(setup.Controller, setup.Game.Texts), setup);

        window.Close();

        Assert.NotNull(setup.Game.Settings.GameCrashWindow);
        Assert.Null(setup.Game.Settings.MainWindow);
    }, Timeout);

    [Fact]
    public void Closing_detaches_the_view_model() => Sta.RunAsync(async () =>
    {
        var (setup, model) = await CreateRowFoundAsync();
        using var owned = setup;
        var window = Show(model, setup);
        var raised = 0;
        model.PropertyChanged += (_, _) => raised++;
        var header = model.Header;

        window.Close();
        setup.Controller.SetSnapshotForTest(setup.Controller.Snapshot! with { Read = null, Result = null });

        Assert.Equal(0, raised);
        Assert.Equal(header, model.Header);
    }, Timeout);
}
