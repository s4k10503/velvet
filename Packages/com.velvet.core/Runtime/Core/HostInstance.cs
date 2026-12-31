#nullable enable
using System;

namespace Velvet
{
    // The core compares and keeps one, and leaves what is inside to the host. Default is none.
    internal readonly struct HostInstance : IEquatable<HostInstance>
    {
        internal readonly object? Value;

        internal HostInstance(object? value) => Value = value;

        internal bool IsNone => Value == null;

        internal HostInstance Or(HostInstance other) => IsNone ? other : this;

        public static bool operator ==(HostInstance left, HostInstance right) => left.Value == right.Value;

        public static bool operator !=(HostInstance left, HostInstance right) => left.Value != right.Value;

        public bool Equals(HostInstance other) => Value == other.Value;

        public override bool Equals(object? other) => other is HostInstance instance && Equals(instance);

        public override int GetHashCode() => Value?.GetHashCode() ?? 0;

        public override string ToString() => Value?.ToString() ?? "none";
    }
}
