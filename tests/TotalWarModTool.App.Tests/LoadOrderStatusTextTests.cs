using TotalWarModTool.Localization;
using TotalWarModTool.Objects;

namespace TotalWarModTool.App.Tests;

public class LoadOrderStatusTextTests
{
    private static readonly AppTexts Texts = new(new UiText(@"X:\none"));
    private static readonly TableSource Vanilla = new(SourceKind.Vanilla, "db.pack", @"D:\game\db.pack");
    private static readonly TableSource Mod1 = new(SourceKind.Mod, "m1.pack", @"D:\mods\m1.pack");
    private static readonly TableSource Mod2 = new(SourceKind.Mod, "m2.pack", @"D:\mods\m2.pack");
    private static readonly TableSource Project = new(SourceKind.Project, "My project", @"D:\projects\p");

    [Fact] public void Without_a_project_only_the_mods_are_counted() =>
        Assert.Equal("Vanilla + 2 mods", LoadOrderStatusText.Of(new LoadOrder([Vanilla, Mod1, Mod2], null, []), Texts));

    [Fact] public void A_project_is_named() =>
        Assert.Equal("Vanilla + 1 mods + project", LoadOrderStatusText.Of(new LoadOrder([Vanilla, Mod1, Project], null, []), Texts));

    [Fact] public void A_missing_mod_pack_is_counted_and_other_warnings_are_not()
    {
        LoadOrderWarning[] warnings =
        [
            new(LoadOrderProblem.ModPackMissing, "m3.pack", "missing"),
            new(LoadOrderProblem.LocPackMissing, "local.pack", "missing"),
        ];

        Assert.Equal("Vanilla + 2 mods, 2 of 3 mods loaded", LoadOrderStatusText.Of(new LoadOrder([Vanilla, Mod1, Mod2], null, warnings), Texts));
    }
}
