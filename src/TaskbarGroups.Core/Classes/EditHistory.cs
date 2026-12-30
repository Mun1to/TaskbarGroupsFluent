#nullable enable annotations

using System;
using System.Collections.Generic;

namespace TaskbarGroups.Core
{
    /// <summary>
    /// The way back, and forward again, through the changes made in an editor. It keeps
    /// what the editor held after each of them, whole, and knows nothing of what that is.
    /// </summary>
    /// <param name="start">What there was before the first change.</param>
    /// <param name="same">Whether two of them hold the same, so that nothing happened.</param>
    /// <param name="goesOn">
    /// Whether the last one only goes on with the change that led to the one before it, like
    /// the next letter of a name: they are undone together. Given the one before that
    /// change, the one it led to and the new one.
    /// </param>
    public sealed class EditHistory<T>(T start, Func<T, T, bool> same, Func<T, T, T, bool>? goesOn = null) where T : class
    {
        /// <summary>More than anybody goes back, and little enough to keep with its pictures.</summary>
        public const int MostSteps = 100;

        private readonly List<T> _steps = [start];
        private int _at;
        private bool _moved = true;

        public T Now => _steps[_at];
        public bool CanUndo => _at > 0;
        public bool CanRedo => _at < _steps.Count - 1;

        /// <summary>Takes in what the editor holds now. False when nothing changed.</summary>
        public bool Note(T now)
        {
            if (same(Now, now)) return false;

            _steps.RemoveRange(_at + 1, _steps.Count - _at - 1);
            // What was gone back to, or forward, is a place of its own: a change made there starts anew.
            if (!_moved && _at > 0 && goesOn?.Invoke(_steps[_at - 1], Now, now) == true) _steps[_at] = now;
            else _steps.Add(now);
            if (_steps.Count > MostSteps + 1) _steps.RemoveAt(0);
            _at = _steps.Count - 1;
            _moved = false;
            return true;
        }

        /// <summary>What there was before the last change, or null if there is none to undo.</summary>
        public T? Undo() => Go(-1);

        /// <summary>What there was before the last undo, or null if there is none to do again.</summary>
        public T? Redo() => Go(1);

        private T? Go(int way)
        {
            if (_at + way < 0 || _at + way >= _steps.Count) return null;
            _at += way;
            _moved = true;
            return Now;
        }
    }
}
