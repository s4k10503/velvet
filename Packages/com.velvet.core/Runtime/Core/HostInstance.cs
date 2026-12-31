#nullable enable
using System;
using System.Runtime.CompilerServices;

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

        // Without these, a comparison with null lifts to HostInstance? and is never equal.
        [Obsolete("An instance is never null: ask IsNone.", error: true)]
        public static bool operator ==(HostInstance left, NullLiteral? right) => throw new NotSupportedException();

        [Obsolete("An instance is never null: ask IsNone.", error: true)]
        public static bool operator !=(HostInstance left, NullLiteral? right) => throw new NotSupportedException();

        [Obsolete("An instance is never null: ask IsNone.", error: true)]
        public static bool operator ==(NullLiteral? left, HostInstance right) => throw new NotSupportedException();

        [Obsolete("An instance is never null: ask IsNone.", error: true)]
        public static bool operator !=(NullLiteral? left, HostInstance right) => throw new NotSupportedException();

        internal sealed class NullLiteral
        {
            private NullLiteral()
            {
            }
        }

        public bool Equals(HostInstance other) => Value == other.Value;

        public override bool Equals(object? other) => other is HostInstance instance && Equals(instance);

        public override int GetHashCode() => RuntimeHelpers.GetHashCode(Value);

        public override string ToString() => Value?.ToString() ?? "none";
    }
}
