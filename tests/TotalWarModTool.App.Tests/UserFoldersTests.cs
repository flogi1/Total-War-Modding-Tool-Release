using System.ComponentModel;
using TotalWarModTool.Logging;

namespace TotalWarModTool.App.Tests;

public class UserFoldersTests
{
    private static readonly RedactedFolder Profile = new(@"C:\Users\Max Muster", "%USERPROFILE%");

    [Fact] public void A_short_form_is_added_only_when_it_differs()
    {
        var temp = new RedactedFolder(@"D:\Temp", "%TEMP%");

        var folders = UserFolders.Build([Profile, temp], path => path == Profile.Path ? @"C:\Users\MAXMUS~1" : path.ToUpperInvariant());

        Assert.Equal([Profile, new RedactedFolder(@"C:\Users\MAXMUS~1", "%USERPROFILE%"), temp], folders);
    }

    [Fact] public void A_folder_without_a_short_form_stays() =>
        Assert.Equal([Profile], UserFolders.Build([Profile], _ => null));

    [Fact] public void Empty_folders_are_left_out() =>
        Assert.Equal([Profile], UserFolders.Build([new RedactedFolder("", "%APPDATA%"), Profile], _ => null));

    [Fact] public void A_failing_short_form_is_no_error() =>
        Assert.Equal([Profile], UserFolders.Build([Profile], _ => throw new Win32Exception(5)));

    [Fact] public void The_real_list_contains_the_profile()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.Contains(new RedactedFolder(profile, "%USERPROFILE%"), UserFolders.Find());
    }
}
