using System.Windows;
using System.Windows.Controls;
using TotalWarModTool.Localization;

namespace TotalWarModTool.App.Tests;

public class ShortcutsSettingsPageTests
{
    private static UiText NewUi() => new(Path.Combine(RepoRoot.Find(), "locales"));

    // The text blocks of the list, row by row, each row as (column 0, column 1 or null for a title that spans both columns).
    private static List<(string First, string? Second)> Rows(Grid table)
    {
        var cells = table.Children.OfType<TextBlock>().ToList();
        return cells.GroupBy(Grid.GetRow).OrderBy(g => g.Key)
            .Select(g => (g.Single(t => Grid.GetColumn(t) == 0).Text, g.SingleOrDefault(t => Grid.GetColumn(t) == 1)?.Text))
            .ToList();
    }

    [Fact] public void The_page_shows_the_hint_and_every_entry_under_its_group() => Sta.Run(() =>
    {
        var texts = new AppTexts(NewUi());
        var page = new ShortcutsSettingsPage(texts);

        Assert.Equal(texts.SettingsShortcutsHint, Tree.Descendants<TextBlock>(page).First().Text);
        Assert.Equal("For reference only; the keyboard shortcuts cannot be changed.", texts.SettingsShortcutsHint);

        var expected = new List<(string, string?)>();
        foreach (var group in Enum.GetValues<ShortcutGroup>())
        {
            expected.Add((ShortcutCatalog.GroupTitle(texts, group), null));
            expected.AddRange(ShortcutCatalog.All.Where(e => e.Group == group).Select(e => (e.Gesture(texts), (string?)e.Action(texts))));
        }

        Assert.Equal(expected, Rows(page.Table));
        Assert.Equal(Enum.GetValues<ShortcutGroup>().Length + ShortcutCatalog.All.Count, page.Table.RowDefinitions.Count);
    });

    [Fact] public void A_language_switch_rebuilds_the_page_in_German() => Sta.Run(() =>
    {
        var ui = NewUi();
        var page = new ShortcutsSettingsPage(new AppTexts(ui));
        var before = page.Table;

        ui.Load("de");

        Assert.NotSame(before, page.Table);
        var rows = Rows(page.Table);
        Assert.Equal(("Hauptfenster", (string?)null), rows[0]);
        Assert.Equal("Strg+S", rows[1].First);
        Assert.Equal("Nur zum Nachschlagen; die Tastenkürzel lassen sich nicht ändern.", Tree.Descendants<TextBlock>(page).First().Text);
    });

    [Fact] public void After_Detach_a_language_switch_leaves_the_page_alone() => Sta.Run(() =>
    {
        var ui = NewUi();
        var page = new ShortcutsSettingsPage(new AppTexts(ui));
        var table = page.Table;

        page.Detach();
        ui.Load("de");

        Assert.Same(table, page.Table);
    });

    [Fact] public void Gestures_never_wrap_and_actions_do_and_the_page_never_scrolls_sideways() => Sta.Run(() =>
    {
        var page = new ShortcutsSettingsPage(new AppTexts(NewUi()));
        var entries = page.Table.Children.OfType<TextBlock>().Where(t => Grid.GetColumnSpan(t) == 1).ToList();

        Assert.All(entries.Where(t => Grid.GetColumn(t) == 0), t => Assert.Equal(TextWrapping.NoWrap, t.TextWrapping));
        Assert.All(entries.Where(t => Grid.GetColumn(t) == 1), t => Assert.Equal(TextWrapping.Wrap, t.TextWrapping));
        var scroll = Tree.Descendants<ScrollViewer>(page).Single();
        Assert.Equal(ScrollBarVisibility.Disabled, scroll.HorizontalScrollBarVisibility);
        Assert.Equal(ScrollBarVisibility.Auto, scroll.VerticalScrollBarVisibility);
    });
}
