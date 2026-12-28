namespace TotalWarModTool.App;

/// <summary>What a category entry of a wizard lets through: everything, only what has no category, or one category of the game.</summary>
public enum WizardCategoryKind
{
    All,
    None,
    Name,
}

/// <summary>
/// An entry of the category box of a wizard. Name is the category of the game (only for <see cref="WizardCategoryKind.Name"/>); Text is what the
/// box shows: the UI text for All and None, else the escaped name.
/// </summary>
public sealed record WizardCategoryChoice(WizardCategoryKind Kind, string? Name, string Text);
