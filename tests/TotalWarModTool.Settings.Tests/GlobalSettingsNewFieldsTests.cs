using TotalWarModTool.Storage;

namespace TotalWarModTool.Settings.Tests;

public class GlobalSettingsNewFieldsTests
{
    [Fact] public void New_fields_round_trip_through_the_store()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        store.Save(new GlobalSettings { SelectedGame = "testgame", SchemaFolder = @"D:\schemas" });
        var loaded = store.Load().Settings;
        Assert.Equal(("testgame", @"D:\schemas"), (loaded.SelectedGame, loaded.SchemaFolder));
    }

    [Fact] public void Old_file_without_the_new_fields_loads_with_nulls()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), """{"schemaVersion":1,"language":"de","theme":"Dark"}""");
        var loaded = new GlobalSettingsStore(dir.Path).Load();
        Assert.Equal((LoadStatus.Loaded, "de", (string?)null, (string?)null),
            (loaded.Status, loaded.Settings.Language, loaded.Settings.SelectedGame, loaded.Settings.SchemaFolder));
    }

    [Theory]
    [InlineData("  ", null)]
    [InlineData("", null)]
    [InlineData("  x  ", "x")]
    public void Blank_values_become_null_and_text_is_trimmed(string input, string? expected)
    {
        var s = new GlobalSettings { SelectedGame = input, SchemaFolder = input };
        Assert.Equal((expected, expected), (s.SelectedGame, s.SchemaFolder));
    }

    [Fact] public void Changed_is_raised_only_for_a_real_change()
    {
        var s = new GlobalSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        s.SchemaFolder = @"D:\a"; s.SchemaFolder = @" D:\a "; s.SelectedGame = "g"; s.SelectedGame = "g";
        Assert.Equal(["SchemaFolder", "SelectedGame"], changes);
    }

    [Fact] public void Launch_options_and_playsets_window_round_trip()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        store.Save(new GlobalSettings { ScriptLogging = true, SkipIntroMovies = true, PlaysetsWindow = new WindowPlacement(10, 20, 700, 500, false) });
        var loaded = store.Load().Settings;
        Assert.Equal((true, true, new WindowPlacement(10, 20, 700, 500, false)), (loaded.ScriptLogging, loaded.SkipIntroMovies, loaded.PlaysetsWindow));
    }

    [Fact] public void Game_crash_window_round_trips()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        store.Save(new GlobalSettings { GameCrashWindow = new WindowPlacement(30, 40, 640, 480, true) });
        Assert.Equal(new WindowPlacement(30, 40, 640, 480, true), store.Load().Settings.GameCrashWindow);
    }

    [Fact] public void Project_check_window_round_trips()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        store.Save(new GlobalSettings { ProjectCheckWindow = new WindowPlacement(50, 60, 800, 600, true) });
        Assert.Equal(new WindowPlacement(50, 60, 800, 600, true), store.Load().Settings.ProjectCheckWindow);
    }

    [Fact] public void A_file_from_before_plan_2_loads_with_defaults_and_appends_the_new_tile_and_toolbar_ids()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), """{"schemaVersion":1,"toolbarOrder":["save","sep:1","build"],"tileOrder":["newTrait","newBuilding"]}""");
        var loaded = new GlobalSettingsStore(dir.Path).Load();
        var s = loaded.Settings;
        Assert.Equal((LoadStatus.Loaded, false, false, (WindowPlacement?)null), (loaded.Status, s.ScriptLogging, s.SkipIntroMovies, s.PlaysetsWindow));
        Assert.Contains("startGame", s.ToolbarOrder);
        Assert.Equal(["newTrait", "newBuilding", "startGame", "playsets", "catalog", "search", "crashReport", "projectCheck"], s.TileOrder);
    }

    [Fact] public void Launch_options_raise_Changed_once_per_real_change()
    {
        var s = new GlobalSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        s.ScriptLogging = true; s.ScriptLogging = true; s.ScriptLogging = false;
        s.SkipIntroMovies = false; s.SkipIntroMovies = true;
        s.PlaysetsWindow = new WindowPlacement(1, 2, 3, 4, false); s.PlaysetsWindow = new WindowPlacement(1, 2, 3, 4, false); s.PlaysetsWindow = null;
        Assert.Equal(["ScriptLogging", "ScriptLogging", "SkipIntroMovies", "PlaysetsWindow", "PlaysetsWindow"], changes);
    }

    [Fact] public void Catalog_search_dock_and_scope_settings_round_trip()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        store.Save(new GlobalSettings
        {
            CatalogWindow = new WindowPlacement(1, 2, 300, 400, false), SearchWindow = new WindowPlacement(5, 6, 700, 800, true),
            CatalogDocked = true, SearchDocked = true, DockWidth = 410.5,
            SearchScopeProject = false, SearchScopeMods = false, SearchScopeVanilla = false, SearchScopeTexts = false,
        });
        var s = store.Load().Settings;
        Assert.Equal((new WindowPlacement(1, 2, 300, 400, false), new WindowPlacement(5, 6, 700, 800, true), true, true, 410.5),
            (s.CatalogWindow, s.SearchWindow, s.CatalogDocked, s.SearchDocked, s.DockWidth));
        Assert.Equal((false, false, false, false), (s.SearchScopeProject, s.SearchScopeMods, s.SearchScopeVanilla, s.SearchScopeTexts));
    }

    [Fact] public void A_file_without_the_catalog_and_search_fields_loads_with_defaults()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), """{"schemaVersion":1,"language":"de"}""");
        var loaded = new GlobalSettingsStore(dir.Path).Load();
        var s = loaded.Settings;
        Assert.Equal(LoadStatus.Loaded, loaded.Status);
        Assert.Equal(((WindowPlacement?)null, (WindowPlacement?)null, false, false, 320d), (s.CatalogWindow, s.SearchWindow, s.CatalogDocked, s.SearchDocked, s.DockWidth));
        Assert.Equal((true, true, true, true), (s.SearchScopeProject, s.SearchScopeMods, s.SearchScopeVanilla, s.SearchScopeTexts));
    }

    [Fact] public void DockWidth_is_clamped_to_at_least_200_and_ignores_non_finite_values()
    {
        var s = new GlobalSettings { DockWidth = 50 };
        Assert.Equal(200d, s.DockWidth);
        s.DockWidth = 450;
        s.DockWidth = double.NaN;
        Assert.Equal(450d, s.DockWidth);
        s.DockWidth = double.PositiveInfinity;
        s.DockWidth = double.NegativeInfinity;
        Assert.Equal(450d, s.DockWidth);
    }

    [Fact] public void Catalog_search_dock_and_scope_settings_raise_Changed_only_for_a_real_change()
    {
        var s = new GlobalSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        s.CatalogWindow = new WindowPlacement(1, 2, 3, 4, false); s.CatalogWindow = new WindowPlacement(1, 2, 3, 4, false);
        s.SearchWindow = new WindowPlacement(1, 2, 3, 4, false); s.SearchWindow = new WindowPlacement(1, 2, 3, 4, false);
        s.CatalogDocked = false; s.CatalogDocked = true; s.CatalogDocked = true;
        s.SearchDocked = false; s.SearchDocked = true; s.SearchDocked = true;
        s.DockWidth = 320; s.DockWidth = 50; s.DockWidth = 200; s.DockWidth = double.NaN; s.DockWidth = 300;
        s.SearchScopeProject = true; s.SearchScopeProject = false;
        s.SearchScopeMods = true; s.SearchScopeMods = false;
        s.SearchScopeVanilla = true; s.SearchScopeVanilla = false;
        s.SearchScopeTexts = true; s.SearchScopeTexts = false;
        Assert.Equal(["CatalogWindow", "SearchWindow", "CatalogDocked", "SearchDocked", "DockWidth", "DockWidth",
            "SearchScopeProject", "SearchScopeMods", "SearchScopeVanilla", "SearchScopeTexts"], changes);
    }

    [Fact] public void Suggestion_display_starts_as_popup_and_reports_a_change_once()
    {
        var s = new GlobalSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        Assert.Equal(SuggestionDisplay.Popup, s.SuggestionDisplay);

        s.SuggestionDisplay = SuggestionDisplay.Popup; s.SuggestionDisplay = SuggestionDisplay.Catalog; s.SuggestionDisplay = SuggestionDisplay.Catalog;

        Assert.Equal(SuggestionDisplay.Catalog, s.SuggestionDisplay);
        Assert.Equal(["SuggestionDisplay"], changes);
    }

    [Fact] public void A_file_without_the_update_fields_searches_at_start()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), """{"schemaVersion":1,"language":"de"}""");
        var loaded = new GlobalSettingsStore(dir.Path).Load();
        var s = loaded.Settings;
        Assert.Equal((LoadStatus.Loaded, true, (DateTimeOffset?)null, (string?)null),
            (loaded.Status, s.CheckForUpdatesAtStart, s.LastUpdateCheck, s.SkippedUpdateVersion));
    }

    [Fact] public void An_unreadable_time_of_the_last_search_leaves_the_other_settings_alone()
    {
        using var dir = new TempDir();
        File.WriteAllText(dir.File("settings.json"), """{"schemaVersion":1,"language":"de","lastUpdateCheck":"yesterday","skippedUpdateVersion":"x"}""");
        var loaded = new GlobalSettingsStore(dir.Path).Load();
        var s = loaded.Settings;
        Assert.Equal((LoadStatus.Loaded, "de", (DateTimeOffset?)null, "x", (string?)null),
            (loaded.Status, s.Language, s.LastUpdateCheck, s.SkippedUpdateVersion, loaded.BadCopyPath));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.bad"));
    }

    [Fact] public void The_time_of_the_last_search_keeps_its_offset_and_fraction()
    {
        using var dir = new TempDir();
        var store = new GlobalSettingsStore(dir.Path);
        var time = new DateTimeOffset(2026, 12, 26, 9, 30, 15, TimeSpan.FromHours(2)).AddTicks(1234567);
        store.Save(new GlobalSettings { LastUpdateCheck = time });
        var loaded = store.Load().Settings.LastUpdateCheck;
        Assert.True(loaded?.EqualsExact(time), $"loaded {loaded:O}");
    }

    [Fact] public void Update_settings_trim_the_version_and_raise_Changed_once_per_real_change()
    {
        var s = new GlobalSettings(); var changes = new List<string>();
        s.Changed += (_, name) => changes.Add(name);
        var time = new DateTimeOffset(2026, 12, 26, 9, 30, 15, TimeSpan.Zero);
        s.CheckForUpdatesAtStart = true; s.CheckForUpdatesAtStart = false; s.CheckForUpdatesAtStart = false;
        s.LastUpdateCheck = null; s.LastUpdateCheck = time; s.LastUpdateCheck = time;
        s.SkippedUpdateVersion = "  "; s.SkippedUpdateVersion = "  1.2.0  "; s.SkippedUpdateVersion = "1.2.0";
        Assert.Equal("1.2.0", s.SkippedUpdateVersion);
        s.SkippedUpdateVersion = "";
        Assert.Null(s.SkippedUpdateVersion);
        Assert.Equal(["CheckForUpdatesAtStart", "LastUpdateCheck", "SkippedUpdateVersion", "SkippedUpdateVersion"], changes);
    }
}
