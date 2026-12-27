#nullable enable
using System;
using System.Collections.Generic;

namespace Velvet
{
    // The arguments of one kind of write a walk makes per row or per component, held for a discard of the pass to take
    // the write back with. The pass lists the log in its Undo once for each write, among the writes of every other kind,
    // so that a discard, which runs Undo from the last entry to the first, takes each log's own from its last as well.
    internal interface IUndoLog
    {
        void UndoLast();
    }

    internal sealed class UndoLog<T> : IUndoLog
    {
        private readonly List<T> _written = new();
        private readonly Action<T> _undo;

        internal UndoLog(Action<T> undo) => _undo = undo;

        internal void Record(ReconcilePass pass, in T written)
        {
            _written.Add(written);
            pass.Undo.Add(new UndoStep(this));
        }

        void IUndoLog.UndoLast()
        {
            var last = _written[^1];
            _written.RemoveAt(_written.Count - 1);
            _undo(last);
        }

        internal void Forget() => _written.Clear();
    }

    // One write to take back: a call, or the last entry of a log.
    internal readonly struct UndoStep
    {
        private readonly Action? _call;
        private readonly IUndoLog? _log;

        internal UndoStep(Action call)
        {
            _call = call;
            _log = null;
        }

        internal UndoStep(IUndoLog log)
        {
            _call = null;
            _log = log;
        }

        internal void Run()
        {
            if (_log != null) _log.UndoLast();
            else _call!();
        }
    }
}
