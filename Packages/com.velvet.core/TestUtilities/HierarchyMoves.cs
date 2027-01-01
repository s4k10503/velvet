#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// Hears the rows of a panel change place, also where a row stays on the panel, which no attach or detach tells.
    /// </summary>
    internal static class HierarchyMoves
    {
        /// <summary>
        /// Has <paramref name="takenOut"/> and <paramref name="putIn"/> told each element taken out of its parent's list
        /// and put into one, and <paramref name="sorted"/> each parent whose children are put in order at once.
        /// </summary>
        public static void Hear(IPanel panel, Action<VisualElement>? takenOut = null, Action<VisualElement>? putIn = null,
            Action<VisualElement>? sorted = null)
        {
            var change = EngineMember.HierarchyRemovedFromParent.ResolveField()!.FieldType;
            ((IListener)Activator.CreateInstance(typeof(Listener<>).MakeGenericType(change), takenOut, putIn, sorted)!).AddTo(panel);
        }

        private interface IListener
        {
            void AddTo(IPanel panel);
        }

        private sealed class Listener<TChange> : IListener
        {
            private readonly object _removed = EngineMember.HierarchyRemovedFromParent.ResolveField()!.GetValue(null);
            private readonly object _added = EngineMember.HierarchyAddedToParent.ResolveField()!.GetValue(null);
            private readonly object _sorted = EngineMember.HierarchyChildrenReordered.ResolveField()!.GetValue(null);
            private readonly Action<VisualElement>? _takenOut;
            private readonly Action<VisualElement>? _putIn;
            private readonly Action<VisualElement>? _onSorted;

            public Listener(Action<VisualElement>? takenOut, Action<VisualElement>? putIn, Action<VisualElement>? onSorted)
                => (_takenOut, _putIn, _onSorted) = (takenOut, putIn, onSorted);

            public void AddTo(IPanel panel)
            {
                var add = EngineMember.PanelHierarchyChangedAdd.ResolveMethod()!;
                Action<VisualElement, TChange, IReadOnlyList<VisualElement>?> on = On;
                add.Invoke(panel, new object[] { Delegate.CreateDelegate(add.GetParameters()[0].ParameterType, this, on.Method) });
            }

            private void On(VisualElement element, TChange change, IReadOnlyList<VisualElement>? context)
            {
                if (_removed.Equals(change)) _takenOut?.Invoke(element);
                else if (_added.Equals(change)) _putIn?.Invoke(element);
                else if (_sorted.Equals(change)) _onSorted?.Invoke(element);
            }
        }
    }
}
