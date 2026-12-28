using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using TotalWarModTool.Launch;
using TotalWarModTool.Objects;
using TotalWarModTool.ProjectCheck;
using static TotalWarModTool.App.Tests.ProjectCheckFixture;

namespace TotalWarModTool.App.Tests;

public class ProjectCheckWindowTests
{
    private const int Timeout = 40;

    private static readonly Brush Plain = NewBrush(Colors.Black);
    private static readonly Brush Muted = NewBrush(Colors.Gray);
    private static readonly Brush Warning = NewBrush(Colors.Orange);
    private static readonly Brush Uncertain = NewBrush(Colors.Purple);

    // Frozen: every test has its own thread.
    private static SolidColorBrush NewBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    // Adds the styles of Controls.xaml and the theme colours (the test host has no Application), shows the window and lets it lay out.
    private static ProjectCheckWindow Show(ProjectCheckViewModel model, Setup setup, double? width = null)
    {
        var window = new ProjectCheckWindow(model, setup.Game.Settings) { ShowActivated = false };
        if (width is { } value)
        {
            window.Width = value;
        }

        window.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(
            File.ReadAllText(Path.Combine(RepoRoot.Find(), "src", "TotalWarModTool.App", "Themes", "Controls.xaml"))));
        window.Resources["Theme.Text"] = Plain;
        window.Resources["Theme.TextMuted"] = Muted;
        window.Resources["Theme.Warning"] = Warning;
        window.Resources["Theme.CatalogUncertain"] = Uncertain;
        window.Show();
        Pump(window);
        return window;
    }

    private static void Pump(Window window)
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    private static ProjectCheckViewModel NewViewModel(Setup setup) => new(setup.Controller, setup.Projects, setup.Texts);

    private static T Find<T>(Window window, string name) where T : class => Assert.IsAssignableFrom<T>(window.FindName(name));

    private static ItemsControl ListOf(Window window) => Find<ItemsControl>(window, "ItemList");

    private static ScrollViewer ScrollerOf(Window window)
    {
        var list = ListOf(window);
        return Assert.IsType<ScrollViewer>(list.Template.FindName("Scroller", list));
    }

    private static VirtualizingStackPanel PanelOf(Window window) => Descendants<VirtualizingStackPanel>(ListOf(window)).First();

    // By index: equal notes are equal items.
    private static ContentPresenter Container(ItemsControl list, int index) =>
        Assert.IsType<ContentPresenter>(list.ItemContainerGenerator.ContainerFromIndex(index));

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var deeper in Descendants<T>(child))
            {
                yield return deeper;
            }
        }
    }

    // The part of the item at this index with this name.
    private static T Part<T>(ItemsControl list, int index, string name) where T : FrameworkElement =>
        Assert.Single(Descendants<T>(Container(list, index)), part => part.Name == name);

    // A part of a finding of the row at this index.
    private static T FindingPart<T>(Window window, int index, int finding, string name) where T : FrameworkElement =>
        Part<T>(Part<ItemsControl>(ListOf(window), index, "FindingList"), finding, name);

    // The button that ignores a finding: beside the jumps when the row has only this finding, otherwise at the finding.
    private static T IgnorePart<T>(Window window, int index, int finding, string name) where T : FrameworkElement
    {
        var row = Assert.IsType<ProjectCheckRowItem>(ListOf(window).Items[index]);
        return row.Findings.Count == 1 ? Part<T>(ListOf(window), index, name) : FindingPart<T>(window, index, finding, name);
    }

    private static string TextOf(TextBlock block) => new TextRange(block.ContentStart, block.ContentEnd).Text;

    private static void AssertText(Window window, string name, string expected, Brush color)
    {
        var block = Find<TextBlock>(window, name);
        Assert.Equal(expected, block.Text);
        Assert.True(block.IsVisible, name);
        Assert.Same(color, block.Foreground);
    }

    private static void AssertHidden(Window window, params string[] names)
    {
        foreach (var name in names)
        {
            Assert.False(Find<FrameworkElement>(window, name).IsVisible, name);
        }
    }

    // Hidden would keep the room.
    private static void AssertCollapsed(FrameworkElement part)
    {
        Assert.False(part.IsVisible, part.Name);
        Assert.True(part.Visibility == Visibility.Collapsed, $"{part.Name}: {part.Visibility}");
    }

    private static void AssertLocked(Button button, string reason)
    {
        Assert.True(button.IsVisible);
        Assert.False(button.IsEnabled);
        Assert.Equal(reason, button.ToolTip);
        Assert.True(ToolTipService.GetShowOnDisabled(button));
    }

    private static void Click(Window window, Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        Pump(window);
    }

    // Sizes above the view are estimated until they were laid out, so one step may not get there.
    private static void ScrollTo(Window window, int index, double top)
    {
        var scroller = ScrollerOf(window);
        PanelOf(window).BringIndexIntoViewPublic(index);
        Pump(window);
        for (var step = 0; step < 10 && Math.Abs(TopOf(window, index) - top) > 1; step++)
        {
            scroller.ScrollToVerticalOffset(scroller.VerticalOffset + TopOf(window, index) - top);
            Pump(window);
        }

        Assert.InRange(TopOf(window, index), top - 1, top + 1);
    }

    // Where the item stands in the visible part of the list.
    private static double TopOf(Window window, int index) =>
        Container(ListOf(window), index).TransformToAncestor(ScrollerOf(window)).Transform(default).Y;

    private static CheckFinding Finding(string key, string field, CheckLevel level, string value = "missing") => new(
        new RowFinding(RowFindingKind.ReferenceNotFound, field, value, "levels_tables", "level_name", level == CheckLevel.Alert), level,
        new FindingIdentity("upgrades_tables", [key], null, field, value, RowFindingKind.ReferenceNotFound));

    private static CheckFinding Alert(string key, string field = "to", string value = "missing") => Finding(key, field, CheckLevel.Alert, value);

    private static CheckFinding Hint(string key) => Finding(key, "to", CheckLevel.Hint);

    private static CheckedRow Row(string key, params CheckFinding[] findings) => new("upgrades_tables", [key],
        new MergedRow([], new RowProvenance(new TableSource(SourceKind.Project, "Flo", @"C:\flo"), [], false, false, @"pack\db\upgrades_tables\a.tsv")),
        findings, []);

    private static CheckedProject Checked(Setup setup, ProjectState project, params CheckedRow[] rows) =>
        new(LaunchProjectInfos.From(setup.Projects.Projects).Single(info => info.Id == project.Id), Math.Max(rows.Length, 1), 0, rows);

    private static ProjectCheckResult ResultOf(params CheckedProject[] projects) => new(projects, [], [], []);

    private static void SetResult(Setup setup, ProjectCheckResult? result, ProjectCheckRun run = ProjectCheckRun.Done, bool stale = false,
        params LoadOrderWarning[] warnings) =>
        setup.Controller.SetSnapshotForTest(new ProjectCheckSnapshot(new DateTimeOffset(2026, 12, 23, 13, 32, 0, TimeSpan.Zero), null, result,
            warnings, null, stale, run));

    // Rows of different heights, one open alert at least in each. The heading of the project is item 0, so row n is item n.
    private static CheckedRow[] ManyRows(int count) => [.. Enumerable.Range(1, count).Select(i =>
        i % 3 == 0 ? Row("k" + i, Alert("k" + i), Alert("k" + i, "from")) : Row("k" + i, Alert("k" + i)))];

    [Fact]
    public void The_window_shows_header_rows_and_buttons() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var row = Row("a_b_1", Alert("a_b_1"), Hint("a_b_1")) with { ObjectTargets = [new ObjectId("levels_tables", ["b_1_x"])] };
        SetResult(setup, ResultOf(Checked(setup, flo, row, Row("h", Hint("h"))) with { UncheckedReferences = 8 }) with
        {
            Problems = [new SourceProblem(new TableSource(SourceKind.Mod, "bad.pack", @"C:\bad.pack"), "", SourceProblemKind.Unreadable, "")],
        }, ProjectCheckRun.Cancelled, stale: true, new LoadOrderWarning(LoadOrderProblem.ModPackMissing, "gone.pack", ""));
        var model = NewViewModel(setup);
        var texts = setup.Texts;

        var window = Show(model, setup);

        Assert.Equal(texts.ProjectCheckTitle, window.Title);
        AssertText(window, "HeaderText", model.Header, Plain);
        AssertText(window, "SavedOnlyText", texts.ProjectCheckSavedOnly, Muted);
        AssertText(window, "RunLine", texts.ProjectCheckRunCancelled, Warning);
        AssertText(window, "StaleLine", texts.ProjectCheckStale, Warning);
        AssertHidden(window, "MessageLine");
        var refresh = Find<Button>(window, "RefreshButton");
        Assert.Equal(texts.ProjectCheckRefresh, refresh.Content);
        Assert.Same(model.RefreshCommand, refresh.Command);
        Assert.True(refresh.IsEnabled);

        // What was left out (heading and line), the project, its open row, "Hints", the hint, the unchecked references, the problems.
        var list = ListOf(window);
        Assert.Equal(9, model.Items.Count);
        void AssertNote(int index, string text, Brush color, FontWeight weight)
        {
            var note = Part<TextBlock>(list, index, "NoteText");
            Assert.Equal(text, note.Text);
            Assert.Same(color, note.Foreground);
            Assert.Equal(weight, note.FontWeight);
        }

        AssertNote(0, texts.ProjectCheckMissing, Plain, FontWeights.SemiBold);
        AssertNote(1, texts.LaunchProblemPackMissing("gone.pack"), Warning, FontWeights.Normal);
        Assert.Equal("Flo: 1 open, 0 ignored", Part<TextBlock>(list, 2, "ProjectText").Text);
        AssertNote(4, texts.ProjectCheckHints, Plain, FontWeights.SemiBold);
        AssertNote(6, texts.FindingUnchecked(8), Muted, FontWeights.Normal);
        AssertNote(7, texts.FindingProblems, Plain, FontWeights.SemiBold);
        AssertNote(8, "bad.pack", Plain, FontWeights.Normal);

        Assert.Equal("upgrades a_b_1", TextOf(Part<TextBlock>(list, 3, "RowTitle")));
        var item = Assert.IsType<ProjectCheckRowItem>(model.Items[3]);
        var alert = item.Findings[0];
        Assert.Equal(alert.Line.Field, FindingPart<TextBlock>(window, 3, 0, "FindingField").Text);
        Assert.Equal(alert.Line.Sentence, FindingPart<TextBlock>(window, 3, 0, "FindingSentence").Text);
        Assert.Same(Plain, FindingPart<TextBlock>(window, 3, 0, "FindingSentence").Foreground);
        var ignore = IgnorePart<Button>(window, 3, 0, "IgnoreButton");
        Assert.True(ignore.IsVisible);
        Assert.True(ignore.IsEnabled);
        Assert.Equal(texts.ProjectCheckIgnore, IgnorePart<TextBlock>(window, 3, 0, "IgnoreText").Text);
        Assert.Equal(texts.ProjectCheckIgnore, new ButtonAutomationPeer(ignore).GetName());
        Assert.Same(alert.IgnoreCommand, ignore.Command);
        Assert.Null(ignore.ToolTip);

        // A hint is uncertain and cannot be ignored.
        Assert.Same(Uncertain, FindingPart<TextBlock>(window, 3, 1, "FindingSentence").Foreground);
        Assert.DoesNotContain(Descendants<Button>(Container(Part<ItemsControl>(list, 3, "FindingList"), 1)), button => button.IsVisible);
        Assert.DoesNotContain(Descendants<Button>(Container(list, 5)), button => button.Name == "IgnoreButton" && button.IsVisible);

        // The label is data: a TextBlock keeps its underscores.
        var showInObject = Part<Button>(list, 3, "ShowInObjectButton");
        Assert.Equal("Show in object: levels b_1_x", Assert.IsType<TextBlock>(showInObject.Content).Text);
        Assert.Same(item.ShowInObjectCommand, showInObject.Command);
        var showInTable = Part<Button>(list, 3, "ShowInTableButton");
        Assert.Equal(texts.FindingShowInTable, showInTable.Content);
        Assert.Same(item.ShowInTableCommand, showInTable.Command);
        Assert.False(Part<Button>(list, 5, "ShowInObjectButton").IsVisible);
        Assert.True(Part<Button>(list, 5, "ShowInTableButton").IsVisible);
        window.Close();
    }, Timeout);

    [Fact]
    public void Empty_parts_take_no_room() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();

        var window = Show(NewViewModel(setup), setup);

        Assert.All(["HeaderText", "RunLine", "StaleLine", "MessageLine"], name => AssertCollapsed(Find<TextBlock>(window, name)));
        AssertText(window, "SavedOnlyText", setup.Texts.ProjectCheckSavedOnly, Muted);
        Assert.True(Find<Button>(window, "RefreshButton").IsVisible);
        Assert.Empty(PanelOf(window).Children);

        // A finding about the whole row has no field: its line keeps only the button.
        var flo = setup.AddProject("Flo");
        var whole = Alert("w") with { Finding = new RowFinding(RowFindingKind.DuplicateKey, null, string.Empty, null, null, true) };
        SetResult(setup, ResultOf(Checked(setup, flo, Row("w", whole))));
        Pump(window);

        Assert.True(Find<TextBlock>(window, "HeaderText").IsVisible);
        AssertCollapsed(FindingPart<TextBlock>(window, 1, 0, "FindingField"));
        Assert.True(FindingPart<TextBlock>(window, 1, 0, "FindingSentence").IsVisible);
        Assert.True(IgnorePart<Button>(window, 1, 0, "IgnoreButton").IsVisible);
        window.Close();
    }, Timeout);

    [Fact]
    public void A_message_stands_under_the_list() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var window = Show(NewViewModel(setup), setup);

        setup.Runner.IsRunning = true;
        Click(window, Part<Button>(ListOf(window), 1, "ShowInTableButton"));
        setup.Runner.IsRunning = false;

        AssertText(window, "MessageLine", setup.Texts.ProjectBusy, Warning);
        var line = Find<TextBlock>(window, "MessageLine");
        var list = ListOf(window);
        Assert.True(line.TranslatePoint(default, window).Y >= list.TranslatePoint(new Point(0, list.ActualHeight), window).Y);
        window.Close();
    }, Timeout);

    [Fact]
    public void A_long_list_is_virtualised() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        SetResult(setup, ResultOf(Checked(setup, flo, ManyRows(3000))));
        var window = Show(NewViewModel(setup), setup);
        var list = ListOf(window);
        var panel = PanelOf(window);
        Assert.InRange(panel.Children.Count, 1, 199);

        // The heights of rows that were not shown are estimates: the first step may stop a little short, the second one arrives.
        for (var step = 0; step < 2; step++)
        {
            ScrollerOf(window).ScrollToEnd();
            Pump(window);
        }

        Assert.InRange(panel.Children.Count, 1, 199);
        Assert.Equal("upgrades k3000", TextOf(Part<TextBlock>(list, 3000, "RowTitle")));
        var bottom = TopOf(window, 3000) + Container(list, 3000).ActualHeight;
        Assert.InRange(bottom, 1, ScrollerOf(window).ViewportHeight + 1);

        // Containers used again show what belongs to them.
        ScrollTo(window, 1500, 0);
        Assert.InRange(panel.Children.Count, 1, 199);
        for (var index = 1500; index < 1505; index++)
        {
            Assert.Equal("upgrades k" + index, TextOf(Part<TextBlock>(list, index, "RowTitle")));
            Assert.Equal(index % 3 == 0 ? 2 : 1, Part<ItemsControl>(list, index, "FindingList").Items.Count);
        }

        window.Close();
    }, Timeout);

    [Fact]
    public void Equal_notes_are_shown_each_in_its_place() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var projects = Enumerable.Range(1, 40).Select(i => setup.AddProject("P" + i)).ToList();
        SetResult(setup, ResultOf([.. projects.Select(project => Checked(setup, project, Row("h", Hint("h"))))]));
        var window = Show(NewViewModel(setup), setup);
        var list = ListOf(window);

        // Every project: its heading, "Hints", the row.
        void AssertProject(int number)
        {
            var index = (number - 1) * 3;
            Assert.Equal($"P{number}: hints only", Part<TextBlock>(list, index, "ProjectText").Text);
            Assert.Equal(setup.Texts.ProjectCheckHints, Part<TextBlock>(list, index + 1, "NoteText").Text);
            Assert.Equal("upgrades h", TextOf(Part<TextBlock>(list, index + 2, "RowTitle")));
            var tops = Enumerable.Range(index, 3).Select(i => TopOf(window, i)).ToList();
            Assert.True(tops[0] < tops[1] && tops[1] < tops[2], string.Join(" ", tops));
        }

        AssertProject(1);
        AssertProject(2);
        ScrollerOf(window).ScrollToEnd();
        Pump(window);
        AssertProject(39);
        AssertProject(40);
        ScrollerOf(window).ScrollToHome();
        Pump(window);
        AssertProject(1);
        AssertProject(2);
        window.Close();
    }, Timeout);

    [Fact]
    public void The_button_of_a_single_finding_stands_on_the_line_of_the_jumps() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        ObjectId[] target = [new ObjectId("levels_tables", ["b_1"])];
        SetResult(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")) with { ObjectTargets = target },
            Row("b", Alert("b"), Alert("b", "from")) with { ObjectTargets = target })));
        var window = Show(NewViewModel(setup), setup);
        var list = ListOf(window);
        double Bottom(FrameworkElement part) => part.TranslatePoint(new Point(0, part.ActualHeight), window).Y;
        double Top(FrameworkElement part) => part.TranslatePoint(default, window).Y;

        var ignore = IgnorePart<Button>(window, 1, 0, "IgnoreButton");
        var jump = Part<Button>(list, 1, "ShowInTableButton");
        Assert.True(ignore.IsVisible);
        Assert.Equal(Bottom(jump), Bottom(ignore), 0.5);
        Assert.Equal(Top(jump), Top(ignore), 0.5);

        // With several findings the line would not say which one is meant: each keeps its button.
        for (var finding = 0; finding < 2; finding++)
        {
            var own = IgnorePart<Button>(window, 2, finding, "IgnoreButton");
            Assert.True(own.IsVisible);
            Assert.True(Bottom(own) <= Bottom(FindingPart<TextBlock>(window, 2, finding, "FindingSentence")));
        }

        Assert.Equal(2, Descendants<Button>(Container(list, 2)).Count(button => button.Name == "IgnoreButton" && button.IsVisible));
        window.Close();
    }, Timeout);

    // read: the rows above were laid out on the way, as with the mouse wheel; otherwise the list jumped there and their sizes are estimates.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ignoring_far_down_keeps_the_scroll_position(bool read) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        SetResult(setup, ResultOf(Checked(setup, flo, ManyRows(400))));
        var window = Show(NewViewModel(setup), setup);
        AssertIgnoringKeepsThePlace(window, setup, read);
        window.Close();
    }, Timeout);

    // The other label of the button is longer: without the room it reserves, the long text beside it would wrap anew and the row would grow.
    // That text is the label of the jump for a single finding and the value for several.
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    public void Ignoring_a_tall_row_keeps_the_scroll_position(bool read, bool equalRowAbove, bool several) => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var value = string.Join(" ", Enumerable.Range(0, 120).Select(i => "word" + i));
        var rows = ManyRows(400);
        rows[199] = several
            ? Row("tall", Alert("tall", "to", value), Alert("tall", "from"))
            : Row("tall", Alert("tall")) with { ObjectTargets = [new ObjectId("levels_tables", [value])] };
        if (equalRowAbove)
        {
            // As in a table without a key: ignoring one of two equal rows greys both.
            rows[198] = rows[199];
        }

        SetResult(setup, ResultOf(Checked(setup, flo, rows)));
        var window = Show(NewViewModel(setup), setup, width: 480);
        AssertIgnoringKeepsThePlace(window, setup, read);
        window.Close();
    }, Timeout);

    // Row 200 is brought into view and ignored with its button: same offset, same place.
    private static void AssertIgnoringKeepsThePlace(Window window, Setup setup, bool read)
    {
        const int index = 200;
        var scroller = ScrollerOf(window);
        if (read)
        {
            while (ListOf(window).ItemContainerGenerator.ContainerFromIndex(index) is null)
            {
                scroller.PageDown();
                Pump(window);
            }
        }

        ScrollTo(window, index, 40);
        var item = Assert.IsType<ProjectCheckRowItem>(ListOf(window).Items[index]);
        var container = Container(ListOf(window), index);
        var before = (Offset: scroller.VerticalOffset, Top: TopOf(window, index), Height: container.ActualHeight);
        Assert.True(before.Offset > 5000);

        for (var click = 1; click <= 2; click++)
        {
            Click(window, IgnorePart<Button>(window, index, 0, "IgnoreButton"));

            Assert.Equal(click == 1, item.Findings[0].IsIgnored);
            Assert.Equal(click == 1 ? setup.Texts.ProjectCheckUnignore : setup.Texts.ProjectCheckIgnore, item.Findings[0].IgnoreLabel);
            Assert.Same(container, Container(ListOf(window), index));
            var after = (Offset: scroller.VerticalOffset, Top: TopOf(window, index), Height: container.ActualHeight);
            Assert.True(Math.Abs(before.Offset - after.Offset) < 0.5 && Math.Abs(before.Top - after.Top) < 0.5
                && Math.Abs(before.Height - after.Height) < 0.5, $"click {click}: {before} -> {after}");
            Assert.InRange(after.Top, 0, scroller.ViewportHeight - 1);
        }
    }

    [Fact]
    public void An_ignored_finding_is_muted() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        SetResult(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a"), Alert("a", "from")))));
        var window = Show(NewViewModel(setup), setup);
        void AssertColors(int finding, Brush expected)
        {
            Assert.Same(expected, FindingPart<TextBlock>(window, 1, finding, "FindingField").Foreground);
            Assert.Same(expected, FindingPart<TextBlock>(window, 1, finding, "FindingSentence").Foreground);
        }

        AssertColors(0, Plain);

        Click(window, IgnorePart<Button>(window, 1, 0, "IgnoreButton"));

        AssertColors(0, Muted);
        AssertColors(1, Plain);
        Assert.Equal(setup.Texts.ProjectCheckUnignore, IgnorePart<TextBlock>(window, 1, 0, "IgnoreText").Text);
        Assert.Equal("Flo: 1 open, 1 ignored", Part<TextBlock>(ListOf(window), 0, "ProjectText").Text);

        Click(window, IgnorePart<Button>(window, 1, 0, "IgnoreButton"));

        AssertColors(0, Plain);

        // An alert can be uncertain too, which colours its sentence: ignored wins.
        var empty = new CheckFinding(new RowFinding(RowFindingKind.RequiredValueEmpty, "to", string.Empty, null, null, false), CheckLevel.Alert,
            new FindingIdentity("upgrades_tables", ["e"], null, "to", string.Empty, RowFindingKind.RequiredValueEmpty));
        SetResult(setup, ResultOf(Checked(setup, flo, Row("e", empty))));
        Pump(window);
        Assert.Same(Plain, FindingPart<TextBlock>(window, 1, 0, "FindingField").Foreground);
        Assert.Same(Uncertain, FindingPart<TextBlock>(window, 1, 0, "FindingSentence").Foreground);

        Click(window, IgnorePart<Button>(window, 1, 0, "IgnoreButton"));

        AssertColors(0, Muted);
        window.Close();
    }, Timeout);

    [Fact]
    public void A_locked_button_shows_its_reason() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var window = Show(NewViewModel(setup), setup);
        AssertLocked(Find<Button>(window, "RefreshButton"), setup.Texts.ProjectCheckNoProject);

        setup.AddProject("Active");
        var listed = setup.AddProject("Listed");
        var path = setup.Ignored.FilePathOf(listed.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "schemaVersion": 2, "ignored": [] }""");
        SetResult(setup, ResultOf(Checked(setup, listed,
            Row("a", Alert("a")) with { ObjectTargets = [new ObjectId("levels_tables", ["b_1"])] })));
        Pump(window);

        Assert.True(Find<Button>(window, "RefreshButton").IsEnabled);
        AssertLocked(IgnorePart<Button>(window, 1, 0, "IgnoreButton"), setup.Texts.ProjectCheckIgnoreProtected);
        AssertLocked(Part<Button>(ListOf(window), 1, "ShowInObjectButton"), setup.Texts.ProjectCheckActivateProject("Listed"));
        AssertLocked(Part<Button>(ListOf(window), 1, "ShowInTableButton"), setup.Texts.ProjectCheckActivateProject("Listed"));

        Assert.True(setup.Projects.SetActive(listed.Id).Ok);
        Pump(window);

        Assert.True(Part<Button>(ListOf(window), 1, "ShowInObjectButton").IsEnabled);
        Assert.Null(Part<Button>(ListOf(window), 1, "ShowInTableButton").ToolTip);
        window.Close();
    }, Timeout);

    [Fact]
    public void Activating_the_window_asks_for_the_comparison() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo", ["b_1", "missing"]);
        await setup.Controller.CheckAsync();
        var window = Show(NewViewModel(setup), setup);
        var runs = setup.CheckRuns;
        setup.WriteRows(flo, ["b_1", "missing"], ["b_2", "missing"]);
        await setup.Controller.StaleCheckAsync();
        AssertHidden(window, "StaleLine");

        // Windows does not let every process bring its window to the front, so the event is raised here.
        typeof(Window).GetMethod("OnActivated", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);
        await setup.Controller.StaleCheckAsync();
        Pump(window);

        AssertText(window, "StaleLine", setup.Texts.ProjectCheckStale, Warning);
        Assert.Equal(runs, setup.CheckRuns);
        window.Close();
    }, Timeout);

    [Fact]
    public void The_placement_is_stored_on_close() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var window = Show(NewViewModel(setup), setup);

        window.Close();

        Assert.NotNull(setup.Game.Settings.ProjectCheckWindow);
        Assert.Null(setup.Game.Settings.GameCrashWindow);
        Assert.Null(setup.Game.Settings.MainWindow);
    }, Timeout);

    [Fact]
    public void Closing_detaches_the_view_model() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        SetResult(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")))));
        var model = NewViewModel(setup);
        var window = Show(model, setup);
        var raised = 0;
        model.PropertyChanged += (_, _) => raised++;
        var items = model.Items;

        window.Close();
        SetResult(setup, null);

        Assert.Equal(0, raised);
        Assert.Same(items, model.Items);
    }, Timeout);

    // A wrong path in the XAML fails neither the build nor the window: it is only a line in the trace of WPF.
    [Fact]
    public void No_binding_fails() => Sta.RunAsync(async () =>
    {
        using var setup = await CreateAsync();
        var flo = setup.AddProject("Flo");
        var listed = setup.AddProject("Listed");
        Assert.True(setup.Controller.SetIgnored(flo.Id, Alert("k2").Identity, true));
        SetResult(setup, ResultOf(
            Checked(setup, flo, ManyRows(300)),
            Checked(setup, listed, Row("t", Alert("t")) with { ObjectTargets = [new ObjectId("levels_tables", ["b_1"])] }, Row("h", Hint("h")))
                with { UncheckedReferences = 1 }), ProjectCheckRun.Failed, stale: true, new LoadOrderWarning(LoadOrderProblem.UsedModsMissing, "", ""));
        PresentationTraceSources.Refresh();
        var source = PresentationTraceSources.DataBindingSource;
        var level = source.Switch.Level;
        var errors = new CollectingListener();
        source.Listeners.Add(errors);
        source.Switch.Level = SourceLevels.Warning;
        try
        {
            var window = Show(NewViewModel(setup), setup);
            ScrollerOf(window).ScrollToEnd();
            Pump(window);
            ScrollerOf(window).ScrollToHome();
            Pump(window);
            Click(window, IgnorePart<Button>(window, 2, 0, "IgnoreButton"));
            SetResult(setup, ResultOf(Checked(setup, flo, Row("a", Alert("a")))));
            Pump(window);
            Assert.Empty(errors.Lines);

            // The proof that a wrong path would be seen.
            Find<TextBlock>(window, "HeaderText").SetBinding(FrameworkElement.TagProperty, new Binding("NoSuchPath"));
            Pump(window);
            Assert.Contains(errors.Lines, line => line.Contains("NoSuchPath", StringComparison.Ordinal));
            window.Close();
        }
        finally
        {
            source.Listeners.Remove(errors);
            source.Switch.Level = level;
        }
    }, Timeout);

    private sealed class CollectingListener : TraceListener
    {
        public List<string> Lines { get; } = [];

        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message) => Lines.Add(message ?? string.Empty);
    }
}
