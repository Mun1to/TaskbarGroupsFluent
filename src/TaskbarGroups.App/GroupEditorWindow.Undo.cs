using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using TaskbarGroups.App.Models;
using TaskbarGroups.Core;
using DrawingImage = System.Drawing.Image;

namespace TaskbarGroups.App;

/// <summary>Undo and redo, with Ctrl+Z and Ctrl+Y or the two buttons by Cancel and Save.</summary>
public partial class GroupEditorWindow
{
    /// <summary>All that the editor holds. An entry of the list is never changed, only put in place of another.</summary>
    private sealed record EditorState(
        string Name, ShortcutEntry[] Apps, DrawingImage? Icon, string Letters, bool GridIcon, bool IconFromFolder, bool ShowsFolder, string Folder,
        string Layout, int Columns, int IconSize, int TextSize, int Look, bool Labels, bool Header, int HeaderAt, bool InTray)
    {
        public static bool Same(EditorState a, EditorState b) => a.Apps.SequenceEqual(b.Apps) && a with { Apps = b.Apps } == b;

        /// <summary>Only the name changed both times: one go at typing it.</summary>
        public static bool StillTyping(EditorState before, EditorState last, EditorState now)
            => Same(before with { Name = now.Name }, now) && Same(last with { Name = now.Name }, now);
    }

    private readonly EditHistory<EditorState> _history;
    private bool _noting;

    private EditorState Now() => new(
        NameTextBox.Text ?? "", _shortcuts.ToArray(), _groupImage, _iconLetters, _gridIcon, _iconFromFolder, FolderMode, _folderSource,
        SelectedLayout(), ColumnsCombo.SelectedIndex, IconSizeCombo.SelectedIndex, TextSizeCombo.SelectedIndex, LookCombo.SelectedIndex,
        LabelsToggle.IsChecked == true, HeaderToggle.IsChecked == true, HeaderPositionCombo.SelectedIndex, TrayToggle.IsChecked == true);

    // Later, once all that one thing the user did has changed is in: picking a folder gives
    // the group its name, its icon and what is in it, and is one step back.
    private void NoteChange()
    {
        if (_loadingPanel || _noting) return;
        _noting = true;
        Dispatcher.BeginInvoke(NoteNow, DispatcherPriority.Background);
    }

    private void NoteNow()
    {
        if (!_noting) return;
        _noting = false;
        _history.Note(Now());
        UndoButton.IsEnabled = _history.CanUndo;
        RedoButton.IsEnabled = _history.CanRedo;
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => GoBack(forward: false);
    private void Redo_Click(object sender, RoutedEventArgs e) => GoBack(forward: true);

    // Before the name's own box sees it, which would only undo what was typed there.
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        bool shift = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if (e.Key is Key.Z or Key.Y && (shift || Keyboard.Modifiers == ModifierKeys.Control) && !(shift && e.Key == Key.Y))
        {
            GoBack(forward: shift || e.Key == Key.Y);
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    private void GoBack(bool forward)
    {
        NoteNow();
        EditorState was = _history.Now;
        if ((forward ? _history.Redo() : _history.Undo()) is { } state) Restore(state, was);
        UndoButton.IsEnabled = _history.CanUndo;
        RedoButton.IsEnabled = _history.CanRedo;
    }

    private void Restore(EditorState state, EditorState was)
    {
        // As when a group is opened: no preview, and nothing noted, until all of it is in.
        _loadingPanel = true;
        // Its icon comes back as it was, not made again from the apps.
        _gridIcon = false;
        try
        {
            if (NameTextBox.Text != state.Name)
            {
                NameTextBox.Text = state.Name;
                NameTextBox.CaretIndex = state.Name.Length;
            }
            if (!state.Apps.SequenceEqual(was.Apps)) SetApps(state.Apps);
            if (state.Folder != was.Folder) ShowFolderAsSaved(state.Folder);
            (state.ShowsFolder ? SourceFolderRadio : SourceAppsRadio).IsChecked = true;

            (state.Layout switch
            {
                PanelLayouts.Row => LayoutRowRadio,
                PanelLayouts.Column => LayoutColumnRadio,
                PanelLayouts.List => LayoutListRadio,
                _ => LayoutGridRadio
            }).IsChecked = true;
            ColumnsCombo.SelectedIndex = state.Columns;
            IconSizeCombo.SelectedIndex = state.IconSize;
            TextSizeCombo.SelectedIndex = state.TextSize;
            LookCombo.SelectedIndex = state.Look;
            LabelsToggle.IsChecked = state.Labels;
            HeaderToggle.IsChecked = state.Header;
            HeaderPositionCombo.SelectedIndex = state.HeaderAt;
            TrayToggle.IsChecked = state.InTray;

            _iconFromFolder = state.IconFromFolder;
            ShowIcon(state.Icon, state.Letters);
            _gridIcon = state.GridIcon;
        }
        finally { _loadingPanel = false; }
        UpdatePreview();
        ShowWhatChanged(state, was);
    }

    /// <summary>Scrolls to what came back, which can be far from what the user is looking at.</summary>
    private void ShowWhatChanged(EditorState now, EditorState was)
    {
        FrameworkElement place = PreviewPanel;
        if (now.Name != was.Name) place = NameTextBox;
        else if (now.ShowsFolder != was.ShowsFolder || now.Folder != was.Folder) place = SourceAppsRadio;
        else if (!now.Apps.SequenceEqual(was.Apps))
        {
            ShortcutsItemsControl.UpdateLayout();
            int row = now.Apps.Zip(was.Apps).TakeWhile(p => p.First == p.Second).Count();
            place = ShortcutsItemsControl.ItemContainerGenerator.ContainerFromIndex(System.Math.Min(row, now.Apps.Length - 1)) as FrameworkElement
                ?? SourceAppsRadio;
        }
        else if (now.Icon != was.Icon) place = NameTextBox;
        else if (now.InTray != was.InTray) place = TrayToggle;
        place.BringIntoView();
    }
}
