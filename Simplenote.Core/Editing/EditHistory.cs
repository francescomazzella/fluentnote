using Simplenote.Sync.Diff;

namespace Simplenote.Core.Editing
{
    /// <summary>
    /// The editor's undo and redo. A word typed, or a run of deletes, is one step. Steps are kept as text rather than
    /// edits so a change from another device can be merged into each, and undoing doesn't take it back out.
    /// </summary>
    public sealed class EditHistory
    {
        private const int Limit = 1000;

        private readonly List<string> _undo = [];
        private readonly List<string> _redo = [];

        // Where the typing or deleting run still open has got to; null once it's closed
        private int? _runEnd;
        private bool _runDeletes;

        public bool CanUndo => _undo.Count > 0;

        public bool CanRedo => _redo.Count > 0;

        public void Record(string before, string after, int caret)
        {
            if (before == after)
            {
                return;
            }

            _redo.Clear();
            (bool Deletes, int Position, char Character)? single = SingleCharacter(before, after, caret);
            bool continues = single is { } edit && _runEnd is { } end && edit.Deletes == _runDeletes && (edit.Deletes
                ? edit.Position == end || edit.Position == end - 1
                : edit.Position == end && !(char.IsWhiteSpace(before[edit.Position - 1]) && !char.IsWhiteSpace(edit.Character)));

            if (!continues)
            {
                _undo.Add(before);
                if (_undo.Count > Limit)
                {
                    _undo.RemoveAt(0);
                }
            }

            _runEnd = single is { } run ? run.Deletes ? run.Position : run.Position + 1 : null;
            _runDeletes = single is { Deletes: true };
        }

        /// <summary>The text before the last step, with what it brings back selected.</summary>
        public EditState? Undo(string current)
        {
            return Move(_undo, _redo, current, toEnd: false);
        }

        /// <summary>The text after the next step, with the caret after what changed.</summary>
        public EditState? Redo(string current)
        {
            return Move(_redo, _undo, current, toEnd: true);
        }

        /// <summary>Merges a change made on another device into every step.</summary>
        public void Rebase(string original, string updated)
        {
            for (int index = 0; index < _undo.Count; index++)
            {
                _undo[index] = TextMerge.Merge(original, _undo[index], updated);
            }

            for (int index = 0; index < _redo.Count; index++)
            {
                _redo[index] = TextMerge.Merge(original, _redo[index], updated);
            }

            _runEnd = null;
        }

        public void Clear()
        {
            _undo.Clear();
            _redo.Clear();
            _runEnd = null;
        }

        private EditState? Move(List<string> from, List<string> to, string current, bool toEnd)
        {
            if (from.Count == 0)
            {
                return null;
            }

            string target = from[^1];
            from.RemoveAt(from.Count - 1);
            to.Add(current);
            _runEnd = null;

            (int prefix, int suffix) = CaretPosition.CommonEnds(current, target);
            int end = target.Length - suffix;
            return toEnd ? new EditState(target, end, 0) : new EditState(target, prefix, end - prefix);
        }

        // A character typed or deleted (not a line break), placed by the caret: in "aa" either "a" could be the new one.
        private static (bool Deletes, int Position, char Character)? SingleCharacter(string before, string after, int caret)
        {
            if (after.Length == before.Length + 1)
            {
                int position = caret - 1;
                return position >= 0 && position <= before.Length && after[position] != '\n'
                    && before.AsSpan(0, position).SequenceEqual(after.AsSpan(0, position))
                    && before.AsSpan(position).SequenceEqual(after.AsSpan(position + 1))
                    ? (false, position, after[position]) : null;
            }

            if (before.Length == after.Length + 1)
            {
                int position = caret;
                return position >= 0 && position < before.Length && before[position] != '\n'
                    && before.AsSpan(0, position).SequenceEqual(after.AsSpan(0, position))
                    && before.AsSpan(position + 1).SequenceEqual(after.AsSpan(position))
                    ? (true, position, before[position]) : null;
            }

            return null;
        }

        public readonly record struct EditState(string Text, int SelectionStart, int SelectionLength);
    }
}
