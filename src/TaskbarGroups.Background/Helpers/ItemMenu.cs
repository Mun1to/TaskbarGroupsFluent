using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// The app's own menu for a program of the panel, in the look of Windows 11's: the few
/// things asked of a program there, and "Show more options" for the menu Windows makes
/// (issue #37). Windows' new menu itself is not open to other apps, see
/// <see cref="ShellContextMenu"/>.
/// </summary>
internal static class ItemMenu
{
    /// <summary>
    /// One line of the menu; with nothing to run, what the menu is about. A null in the list
    /// is the line that splits it.
    /// </summary>
    internal sealed record Line(string Glyph, string Text, Action? Run);

    /// <summary>
    /// Whether to show it: when the user picked it, and not with Shift held, which goes
    /// straight to Windows' menu as it does in File Explorer.
    /// </summary>
    public static bool Wanted
        => Settings.settingInfo?.programMenu == ProgramMenu.Modern
            && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0;

    /// <summary>For tests only: told of each menu before it opens, so that none is seen.</summary>
    internal static Action<ContextMenu>? Built { get; set; }

    /// <summary>The menu, not open yet. <paramref name="picked"/> is told what to run.</summary>
    public static ContextMenu Build(FrameworkElement owner, IReadOnlyList<Line?> lines, bool dark, Action<Action> picked)
    {
        ContextMenu menu = Empty(owner, "ItemMenu", dark);
        foreach (Line? line in lines)
        {
            if (line is null)
            {
                menu.Items.Add(new Separator { Style = (Style)owner.FindResource("ItemMenuSeparator") });
                continue;
            }
            var item = new MenuItem { Header = line.Text, Tag = line.Glyph, Style = (Style)owner.FindResource("ItemMenuLine") };
            if (line.Run is { } run) item.Click += (_, _) => picked(run);
            else
            {
                item.IsEnabled = false;
                item.Style = (Style)owner.FindResource("ItemMenuTitle");
            }
            menu.Items.Add(item);
        }
        Built?.Invoke(menu);
        return menu;
    }

    /// <summary>
    /// A question and its two answers, not open yet. It comes and goes as the menu does, so
    /// it takes nobody's place, and going anywhere else leaves it without an answer.
    /// </summary>
    public static ContextMenu Ask(FrameworkElement owner, string question, string yes, string no, bool dark, Action<bool> answered)
    {
        ContextMenu menu = Empty(owner, "ItemQuestion", dark);
        // Clear of the panel behind it, which is as dark.
        if (dark)
        {
            menu.Resources["MenuBackBrush"] = Brush(0xFF383838);
            menu.Resources["MenuEdgeBrush"] = Brush(0xFF565656);
        }
        var accent = WindowsAccent.Shade(dark ? 2 : -1);
        menu.Resources["MenuYesBrush"] = Brush(0xFF000000 | (uint)(accent.R << 16 | accent.G << 8 | accent.B));
        menu.Resources["MenuYesTextBrush"] = Brush(dark ? 0xFF000000 : 0xFFFFFFFF);
        menu.Resources["MenuNoBrush"] = Brush(dark ? 0xFF484848 : 0xFFFDFDFD);
        menu.Resources["MenuNoEdgeBrush"] = Brush(dark ? 0xFF565656 : 0xFFD0D0D0);

        menu.Items.Add(new MenuItem { Header = question, Style = (Style)owner.FindResource("ItemQuestionText"), IsEnabled = false });
        foreach (bool answer in new[] { true, false })
        {
            var item = new MenuItem { Header = answer ? yes : no, Style = (Style)owner.FindResource(answer ? "ItemQuestionYes" : "ItemQuestionNo") };
            item.Click += (_, _) => answered(answer);
            menu.Items.Add(item);
        }
        Built?.Invoke(menu);
        return menu;
    }

    private static ContextMenu Empty(FrameworkElement owner, string style, bool dark)
    {
        var menu = new ContextMenu();
        // It lives in a window of its own, where the panel's resources don't reach.
        menu.Resources["MenuBackBrush"] = Brush(dark ? 0xFF2C2C2C : 0xFFF9F9F9);
        menu.Resources["MenuEdgeBrush"] = Brush(dark ? 0xFF454545 : 0xFFD6D6D6);
        menu.Resources["MenuTextBrush"] = Brush(dark ? 0xFFFFFFFF : 0xFF1A1A1A);
        menu.Resources["MenuGlyphBrush"] = Brush(dark ? 0xFFDADADA : 0xFF404040);
        menu.Resources["MenuHotBrush"] = Brush(dark ? 0xFF3A3A3A : 0xFFEAEAEA);
        menu.Resources["MenuLineBrush"] = Brush(dark ? 0xFF404040 : 0xFFE3E3E3);
        menu.Resources["MenuCorner"] = new CornerRadius(WindowsVersion.IsWindows11 ? 8 : 0);
        menu.Resources["MenuLineCorner"] = new CornerRadius(WindowsVersion.IsWindows11 ? 4 : 0);
        menu.Style = (Style)owner.FindResource(style);
        return menu;
    }

    private static SolidColorBrush Brush(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    // Segoe Fluent Icons in Windows 11 and Segoe MDL2 Assets in Windows 10: the same code points.
    public const string OpenGlyph = "\uE8A7", AdminGlyph = "\uE7EF", FolderGlyph = "\uE838", RestoreGlyph = "\uE7A7", RemoveGlyph = "\uE74D", MoreGlyph = "\uE712";

    // The words Windows uses for the same things.
    public static string Open => UiPreferences.Say("Open", "Abrir", "Открыть", "打开");
    public static string OpenFolder => UiPreferences.Say("Open the folder", "Abrir la carpeta", "Открыть папку", "打开文件夹");
    public static string RunAsAdmin => UiPreferences.Say("Run as administrator", "Ejecutar como administrador", "Запуск от имени администратора", "以管理员身份运行");
    public static string FileLocation => UiPreferences.Say("Open file location", "Abrir ubicación del archivo", "Расположение файла", "打开文件所在的位置");
    public static string NotFound(string name) => UiPreferences.Say($"“{name}” can't be found", $"No se encuentra «{name}»", $"Не удаётся найти «{name}»", $"找不到“{name}”");
    public static string RemoveFromGroup => UiPreferences.Say("Remove from the group", "Quitar del grupo", "Убрать из группы", "从分组中移除");
    public static string Removed(string name) => UiPreferences.Say($"“{name}” is out of the group", $"«{name}» ya no está en el grupo", $"«{name}» больше не в группе", $"“{name}”已从分组中移除");
    public static string Undo => UiPreferences.Say("Undo", "Deshacer", "Отменить", "撤消");
    public static string NotSaved => UiPreferences.Say("The group could not be saved", "No se ha podido guardar el grupo", "Не удалось сохранить группу", "无法保存分组");
    public static string EmptyGroup => UiPreferences.Say("This group is empty. Add apps from the pencil.", "Este grupo está vacío. Añade apps desde el lápiz.", "Группа пуста. Добавьте приложения, нажав на карандаш.", "此分组为空。请单击铅笔图标添加应用。");
    public static string OpenAll => UiPreferences.Say("Open all", "Abrir todas", "Открыть все", "全部打开");
    public static string OpenSoMany(int count) => UiPreferences.Say($"Open {count} items at once?", $"¿Abrir {count} elementos a la vez?", $"Открыть сразу все ({count})?", $"同时打开 {count} 个项目？");
    public static string OpenTheOthers(int count) => UiPreferences.Say($"Open the other {count}?", $"¿Abrir los {count} que faltan?", $"Открыть остальные ({count})?", $"打开其余 {count} 个？");
    public static string Cancel => UiPreferences.Say("Cancel", "Cancelar", "Отмена", "取消");
    public static string More => UiPreferences.Say("Show more options", "Mostrar más opciones", "Показать дополнительные параметры", "显示更多选项");
}
