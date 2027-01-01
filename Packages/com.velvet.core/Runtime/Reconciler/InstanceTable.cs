#nullable enable
using System.Runtime.CompilerServices;

namespace Velvet
{
    // What is kept beside an instance, for as long as the host's object lives.
    internal sealed class InstanceTable<T> where T : class
    {
        private readonly ConditionalWeakTable<object, T> _values = new();

        internal bool TryGetValue(HostInstance instance, out T value) => _values.TryGetValue(instance.Value!, out value!);

        internal void Add(HostInstance instance, T value) => _values.Add(instance.Value!, value);

        internal void AddOrUpdate(HostInstance instance, T value) => _values.AddOrUpdate(instance.Value!, value);

        internal bool Remove(HostInstance instance) => _values.Remove(instance.Value!);
    }
}
