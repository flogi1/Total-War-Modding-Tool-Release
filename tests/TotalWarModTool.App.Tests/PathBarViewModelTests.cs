using TotalWarModTool.Localization;
using TotalWarModTool.PackFiles;
using TotalWarModTool.Workspace;

namespace TotalWarModTool.App.Tests;

public class PathBarViewModelTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly PackSource Pack = new(@"D:\data\a.pack", "a.pack", PackOrigin.DataFolderMod, null, null, null, PackProblem.None, null);

    private static OpenedEntry Text(string path) =>
        new(path, EntryKind.Text, 1, 1, CompressionFormat.None, EntryProblem.None, null, false, null, null, new TextContent("x", "UTF-8", false, 1));

    private sealed class Setup
    {
        public Setup(Func<Guid, string?> projectFolder, TabsViewModel? tabs = null, AppTexts? texts = null)
        {
            Tabs = tabs ?? new TabsViewModel(Texts);
            PathBar = new PathBarViewModel(Tabs, Clipboard, Opened.Add, projectFolder, texts ?? Texts);
        }

        public TabsViewModel Tabs { get; }

        public FakeClipboard Clipboard { get; } = new();

        public List<string> Opened { get; } = [];

        public PathBarViewModel PathBar { get; }
    }

    [Fact] public void A_project_file_shows_its_full_path_and_opens_its_folder()
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        var alpha = Path.Combine(dir.Path, "alpha");
        var folder = Directory.CreateDirectory(Path.Combine(alpha, "pack", "text", "db")).FullName;
        var setup = new Setup(projectId => projectId == id ? alpha : null);
        Assert.Equal(("", (string?)null), (setup.PathBar.Text, setup.PathBar.ToolTip));    // no tab
        Assert.False(setup.PathBar.CopyCommand.CanExecute(null));
        Assert.False(setup.PathBar.OpenFolderCommand.CanExecute(null));

        setup.Tabs.Add(TabSource.ForProject(id, "Alpha"), Text("text/db/a.loc.tsv"), null);

        var full = Path.Combine(folder, "a.loc.tsv");
        Assert.Equal((full, full, null), (setup.PathBar.Text, setup.PathBar.ToolTip, setup.PathBar.OpenFolderDisabledReason));
        Assert.Equal(Texts.PathBarOpenFolder, setup.PathBar.OpenFolderToolTip);                // enabled: what the button does
        setup.PathBar.CopyCommand.Execute(null);
        setup.PathBar.OpenFolderCommand.Execute(null);
        Assert.Equal(full, setup.Clipboard.Text);
        Assert.Equal([folder], setup.Opened);
    }

    // "Open folder" never creates a folder: a folder that is gone (deleted outside, a workshop item unsubscribed) cannot be opened.
    [Fact] public void A_project_file_whose_folder_was_deleted_cannot_open_it_and_nothing_is_created()
    {
        using var dir = new TempDir();
        var id = Guid.NewGuid();
        var alpha = Path.Combine(dir.Path, "alpha");
        var folder = Directory.CreateDirectory(Path.Combine(alpha, "pack", "text", "db")).FullName;
        var packFolder = Directory.CreateDirectory(Path.Combine(dir.Path, "data")).FullName;
        var setup = new Setup(projectId => projectId == id ? alpha : null);
        setup.Tabs.Add(TabSource.ForProject(id, "Alpha"), Text("text/db/a.loc.tsv"), null);
        var project = setup.Tabs.SelectedTab;
        Assert.True(setup.PathBar.OpenFolderCommand.CanExecute(null));
        setup.Tabs.Add(Pack with { Path = Path.Combine(packFolder, "a.pack") }, Text("db/x_tables/data__"), null);

        Directory.Delete(folder);
        setup.Tabs.SelectedTab = project;

        Assert.Equal(Path.Combine(folder, "a.loc.tsv"), setup.PathBar.Text);                 // the path still shows and copies
        Assert.False(setup.PathBar.OpenFolderCommand.CanExecute(null));
        Assert.Equal((Texts.PathBarNoFolder, Texts.PathBarNoFolder), (setup.PathBar.OpenFolderDisabledReason, setup.PathBar.OpenFolderToolTip));
        setup.PathBar.OpenFolderCommand.Execute(null);
        Assert.Empty(setup.Opened);
        Assert.False(Directory.Exists(folder));
    }

    [Fact] public void A_pack_entry_shows_pack_and_entry_and_copies_the_full_pack_path()
    {
        using var dir = new TempDir();
        var packFolder = Directory.CreateDirectory(Path.Combine(dir.Path, "data")).FullName;
        var packPath = Path.Combine(packFolder, "a.pack");
        var setup = new Setup(_ => null);
        var raised = 0; setup.PathBar.CopyCommand.CanExecuteChanged += (_, _) => raised++;
        setup.Tabs.Add(Pack with { Path = packPath }, Text("db/x_tables/data__"), null);

        Assert.Equal((@"a.pack\db\x_tables\data__", packPath), (setup.PathBar.Text, setup.PathBar.ToolTip));
        Assert.True(raised > 0);
        Assert.True(setup.PathBar.CopyCommand.CanExecute(null));
        Assert.Null(setup.PathBar.OpenFolderDisabledReason);
        setup.PathBar.CopyCommand.Execute(null);
        setup.PathBar.OpenFolderCommand.Execute(null);
        Assert.Equal(packPath + @"\db\x_tables\data__", setup.Clipboard.Text);
        Assert.Equal([packFolder], setup.Opened);

        // It follows the selection; without a tab both commands are off.
        setup.Tabs.Add(Pack with { Path = packPath }, Text("text/a.txt"), null);
        Assert.Equal(@"a.pack\text\a.txt", setup.PathBar.Text);
        setup.Tabs.CloseWithoutAsking(setup.Tabs.Tabs[1]);
        Assert.Equal(@"a.pack\db\x_tables\data__", setup.PathBar.Text);
        setup.Tabs.CloseWithoutAsking(setup.Tabs.Tabs[0]);
        Assert.Equal("", setup.PathBar.Text);
        Assert.False(setup.PathBar.CopyCommand.CanExecute(null));
        Assert.False(setup.PathBar.OpenFolderCommand.CanExecute(null));
    }

    [Fact] public async Task An_object_tab_shows_table_key_and_source_pack_and_has_no_folder()
    {
        using var setup = await ObjectApplySetup.CreateAsync();
        var bar = new Setup(_ => null, setup.Tabs, setup.Texts);                               // before the tab: it follows the build of the tab

        var tab = await ObjectApplySetup.ShowK1Async(setup);

        Assert.Equal(setup.Texts.PathBarObject("x_tables:k1", "data.pack"), bar.PathBar.Text);
        Assert.Equal("x_tables:k1 from data.pack", bar.PathBar.Text);
        Assert.False(bar.PathBar.OpenFolderCommand.CanExecute(null));
        Assert.Equal(setup.Texts.PathBarNoFolder, bar.PathBar.OpenFolderDisabledReason);
        bar.PathBar.CopyCommand.Execute(null);
        Assert.Equal("x_tables:k1", bar.Clipboard.Text);

        // An object tab that has no result yet names only table and key.
        var bare = new ObjectTabViewModel(setup.Texts, setup.Tabs.Close, [new ObjectRef("x_tables", ["k9"], null)], 0, key => key);
        setup.Tabs.AddTab(bare);
        Assert.Equal(setup.Texts.PathBarObjectNoSource("x_tables:k9"), bar.PathBar.Text);
        Assert.NotSame(tab, setup.Tabs.SelectedTab);
    }

    [Fact] public void A_project_that_left_the_list_falls_back_to_the_source_name_and_disables_the_folder()
    {
        var setup = new Setup(_ => null);
        setup.Tabs.Add(TabSource.ForProject(Guid.NewGuid(), "Gone"), Text("db/x_tables/a.tsv"), null);

        Assert.Equal(@"Gone\db\x_tables\a.tsv", setup.PathBar.Text);
        Assert.False(setup.PathBar.OpenFolderCommand.CanExecute(null));
        Assert.Equal(Texts.PathBarNoFolder, setup.PathBar.OpenFolderDisabledReason);
        Assert.Equal(Texts.PathBarNoFolder, setup.PathBar.OpenFolderToolTip);                  // disabled: why
        setup.PathBar.CopyCommand.Execute(null);
        Assert.Equal(@"Gone\db\x_tables\a.tsv", setup.Clipboard.Text);                       // copies what it shows
    }
}
