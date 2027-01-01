#nullable enable
using System.Collections.Generic;

namespace Velvet
{
    // The child lists of one kind of host. Every tree that can place rows into the same container shares one, so it
    // names no tree. The UI Toolkit implementation is LiveRows.
    internal abstract class HostRows
    {
        protected HostRows() => Writes = new ChildListWrites(this);

        // The model of those lists, and the one way the core writes them.
        internal ChildListWrites Writes { get; }

        // The children the host holds under container, whoever put them there.
        internal abstract int Count(HostInstance container);

        internal abstract HostInstance At(HostInstance container, int index);

        // None for an instance that is a child of nothing.
        internal abstract HostInstance ParentOf(HostInstance instance);

        // Whether instance is in a tree the host shows.
        internal abstract bool IsAttached(HostInstance instance);

        // Whether instance is what a Portal or a WorldSpace leaves where it is written.
        internal abstract bool IsPortalPlace(HostInstance instance);

        // The fiber that was rendering where the core made the instance, null for one the application made.
        internal abstract ComponentFiber? OwnerOf(HostInstance instance);

        internal virtual int IndexOf(HostInstance container, HostInstance child)
        {
            for (var i = 0; i < Count(container); i++)
            {
                if (At(container, i) == child) return i;
            }
            return -1;
        }

        // The instance whose child list takes what is put into parent.
        internal virtual HostInstance ContentOf(HostInstance parent) => parent;

        // What the instance is to slot counting. Asked as it enters the model, and again where the host says that its
        // kind changed (ChildListWrites.Reclassify).
        internal virtual RowKind Classify(HostInstance instance) => RowKind.Rendered;

        // The instance that stands at the slot of one the host keeps somewhere else, and otherwise the instance.
        internal virtual HostInstance SlotHolderOf(HostInstance instance) => instance;

        // Puts child at the index, out of wherever it was. own writes the list of parent itself, where ContentOf answers
        // another.
        internal abstract void Insert(HostInstance parent, int index, HostInstance child, bool own = false);

        internal abstract void Remove(HostInstance parent, HostInstance child, bool own = false);

        internal abstract void RemoveAt(HostInstance parent, int index, bool own = false);

        // Out of wherever it is, and nothing where it is a child of nothing.
        internal abstract void TakeOut(HostInstance child);

        // For a parent that holds no child.
        internal virtual void ClearEmpty(HostInstance parent) { }

        // Puts the child at from at to, an index among the others.
        internal virtual void Move(HostInstance container, int from, int to) => Insert(container, to, At(container, from), own: true);

        // Whether putting every child in place at once (Arrange) costs the host less than that many moves.
        internal virtual bool Arranges(HostInstance container, int moves) => false;

        internal virtual void Arrange(HostInstance container, List<HostInstance> order) => throw new System.NotSupportedException();

        // Called once the row stands where a move was to put it.
        internal virtual void Moved(HostInstance row) { }

        // Exchanges two children and leaves the others where they are.
        internal virtual void Exchange(HostInstance container, int atA, int atB) => throw new System.NotSupportedException();

        // Puts the order the host lays the children out in back to the order of its list.
        internal virtual void Realign(HostInstance container) { }

        // For a report.
        internal virtual string Describe(HostInstance instance) => instance.ToString();
    }
}
