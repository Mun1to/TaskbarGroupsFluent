using System.ComponentModel;
using System.Windows.Media;

namespace TaskbarGroups.Background.Models;

/// <summary>One window of an open program, as its preview shows it.</summary>
public sealed class PreviewCard : INotifyPropertyChanged
{
    private string _title = "";

    public IntPtr Window { get; init; }
    public ImageSource? Icon { get; init; }

    /// <summary>What the X says to a screen reader.</summary>
    public string CloseName { get; init; } = "";

    /// <summary>Its name changes with what is in it: a browser's, with every page.</summary>
    public string Title
    {
        get => _title;
        set { if (_title != value) { _title = value; Changed(nameof(Title)); } }
    }

    /// <summary>It is minimized and Windows kept no picture of it: the app's icon goes in its place, saying so.</summary>
    public bool HasNoPicture { get; set; }
    public string NoPictureText { get; init; } = "";
    public bool HasPicture => !HasNoPicture;

    /// <summary>How wide the card is, and how big what the window shows in it. Set before it is laid out.</summary>
    public double Width { get; set; }
    public double PictureWidth { get; set; }
    public double PictureHeight { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
