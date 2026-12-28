namespace TotalWarModTool.Launch.Tests;

public class UsedModsRealDataTests
{
    [RealDataFact]
    public void Users_used_mods_file_round_trips_up_to_line_endings()
    {
        var path = Path.Combine(RealData.Wh3Dir!, "used_mods.txt");
        Assert.True(File.Exists(path), path);
        var text = File.ReadAllText(path);
        Assert.Equal(text.Replace("\r\n", "\n").TrimEnd('\n') + "\n", UsedModsFile.Format(UsedModsFile.Parse(text)));
    }
}
