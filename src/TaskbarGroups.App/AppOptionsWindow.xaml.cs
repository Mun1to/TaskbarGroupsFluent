using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using TaskbarGroups.App.Helpers;
using TaskbarGroups.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace TaskbarGroups.App;

/// <summary>
/// The per-app settings inside a group: the name shown in the panel, its icon,
/// and how a program is started: its arguments, the folder it works in, the size
/// its window opens at, and whether it starts as administrator. Works on the <see cref="ProgramShortcut"/> it is given, and
/// only writes to it when the user saves.
/// </summary>
public partial class AppOptionsWindow : FluentWindow
{
    private readonly ProgramShortcut _shortcut;
    private readonly string _defaultName;
    private readonly bool _ready;

    // The icon picked here, kept as ProgramShortcut.CustomIcon keeps it, or null
    // for the app's own.
    private string? _customIcon;

    // The browser web app the program and its arguments start (issue #15), looked
    // up again only when the arguments name another one.
    private string? _webAppKey;
    private WebApp? _webApp;
    private string? _webAppName;

    public AppOptionsWindow(ProgramShortcut shortcut, ImageSource? icon, string defaultName)
    {
        InitializeComponent();
        Helpers.AppTheme.Watch(this);
        MaxHeight = SystemParameters.WorkArea.Height;
        _shortcut = shortcut;
        _defaultName = defaultName;
        _customIcon = shortcut.CustomIcon;

        AppIcon.Source = icon;
        AppTitle.Text = defaultName;
        NameBox.Text = shortcut.name ?? "";
        NameBox.PlaceholderText = defaultName;

        // Store apps and web or game links only open through Windows, and folders
        // just open, so none takes arguments or an elevated start. Rather than
        // offer switches that would do nothing, say so. A desktop app picked from
        // the app list does take them: the panel then starts it through its Start
        // menu shortcut.
        bool program = !shortcut.IsGroup && !Directory.Exists(shortcut.FilePath)
            && (!shortcut.isWindowsApp || AppCatalog.DesktopLaunchPath(shortcut.FilePath) is not null);
        ProgramOnly.Visibility = program ? Visibility.Visible : Visibility.Collapsed;
        NotForThisKind.Visibility = program ? Visibility.Collapsed : Visibility.Visible;
        ArgsBox.Text = shortcut.Arguments ?? "";
        StartInBox.Text = shortcut.StartIn ?? "";
        WindowBox.SelectedIndex = Math.Max(0, Array.IndexOf(WindowSizes, shortcut.OpensAs));
        AdminToggle.IsChecked = shortcut.RunAsAdmin;

        // A separator only has its title, and with none it is just the line.
        if (shortcut.IsSeparator)
        {
            NameBox.PlaceholderText = Helpers.Loc.Get("Loc_AppOpt_SeparatorPlaceholder");
            NameHint.Text = Helpers.Loc.Get("Loc_AppOpt_SeparatorHint");
            ProgramOnly.Visibility = Visibility.Collapsed;
            NotForThisKind.Visibility = Visibility.Collapsed;
            IconSection.Visibility = Visibility.Collapsed;
        }

        LookForWebApp(refreshIcon: false);
        UpdateIconButtons();
        _ready = true;
    }

    // In the order of the list. The first is as the program likes, which is not written down.
    private static readonly string?[] WindowSizes = { null, WindowSize.Minimized, WindowSize.Maximized };

    private void PickStartIn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = Loc.Get("Loc_Editor_PickFolder") };
        string now = ProgramStart.FolderAsked(StartInBox.Text);
        if (now.Length == 0) now = ProgramStart.FolderOf(_shortcut.FilePath);
        if (now.Length > 0) dialog.InitialDirectory = now;
        if (dialog.ShowDialog(this) == true) StartInBox.Text = dialog.FolderName;
    }

    // With a folder that is not there the program starts in its own, without a word, so it
    // is said here. Looked at on another thread: the drive may be asleep, or gone.
    private async void StartInBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        string typed = StartInBox.Text ?? "";
        bool there = typed.Trim().Length == 0;
        if (!there)
        {
            await Task.Delay(400);
            if (typed != StartInBox.Text) return;
            there = await Task.Run(() => Directory.Exists(ProgramStart.FolderAsked(typed)));
            if (typed != StartInBox.Text) return;
        }
        StartInHint.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, there ? "Loc_AppOpt_StartInHint" : "Loc_AppOpt_StartInMissing");
        StartInHint.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, there ? "TextFillColorSecondaryBrush" : "SystemFillColorCautionBrush");
    }

    private string CurrentArguments()
        => ProgramOnly.Visibility == Visibility.Visible ? (ArgsBox.Text ?? "").Trim() : (_shortcut.Arguments ?? "");

    private void ArgsBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_ready) LookForWebApp(refreshIcon: true);
    }

    /// <summary>
    /// A browser's launcher with a web app's id, typed or pasted into the
    /// arguments, is that web app: the title and the name it gets without one of
    /// its own become the app's, and so does the icon unless one was picked. The
    /// launcher's own name, which a program picked with Browse… starts with, is
    /// cleared so the app's shows instead.
    /// </summary>
    private void LookForWebApp(bool refreshIcon)
    {
        if (_shortcut.IsSeparator || _shortcut.IsGroup || _shortcut.isWindowsApp) return;

        WebApp? app = WebApps.Parse(_shortcut.FilePath, CurrentArguments())
                      ?? WebApps.FromShortcut(_shortcut.FilePath);
        string? key = app?.Key;
        if (key == _webAppKey) return;

        _webAppKey = key;
        _webApp = app;
        _webAppName = app?.Name;
        ShowWebAppName();
        if (app is not null && app.Name is null && key is not null) FindWebAppName(app, key);

        if (refreshIcon && _customIcon is null)
            AppIcon.Source = AutomaticIcon();
    }

    // The name may have to be looked for through every shortcut in the Start menu,
    // which can take seconds the first time, so the window does not wait for it.
    private async void FindWebAppName(WebApp app, string key)
    {
        string? name = null;
        try { name = await Task.Run(() => WebApps.FindName(app)); }
        catch { }
        if (name is null || _webAppKey != key) return;
        _webAppName = name;
        ShowWebAppName();
    }

    private void ShowWebAppName()
    {
        if (_webAppName is not null)
        {
            string own = Path.GetFileNameWithoutExtension(_shortcut.FilePath);
            if (string.Equals((NameBox.Text ?? "").Trim(), own, StringComparison.OrdinalIgnoreCase))
                NameBox.Text = "";
        }
        string shown = _webAppName ?? _defaultName;
        AppTitle.Text = shown;
        NameBox.PlaceholderText = shown;
    }

    // What the entry wears without a picked icon, with the arguments as they are now.
    private ImageSource? AutomaticIcon()
    {
        var probe = new ProgramShortcut
        {
            FilePath = _shortcut.FilePath,
            isWindowsApp = _shortcut.isWindowsApp,
            Arguments = CurrentArguments()
        };
        try
        {
            using var image = Category.ResolveShortcutImage(probe);
            return image.ToImageSource();
        }
        catch { return null; }
    }

    private void UpdateIconButtons()
        => AutoIconButton.Visibility = _customIcon is null ? Visibility.Collapsed : Visibility.Visible;

    private void PickIcon_Click(object sender, RoutedEventArgs e)
    {
        using var picture = IconFile.Pick(this, Loc.Get("Loc_AppOpt_PickIconTitle"), PickedIcon.StoredSize, out bool unreadable);
        if (unreadable) ShowError(Loc.Get("Loc_AppOpt_IconLoadFail"));
        if (picture is null) return;
        _customIcon = PickedIcon.Encode(picture);
        AppIcon.Source = picture.ToImageSource();
        UpdateIconButtons();
    }

    private void AutoIcon_Click(object sender, RoutedEventArgs e)
    {
        _customIcon = null;
        AppIcon.Source = AutomaticIcon();
        UpdateIconButtons();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string name = (NameBox.Text ?? "").Trim();
        // A web app is saved under its own name, so the panel shows it at once
        // without looking for it in the browser's files.
        if (name.Length == 0 && _webApp is not null)
            name = _webAppName ?? WebApps.FindName(_webApp) ?? "";
        _shortcut.name = name;
        if (!_shortcut.IsSeparator) _shortcut.CustomIcon = _customIcon;
        if (ProgramOnly.Visibility == Visibility.Visible)
        {
            _shortcut.Arguments = (ArgsBox.Text ?? "").Trim();
            string folder = (StartInBox.Text ?? "").Trim();
            _shortcut.StartIn = folder.Length > 0 ? folder : null;
            _shortcut.OpensAs = WindowSizes[Math.Max(0, WindowBox.SelectedIndex)];
            _shortcut.RunAsAdmin = AdminToggle.IsChecked == true;
        }
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ShowError(string message)
        => _ = new Wpf.Ui.Controls.MessageBox
        {
            Title = Loc.Get("Loc_Common_Attention"),
            Content = message,
            CloseButtonText = Loc.Get("Loc_Common_Understood")
        }.ShowDialogAsync();
}
