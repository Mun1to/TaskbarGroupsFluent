using System.Windows;
using System.Windows.Controls;
using TaskbarGroups.App.Helpers;
using TaskbarGroups.Core;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using MessageBox = Wpf.Ui.Controls.MessageBox;

namespace TaskbarGroups.App;

/// <summary>
/// Application settings. Hover-to-open needs more than a stored flag: it runs as a
/// resident process, so the switch starts and stops it and registers it to run at
/// sign-in. What only changes the panel is just stored, and every panel reads it as it shows.
/// </summary>
public partial class SettingsWindow : FluentWindow
{
    private bool _loading = true;

    public SettingsWindow()
    {
        InitializeComponent();
        AppTheme.Watch(this);

        foreach (var choice in HoverDelay.Choices) DelayBox.Items.Add(Loc.Get(choice.Name));

        HoverToggle.IsChecked = Settings.settingInfo.hoverToOpen;
        InstantToggle.IsChecked = Settings.settingInfo.instantOpen;
        TrayIconToggle.IsChecked = !Settings.settingInfo.hideTrayIcon;
        DelayBox.SelectedIndex = HoverDelay.Closest(Settings.settingInfo.hoverDelayMs);
        LookBox.Items.Add(Loc.Get("Loc_Look_Glass"));
        LookBox.Items.Add(Loc.Get("Loc_Look_Solid"));
        LookBox.Items.Add(Loc.Get("Loc_Look_Accent"));
        LookBox.SelectedIndex = System.Array.IndexOf(PanelLooks.All, PanelLooks.Of(null));
        AnimationBox.Items.Add(Loc.Get("Loc_Settings_AnimateNone"));
        AnimationBox.Items.Add(Loc.Get("Loc_Settings_AnimatePeek"));
        AnimationBox.Items.Add(Loc.Get("Loc_Settings_AnimateRise"));
        AnimationBox.SelectedIndex = System.Math.Max(0,
            System.Array.IndexOf(PanelAnimation.All, Settings.settingInfo.panelAnimation));
        IconAnimationBox.Items.Add(Loc.Get("Loc_Settings_AnimateNone"));
        IconAnimationBox.Items.Add(Loc.Get("Loc_Settings_IconsTogether"));
        IconAnimationBox.Items.Add(Loc.Get("Loc_Settings_IconsInTurn"));
        IconAnimationBox.SelectedIndex = System.Math.Max(0,
            System.Array.IndexOf(IconAnimation.All, Settings.settingInfo.iconAnimation));
        RunningToggle.IsChecked = Settings.settingInfo.showRunning;
        PreviewsToggle.IsChecked = Settings.settingInfo.windowPreviews;
        MenuBox.Items.Add(Loc.Get("Loc_Settings_MenuWindows"));
        MenuBox.Items.Add(Loc.Get("Loc_Settings_MenuModern"));
        MenuBox.SelectedIndex = System.Math.Max(0,
            System.Array.IndexOf(ProgramMenu.All, Settings.settingInfo.programMenu));

        UpdatesToggle.IsChecked = Settings.settingInfo.checkUpdatesOnStart;

        UpdateHoverUi();

        _loading = false;
    }

    private async void HoverToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        bool wanted = HoverToggle.IsChecked == true;
        bool ok = HoverService.Apply(wanted);

        // The only way this fails is the watcher's executable not being there,
        // which happens when the app runs from a build tree. Say so instead of
        // leaving a switch that looks on while nothing is watching.
        if (wanted && !ok)
        {
            _loading = true;
            HoverToggle.IsChecked = false;
            _loading = false;

            await new MessageBox
            {
                Title = Loc.Get("Loc_Settings_Title"),
                Content = Loc.Get("Loc_Settings_HoverMissing"),
                CloseButtonText = Loc.Get("Loc_Common_Close")
            }.ShowDialogAsync();
        }

        UpdateHoverUi();
    }

    // Same program as hover-to-open, so the same way of failing and of saying so.
    private async void InstantToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        bool wanted = InstantToggle.IsChecked == true;
        if (HoverService.ApplyInstantOpen(wanted) || !wanted) return;

        _loading = true;
        InstantToggle.IsChecked = false;
        _loading = false;

        await new MessageBox
        {
            Title = Loc.Get("Loc_Settings_Title"),
            Content = Loc.Get("Loc_Settings_HoverMissing"),
            CloseButtonText = Loc.Get("Loc_Common_Close")
        }.ShowDialogAsync();
    }

    private void DelayBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        int index = DelayBox.SelectedIndex;
        if (index < 0 || index >= HoverDelay.Choices.Length) return;

        Settings.settingInfo.hoverDelayMs = HoverDelay.Choices[index].Ms;
        Settings.writeXML();

        // A running watcher sees the file change and picks the new delay up itself,
        // so nothing is stopped here. This used to stop and start it, and losing
        // that race left the setting switched on with nothing watching: a killed
        // process is still listed for a few milliseconds, long enough for the start
        // to decide one was already running. Start() alone is a no-op when it is,
        // and revives it if it somehow died.
        if (Settings.settingInfo.hoverToOpen) HoverService.Start();
    }

    // Only stored: every panel reads it as it shows, the warm one included.
    private void LookBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LookBox.SelectedIndex < 0) return;

        Settings.settingInfo.panelLook = PanelLooks.All[LookBox.SelectedIndex];
        Settings.writeXML();
    }

    private void AnimationBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        int index = AnimationBox.SelectedIndex;
        if (index < 0 || index >= PanelAnimation.All.Length) return;

        Settings.settingInfo.panelAnimation = PanelAnimation.All[index];
        Settings.writeXML();
    }

    private void IconAnimationBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        int index = IconAnimationBox.SelectedIndex;
        if (index < 0 || index >= IconAnimation.All.Length) return;

        Settings.settingInfo.iconAnimation = IconAnimation.All[index];
        Settings.writeXML();
    }

    private void RunningToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        Settings.settingInfo.showRunning = RunningToggle.IsChecked == true;
        Settings.writeXML();
    }

    private void PreviewsToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        Settings.settingInfo.windowPreviews = PreviewsToggle.IsChecked == true;
        Settings.writeXML();
    }

    private void MenuBox_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;

        int index = MenuBox.SelectedIndex;
        if (index < 0 || index >= ProgramMenu.All.Length) return;

        Settings.settingInfo.programMenu = ProgramMenu.All[index];
        Settings.writeXML();
    }

    // Only stored: the program by the clock sees the file change and shows or
    // hides its icon itself, without being restarted.
    private void TrayIconToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        Settings.settingInfo.hideTrayIcon = TrayIconToggle.IsChecked != true;
        Settings.writeXML();
        UpdateHoverUi();
    }

    private void UpdateHoverUi()
    {
        bool on = HoverToggle.IsChecked == true;
        DelayCard.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        // It points at the icon by the clock, so not while the icon is hidden.
        HoverNotice.IsOpen = on && TrayIconToggle.IsChecked == true;
    }

    // Only stored: the main window reads it the next time the app opens.
    private void UpdatesToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        Settings.settingInfo.checkUpdatesOnStart = UpdatesToggle.IsChecked == true;
        Settings.writeXML();
    }

    // The version the last look found, if any: the button then installs it.
    private string _available = "";

    private async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (Owner is not MainWindow main) return;

        if (_available.Length > 0)
        {
            await main.UpdateNowAsync();
            return;
        }

        CheckNowButton.IsEnabled = false;
        CheckRing.Visibility = Visibility.Visible;
        UpdateStatusText.Text = "";
        try
        {
            var (status, available) = await main.CheckNowAsync();
            _available = available;
            UpdateStatusText.Text = status;
            WhatsNewButton.Visibility = available.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (available.Length > 0)
            {
                CheckNowButton.Content = Loc.Get("Loc_Update_Now");
                CheckNowButton.Appearance = ControlAppearance.Primary;
            }
        }
        finally
        {
            CheckRing.Visibility = Visibility.Collapsed;
            CheckNowButton.IsEnabled = true;
        }
    }

    private void WhatsNew_Click(object sender, RoutedEventArgs e) => MainWindow.OpenReleaseNotes(_available);

    private void Support_Click(object sender, RoutedEventArgs e) => SupportLink.Open();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
