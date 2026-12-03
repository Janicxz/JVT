using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;

namespace JVTWpf
{
    internal sealed class ClipEditHistory
    {
        private const int Limit = 100;
        private sealed class Edit
        {
            internal string Name;
            internal Action Undo;
            internal Action Redo;
        }

        private readonly List<Edit> undo = new List<Edit>();
        private readonly Stack<Edit> redo = new Stack<Edit>();
        internal event Action Changed = delegate { };
        internal string UndoName { get { return undo.Count == 0 ? null : undo[undo.Count - 1].Name; } }
        internal string RedoName { get { return redo.Count == 0 ? null : redo.Peek().Name; } }

        internal void Record(string name, Action undoAction, Action redoAction)
        {
            undo.Add(new Edit { Name = name, Undo = undoAction, Redo = redoAction });
            if (undo.Count > Limit) undo.RemoveAt(0);
            redo.Clear();
            Changed();
        }

        internal void Undo()
        {
            if (undo.Count == 0) return;
            var edit = undo[undo.Count - 1];
            edit.Undo();
            undo.RemoveAt(undo.Count - 1);
            redo.Push(edit);
            Changed();
        }

        internal void Redo()
        {
            if (redo.Count == 0) return;
            var edit = redo.Peek();
            edit.Redo();
            redo.Pop();
            undo.Add(edit);
            Changed();
        }

        internal void Clear()
        {
            undo.Clear();
            redo.Clear();
            Changed();
        }

        internal static bool IsUndo(Key key, ModifierKeys modifiers)
        {
            return key == Key.Z && modifiers == ModifierKeys.Control;
        }

        internal static bool IsRedo(Key key, ModifierKeys modifiers)
        {
            return (key == Key.Y && modifiers == ModifierKeys.Control) ||
                (key == Key.Z && modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
        }
    }

    // Undo restores the original objects and order, so selections and earlier edits still refer to the same clips.
    internal sealed class EditingQueue : ObservableCollection<VideoClip>
    {
        internal readonly ClipEditHistory History;

        internal EditingQueue(ClipEditHistory history, IEnumerable<VideoClip> clips) : base(clips)
        {
            History = history;
            foreach (var clip in this) clip.History = history;
        }

        protected override void InsertItem(int index, VideoClip clip)
        {
            InsertClip(index, clip);
            History.Record("Add clip", () => RemoveClip(index), () => InsertClip(index, clip));
        }

        protected override void RemoveItem(int index)
        {
            var clip = this[index];
            RemoveClip(index);
            History.Record("Remove clip", () => InsertClip(index, clip), () => RemoveClip(index));
        }

        protected override void ClearItems()
        {
            if (Count == 0) return;
            var previous = this.ToArray();
            ClearQueue();
            History.Record("Clear queue", () =>
            {
                for (int i = 0; i < previous.Length; i++) InsertClip(i, previous[i]);
            }, ClearQueue);
        }

        protected override void MoveItem(int oldIndex, int newIndex)
        {
            if (oldIndex == newIndex) return;
            base.MoveItem(oldIndex, newIndex);
            History.Record("Move clip", () => base.MoveItem(newIndex, oldIndex), () => base.MoveItem(oldIndex, newIndex));
        }

        protected override void SetItem(int index, VideoClip clip)
        {
            var previous = this[index];
            if (ReferenceEquals(previous, clip)) return;
            Replace(index, clip);
            History.Record("Replace clip", () => Replace(index, previous), () => Replace(index, clip));
        }

        internal void EditClip(int index, int removeCount, VideoClip[] insert, string action)
        {
            var removed = this.Skip(index).Take(removeCount).ToArray();
            ApplyRange(index, removed.Length, insert);
            History.Record(action, () => ApplyRange(index, insert.Length, removed),
                () => ApplyRange(index, removed.Length, insert));
        }

        private void ApplyRange(int index, int removeCount, VideoClip[] insert)
        {
            for (int i = 0; i < removeCount; i++) RemoveClip(index);
            for (int i = 0; i < insert.Length; i++) InsertClip(index + i, insert[i]);
        }

        private void Replace(int index, VideoClip clip)
        {
            this[index].History = null;
            clip.History = History;
            base.SetItem(index, clip);
        }

        private void InsertClip(int index, VideoClip clip)
        {
            clip.History = History;
            base.InsertItem(index, clip);
        }

        private void RemoveClip(int index)
        {
            this[index].History = null;
            base.RemoveItem(index);
        }

        private void ClearQueue()
        {
            foreach (var clip in this) clip.History = null;
            base.ClearItems();
        }
    }
}
