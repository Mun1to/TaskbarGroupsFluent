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

    /// <summary>The icon, or null if the user cancelled.</summary>
    public System.Drawing.Image? Result { get; private set; }

    public LettersIconWindow(string groupName)
    {
        InitializeComponent();
        AppTheme.Watch(this);

        LettersBox.MaxLength = GroupLetters.Longest;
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
            swatch.Checked += (_, _) => { _back = colour; Show(LettersBox.Text); };
            Swatches.Children.Add(swatch);
        }
        LettersBox.Text = GroupLetters.For(groupName);
        ((RadioButton)Swatches.Children[0]).IsChecked = true;
        LettersBox.TextChanged += (_, _) => Show(LettersBox.Text);
        Loaded += (_, _) => { LettersBox.Focus(); LettersBox.SelectAll(); };
    }

    private void Show(string text)
    {
        BigPreview.Source = LettersIcon.Draw(text, _back, 256);
        TaskbarPreview.Source = LettersIcon.Draw(text, _back, 96);
        ApplyButton.IsEnabled = !string.IsNullOrWhiteSpace(text);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        Result = LettersIcon.Make(LettersBox.Text, _back, 256);
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
