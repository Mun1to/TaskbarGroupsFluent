using System;
using System.Collections.Generic;
using TaskbarGroups.Core;

namespace TaskbarGroups.Background.Helpers;

/// <summary>
/// What "Open all" does with a group: whatever is open already comes to the front, and
/// only the rest is started, so that asking for the whole set twice does not leave two
/// of everything.
/// </summary>
internal sealed class OpenAll
{
    /// <summary>How many programs are started without asking first.</summary>
    public const int WithoutAsking = 8;

    private readonly List<(ProgramShortcut Entry, IntPtr Window)> _open = new();
    private readonly List<ProgramShortcut> _closed = new();

    public OpenAll(IEnumerable<ProgramShortcut>? entries, RunningPrograms running)
    {
        var groups = new List<ProgramShortcut>();
        foreach (var entry in entries ?? [])
        {
            if (entry.IsSeparator) continue;
            if (entry.IsGroup) { groups.Add(entry); continue; }
            IntPtr window = running.WindowInsteadOf(entry);
            if (window == IntPtr.Zero) _closed.Add(entry);
            else _open.Add((entry, window));
        }
        // A group inside this one opens a panel of its own, which ends the one there was
        // and whatever that had left to start. So it goes last.
        _closed.AddRange(groups);
    }

    /// <summary>How many of them are not open yet.</summary>
    public int ToStart => _closed.Count;

    /// <summary>What to ask: with some of them open, only the others are in question.</summary>
    public string Question => _open.Count > 0 ? ItemMenu.OpenTheOthers(ToStart) : ItemMenu.OpenSoMany(ToStart);

    /// <summary>So many at once can keep the PC busy for a while, and the button is easy to press by mistake.</summary>
    public bool Asks => ToStart > WithoutAsking;

    /// <summary>
    /// Does it. The windows first, and from the last one to the first, which is left on top
    /// of the others; what is started comes up over them. <paramref name="show"/> says
    /// whether the window came, and what it belongs to is started if it did not.
    /// </summary>
    public void Run(Action<ProgramShortcut> start, Func<ProgramShortcut, IntPtr, bool> show)
    {
        var gone = new List<ProgramShortcut>();
        for (int i = _open.Count - 1; i >= 0; i--)
            if (!show(_open[i].Entry, _open[i].Window)) gone.Insert(0, _open[i].Entry);

        gone.ForEach(start);
        _closed.ForEach(start);
    }
}
