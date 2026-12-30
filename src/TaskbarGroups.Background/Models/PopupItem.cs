using System.ComponentModel;
using System.Windows.Media;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background.Models;

/// <summary>
/// One launchable shortcut shown as an icon in the flyout, or a line that splits
/// the flyout into sections, with its title as the display name.
///
/// In a panel that shows a folder the icons arrive after the names, and whether a
/// folder in it opens as a submenu is found out after that, so both tell the panel
/// when they change.
/// </summary>
public class PopupItem : INotifyPropertyChanged
{
    private ImageSource? _icon;
    private bool _hasChildren;
    private RunningState _running;
    private bool _isMissing;
    private string _name = "";

    public ProgramShortcut Shortcut { get; init; } = null!;
    public string DisplayName
    {
        get => _name;
        set { if (_name != value) { _name = value; Changed(nameof(DisplayName)); Changed(nameof(Tip)); } }
    }
    public bool IsSeparator => Shortcut.IsSeparator;

    public ImageSource? Icon
    {
        get => _icon;
        set { if (!Equals(_icon, value)) { _icon = value; Changed(nameof(Icon)); } }
    }

    /// <summary>
    /// What it opens is no longer there. Its icon goes dim, and a click or a right click
    /// offers to take it out of the group; it is never taken out by itself.
    /// </summary>
    public bool IsMissing
    {
        get => _isMissing;
        set
        {
            if (_isMissing == value) return;
            _isMissing = value;
            Changed(nameof(IconOpacity));
            Changed(nameof(NameOpacity));
            Changed(nameof(Tip));
            Changed(nameof(MissingTip));
        }
    }

    public double IconOpacity => _isMissing ? 0.35 : 1;
    public double NameOpacity => _isMissing ? 0.6 : 1;
    /// <summary>Beside its whole name, only what the name does not say.</summary>
    public string? MissingTip => _isMissing ? Tip : null;
    public string Tip => _isMissing ? Helpers.ItemMenu.NotFound(DisplayName) : DisplayName;

    /// <summary>A folder known to hold something: it opens beside the panel, and shows a chevron.</summary>
    public bool HasChildren
    {
        get => _hasChildren;
        set { if (_hasChildren != value) { _hasChildren = value; Changed(nameof(HasChildren)); } }
    }

    /// <summary>
    /// Whether the program has a window: it wears the mark the taskbar gives those, a
    /// shorter one when they are all minimized (issue #37).
    /// </summary>
    public RunningState Running
    {
        get => _running;
        set { if (_running != value) { _running = value; Changed(nameof(IsRunning)); Changed(nameof(IsMinimized)); } }
    }

    public bool IsRunning => _running != RunningState.Closed;
    public bool IsMinimized => _running == RunningState.Minimized;

    /// <summary>Whether it has windows to show a preview of, marked or not.</summary>
    public bool HasWindows { get; set; }

    /// <summary>Whether a folder entry was looked into yet; until then a click looks for itself.</summary>
    public bool ChildrenKnown { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
