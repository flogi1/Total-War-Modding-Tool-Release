using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace TotalWarModTool.App;

/// <summary>
/// The page "Keyboard shortcuts" of the settings window: a hint and a read-only list of <see cref="ShortcutCatalog.All"/>, one title per group,
/// then one line per entry (gesture, action). The whole page is rebuilt when the language changes. The page listens to the texts, which outlive
/// the window, so the window calls <see cref="Detach"/> when it closes.
/// </summary>
public sealed class ShortcutsSettingsPage : DockPanel
{
    private readonly AppTexts _texts;

    public ShortcutsSettingsPage(AppTexts texts)
    {
        _texts = texts;
        Table = Build();
        texts.PropertyChanged += OnTextsChanged;
    }

    /// <summary>The grid of the list; a new one after a change of the language.</summary>
    internal Grid Table { get; private set; }

    /// <summary>Stops listening to the texts.</summary>
    public void Detach() => _texts.PropertyChanged -= OnTextsChanged;

    private Grid Build()
    {
        Children.Clear();

        var hint = new TextBlock { Text = _texts.SettingsShortcutsHint, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Theme.TextMuted");
        SetDock(hint, Dock.Top);
        Children.Add(hint);

        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (var group in Enum.GetValues<ShortcutGroup>())
        {
            var title = new TextBlock
            {
                Text = ShortcutCatalog.GroupTitle(_texts, group),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, table.RowDefinitions.Count == 0 ? 0 : 12, 0, 4),
            };
            Add(table, title, 0);
            Grid.SetColumnSpan(title, 2);

            foreach (var entry in ShortcutCatalog.All.Where(e => e.Group == group))
            {
                var gesture = new TextBlock { Text = entry.Gesture(_texts), TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 24, 2) };
                var action = new TextBlock { Text = entry.Action(_texts), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
                Add(table, gesture, 0);
                Add(table, action, 1, sameRow: true);
            }
        }

        Children.Add(new ScrollViewer
        {
            Content = table,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        return table;
    }

    // Puts the text into a new row of the table, or into the last row when sameRow is set.
    private static void Add(Grid table, TextBlock text, int column, bool sameRow = false)
    {
        if (!sameRow)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        Grid.SetRow(text, table.RowDefinitions.Count - 1);
        Grid.SetColumn(text, column);
        table.Children.Add(text);
    }

    private void OnTextsChanged(object? sender, PropertyChangedEventArgs e) => Table = Build();
}
