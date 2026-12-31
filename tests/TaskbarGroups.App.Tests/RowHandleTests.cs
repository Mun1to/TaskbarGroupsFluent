using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TaskbarGroups.App;
using TaskbarGroups.Core;
using Xunit;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;

// Issue #52: the apps of a group could be ordered by dragging their row, and nothing on
// the screen said so.
public class RowHandleTests
{
    [Fact]
    public void EveryRowHasAHandleThatPicksItUp()
    {
        Exception failure = null;
        var ui = new Thread(() => { try { OpenTheEditor(); } catch (Exception e) { failure = e; } });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        Assert.True(ui.Join(TimeSpan.FromMinutes(2)), "The editor never opened.");
        Assert.True(failure is null, failure?.ToString());
    }

    private static void OpenTheEditor()
    {
        // Settings and groups of its own, never those of whoever runs this.
        string home = AppContext.BaseDirectory;
        File.WriteAllText(Path.Combine(home, "Settings.xml"),
            "<?xml version=\"1.0\"?><Setting><portableMode>true</portableMode><theme>dark</theme><language>en</language></Setting>");
        Environment.SetEnvironmentVariable("TBGF_PINNED_DIR", Directory.CreateDirectory(Path.Combine(home, "pins")).FullName);
        Assert.StartsWith(home.TrimEnd('\\'), Paths.ConfigPath);

        // Not the app itself, which on starting would talk to an installed copy.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = Wpf.Ui.Appearance.ApplicationTheme.Dark });
        app.Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/TaskbarGroups.App;component/Localization/Strings.en.xaml", UriKind.Relative)
        });
        foreach (string converter in new[] { "NullToVisibilityConverter", "NonSeparatorToVisibilityConverter" })
            app.Resources[converter] = Activator.CreateInstance(
                typeof(GroupEditorWindow).Assembly.GetType("TaskbarGroups.App.Converters." + converter, true));

        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var group = new Category
        {
            Name = "Work",
            ShortcutList = new List<ProgramShortcut>
            {
                new() { FilePath = Path.Combine(windows, "regedit.exe"), name = "Registry" },
                ProgramShortcut.ForSeparator("More"),
                new() { FilePath = Path.Combine(windows, "notepad.exe"), name = "Notepad" },
            }
        };
        using (var icon = new Bitmap(256, 256)) group.CreateConfig(icon);

        // Off every screen, and without taking the focus.
        var editor = new GroupEditorWindow(new Category(Path.Combine(Paths.ConfigPath, "Work")))
        {
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000,
            ShowActivated = false, ShowInTaskbar = false
        };
        editor.Show();
        editor.UpdateLayout();

        var list = (ItemsControl)editor.FindName("ShortcutsItemsControl");
        Assert.Equal(3, list.Items.Count);
        FieldInfo pressed = typeof(GroupEditorWindow).GetField("_pressed", BindingFlags.Instance | BindingFlags.NonPublic);
        for (int i = 0; i < list.Items.Count; i++)
        {
            var row = (FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(i);
            var handle = Inside<Border>(row).Single(b => b.Name == "DragHandle");
            var picture = Inside<Image>(row).First();

            Assert.True(handle.TranslatePoint(default, row).X + handle.ActualWidth <= picture.TranslatePoint(default, row).X,
                "The handle is not on the left of the row.");
            Assert.Equal(Cursors.SizeAll, handle.Cursor);
            Assert.Equal("Drag to reorder", handle.ToolTip);

            // Its empty part takes the pointer too, not only the dots.
            DependencyObject under = VisualTreeHelper.HitTest(row, handle.TranslatePoint(new Point(2, 2), row))?.VisualHit;
            Assert.Same(handle, under);

            pressed.SetValue(editor, null);
            handle.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            {
                RoutedEvent = UIElement.PreviewMouseDownEvent
            });
            Assert.Same(list.Items[i], pressed.GetValue(editor));
        }

        editor.Close();
        app.Shutdown();
    }

    private static IEnumerable<T> Inside<T>(DependencyObject of) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(of); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(of, i);
            if (child is T one) yield return one;
            foreach (T more in Inside<T>(child)) yield return more;
        }
    }
}
