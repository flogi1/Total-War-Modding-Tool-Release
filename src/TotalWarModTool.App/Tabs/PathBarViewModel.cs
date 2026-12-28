using System.ComponentModel;
using System.IO;
using System.Windows.Input;

namespace TotalWarModTool.App;

/// <summary>
/// The path bar above the content of the selected tab. A project file shows its full path and opens its folder; a pack entry shows
/// <c>&lt;pack file&gt;\&lt;entry&gt;</c>, copies the full path below the pack and opens the folder of the pack; an object shows table, key and the
/// pack of its row and copies <c>&lt;table&gt;:&lt;key&gt;</c>. A project that is no longer in the list has no folder: its tab shows
/// <c>&lt;project name&gt;\&lt;entry&gt;</c> and copies that. A folder that does not exist is not opened (and never created). Follows the
/// selection, the object an object tab shows and the language.
/// </summary>
public sealed class PathBarViewModel : ObservableObject
{
    private readonly TabsViewModel _tabs;
    private readonly IClipboard? _clipboard;
    private readonly Action<string>? _openFolder;
    private readonly Func<Guid, string?> _projectFolder;
    private readonly AppTexts _texts;
    private readonly RelayCommand _copyCommand;
    private readonly RelayCommand _openFolderCommand;
    private ObjectTabViewModel? _objectTab;
    private string _text = string.Empty;
    private string? _toolTip;
    private string? _openFolderDisabledReason;
    private string _openFolderToolTip = string.Empty;
    private string? _copyText;
    private string? _folder;

    /// <param name="clipboard">Where "Copy path" puts the path; null disables it.</param>
    /// <param name="openFolder">Opens a folder in the file explorer; null disables "Open folder". It is only called for a folder that exists.</param>
    /// <param name="projectFolder">The folder of a project by its id; null when the project is not in the list.</param>
    public PathBarViewModel(TabsViewModel tabs, IClipboard? clipboard, Action<string>? openFolder, Func<Guid, string?> projectFolder, AppTexts texts)
    {
        ArgumentNullException.ThrowIfNull(tabs);
        ArgumentNullException.ThrowIfNull(projectFolder);
        ArgumentNullException.ThrowIfNull(texts);
        _tabs = tabs;
        _clipboard = clipboard;
        _openFolder = openFolder;
        _projectFolder = projectFolder;
        _texts = texts;
        _copyCommand = new RelayCommand(Copy, () => _clipboard is not null && _copyText is not null);
        _openFolderCommand = new RelayCommand(OpenFolder, () => _openFolder is not null && _folder is not null);
        tabs.Changed += (_, _) => Follow();
        texts.PropertyChanged += (_, _) => Update();
        Follow();
    }

    /// <summary>The path of the selected tab; empty without a tab.</summary>
    public string Text => _text;

    /// <summary>The full path (the pack file for a pack entry); null without a tab.</summary>
    public string? ToolTip => _toolTip;

    public ICommand CopyCommand => _copyCommand;

    public ICommand OpenFolderCommand => _openFolderCommand;

    /// <summary>Why the selected tab has no folder to open; null when it has one or no tab is selected.</summary>
    public string? OpenFolderDisabledReason => _openFolderDisabledReason;

    /// <summary>The tool tip of "Open folder": the reason while it cannot run, otherwise what it does.</summary>
    public string OpenFolderToolTip => _openFolderToolTip;

    // Listens to the object tab that is selected, so that a move to another object or a new result shows at once.
    private void Follow()
    {
        var objectTab = _tabs.SelectedTab as ObjectTabViewModel;
        if (!ReferenceEquals(objectTab, _objectTab))
        {
            if (_objectTab is not null)
            {
                _objectTab.PropertyChanged -= OnObjectTabChanged;
            }

            _objectTab = objectTab;
            if (_objectTab is not null)
            {
                _objectTab.PropertyChanged += OnObjectTabChanged;
            }
        }

        Update();
    }

    private void OnObjectTabChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ObjectTabViewModel.Current) or nameof(ObjectTabViewModel.Result))
        {
            Update();
        }
    }

    private void Update()
    {
        var (text, toolTip, copyText, folder, reason) = Compute(_tabs.SelectedTab);

        // "Open folder" never creates a folder (the folders of games, mods and projects are the user's): one that is gone cannot be opened.
        if (folder is not null && !Directory.Exists(folder))
        {
            (folder, reason) = (null, _texts.PathBarNoFolder);
        }

        SetProperty(ref _text, text, nameof(Text));
        SetProperty(ref _toolTip, toolTip, nameof(ToolTip));
        SetProperty(ref _openFolderDisabledReason, reason, nameof(OpenFolderDisabledReason));
        SetProperty(ref _openFolderToolTip, reason ?? _texts.PathBarOpenFolder, nameof(OpenFolderToolTip));
        _copyText = copyText;
        _folder = folder;
        _copyCommand.RaiseCanExecuteChanged();
        _openFolderCommand.RaiseCanExecuteChanged();
    }

    private (string Text, string? ToolTip, string? CopyText, string? Folder, string? Reason) Compute(TabViewModel? tab)
    {
        if (tab is null)
        {
            return (string.Empty, null, null, null, null);
        }

        if (tab is ObjectTabViewModel objectTab)
        {
            var current = objectTab.Current;
            var objectKey = current.Table + ":" + current.DisplayKey;
            var source = objectTab.Result?.View.Root?.Provenance.Source.Name ?? Path.GetFileName(current.RootPackPath);
            var shownKey = MessageText.EscapeControlCharacters(objectKey);
            var text = string.IsNullOrEmpty(source) ? _texts.PathBarObjectNoSource(shownKey) : _texts.PathBarObject(shownKey, source);
            return (text, text, objectKey, null, _texts.PathBarNoFolder);
        }

        var entry = tab.EntryPath.Replace('/', '\\');
        if (TabSource.TryGetProjectId(tab.PackPath, out var projectId))
        {
            if (_projectFolder(projectId) is not { } projectFolder)
            {
                // The project left the list: no folder; the bar shows (and copies) what it knows.
                var fallback = tab.SourceName + "\\" + entry;
                return (fallback, fallback, fallback, null, _texts.PathBarNoFolder);
            }

            var full = Path.Combine(projectFolder, "pack", entry);
            return (full, full, full, Path.GetDirectoryName(full), null);
        }

        var packPath = tab.PackPath;
        var packFolder = Path.GetDirectoryName(packPath);
        return (Path.GetFileName(packPath) + "\\" + entry, packPath, packPath + "\\" + entry, string.IsNullOrEmpty(packFolder) ? null : packFolder,
            string.IsNullOrEmpty(packFolder) ? _texts.PathBarNoFolder : null);
    }

    private void Copy()
    {
        if (_copyText is { } text)
        {
            // A clipboard that another program holds changes nothing; the user can simply copy again.
            _clipboard?.SetText(text);
        }
    }

    // A folder deleted while its tab stayed selected is noticed here: the button turns off with its reason instead.
    private void OpenFolder()
    {
        if (_folder is not { } folder)
        {
            return;
        }

        if (!Directory.Exists(folder))
        {
            Update();
            return;
        }

        _openFolder?.Invoke(folder);
    }
}
