using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarGroups.App.Helpers;
using TaskbarGroups.Core;
using Wpf.Ui.Controls;

namespace TaskbarGroups.App;

/// <summary>Makes a group's icon out of a few letters on a colour, seen as it will look on the taskbar.</summary>
public partial class LettersIconWindow : FluentWindow
{
    // After the colour of Windows, in the order of the names in Loc_Letters_Colors.
    private static readonly int[] Colours = { 0x0067C0, 0x038387, 0x107C10, 0xF7B500, 0xCA5010, 0xC42B1C, 0xBF0077, 0x7A3E9D, 0x7A5C45, 0x4A5459 };

    private Color _back;
    private string _colour = "";

    /// <summary>The icon, or null if the user cancelled.</summary>
    public System.Drawing.Image? Result { get; private set; }

    /// <summary>What it was made of, to open this window with it another time: see <see cref="Category.IconLetters"/>.</summary>
    public string Letters { get; private set; } = "";

    public LettersIconWindow(string groupName, string letters)
    {
        InitializeComponent();
        AppTheme.Watch(this);

        // The box takes more than the icon does: a word in Chinese is typed in our letters first.
        LettersBox.MaxLength = 24;
        string[] before = letters.Split(':', 2);
        string[] names = Loc.Get("Loc_Letters_Colors").Split('|');
        var accent = WindowsAccent.Shade(0);
        for (int i = 0; i <= Colours.Length; i++)
        {
            Color colour = i == 0 ? Color.FromRgb(accent.R, accent.G, accent.B)
                : Color.FromRgb((byte)(Colours[i - 1] >> 16), (byte)(Colours[i - 1] >> 8), (byte)Colours[i - 1]);
            // Windows' own is often one of these, or as good as one: once is enough.
            if (i > 0 && Math.Abs(colour.R - accent.R) + Math.Abs(colour.G - accent.G) + Math.Abs(colour.B - accent.B) < 60) continue;
            var swatch = new RadioButton { Style = (Style)Resources["Swatch"], Background = new SolidColorBrush(colour), ToolTip = names[i] };
            System.Windows.Automation.AutomationProperties.SetName(swatch, names[i]);
            string code = i == 0 ? "" : Colours[i - 1].ToString("X6");
            swatch.Checked += (_, _) => { _back = colour; _colour = code; Show(LettersBox.Text); };
            Swatches.Children.Add(swatch);
            if (i == 0 || code == before[0]) swatch.IsChecked = true;
        }
        string had = before.Length > 1 ? GroupLetters.Cut(before[1]) : "";
        LettersBox.Text = had.Length > 0 ? had : GroupLetters.For(groupName);
        Show(LettersBox.Text);
        LettersBox.TextChanged += (_, _) => Show(LettersBox.Text);
        Loaded += (_, _) => { LettersBox.Focus(); LettersBox.SelectAll(); };
    }

    private void Show(string text)
    {
        text = GroupLetters.Cut(text);
        BigPreview.Source = LettersIcon.Draw(text, _back, 256);
        TaskbarPreview.Source = LettersIcon.Draw(text, _back, 96);
        ApplyButton.IsEnabled = text.Length > 0;
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        string text = GroupLetters.Cut(LettersBox.Text);
        Result = LettersIcon.Make(text, _back, 256);
        Letters = _colour + ":" + text;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
