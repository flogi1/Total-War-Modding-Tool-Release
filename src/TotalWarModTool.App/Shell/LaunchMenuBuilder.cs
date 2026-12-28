using System.Windows.Controls;
using System.Windows.Data;

namespace TotalWarModTool.App.Shell;

/// <summary>
/// The menu of the game start (arrow of the split button, right click on the button and on the tile): the playsets with the selected one
/// checked, the two launch options, and "Manage playsets". Built fresh on every opening, because the playsets change.
/// </summary>
public static class LaunchMenuBuilder
{
    /// <summary>The <c>Tag</c> of the menu.</summary>
    public const string MenuTag = "launchMenu";

    public static ContextMenu Build(LaunchViewModel launch)
    {
        ArgumentNullException.ThrowIfNull(launch);
        var texts = launch.Texts;
        var menu = new ContextMenu { Tag = MenuTag };

        var selected = launch.SelectedPlaysetId;
        foreach (var playset in launch.Playsets)
        {
            var id = playset.Id;
            var item = new MenuItem
            {
                // A name is data: "_" would make the next letter an access key, so it is doubled.
                Header = launch.DisplayName(playset).Replace("_", "__", StringComparison.Ordinal),
                IsCheckable = true,
                IsChecked = id == selected,
            };
            item.Click += (_, _) => launch.SelectedPlaysetId = id;
            menu.Items.Add(item);
        }

        if (launch.Playsets.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = texts.LaunchNoPlaysets, IsEnabled = false });
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Option(texts.LaunchOptionScriptLogging, nameof(LaunchViewModel.ScriptLogging), launch));
        menu.Items.Add(Option(texts.LaunchOptionSkipIntroMovies, nameof(LaunchViewModel.SkipIntroMovies), launch));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = texts.LaunchManagePlaysets, Command = launch.OpenPlaysetsCommand });
        return menu;
    }

    private static MenuItem Option(string header, string property, LaunchViewModel launch)
    {
        var item = new MenuItem { Header = header, IsCheckable = true };
        item.SetBinding(MenuItem.IsCheckedProperty, new Binding(property) { Source = launch, Mode = BindingMode.TwoWay });
        return item;
    }
}
