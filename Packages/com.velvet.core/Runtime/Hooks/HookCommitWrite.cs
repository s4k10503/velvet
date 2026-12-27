#nullable enable
using System;

namespace Velvet
{
    internal static class HookCommitWrite
    {
        // Hands value to write where the render commits, in an insertion effect of every render: a render that never
        // commits writes nothing. Allocates nothing past the first render where write captures nothing.
        internal static void Use<TTarget, T>(TTarget target, T value, Action<TTarget, T> write)
            where TTarget : class
        {
            var stages = Hooks.UseRef(static () => new Stages<TTarget, T>()).Current!;
            var fiber = FiberAmbientStack.Current!;
            var index = fiber.Indices.InsertionEffectHookIndex;
            var effects = fiber.InsertionEffects;
            var committed = index < (effects?.Count ?? 0) ? effects![index].EffectFactory : null;
            var run = Hooks.IsStrictDiagnosticPass(fiber)
                ? stages.Unstaged
                : stages.Stage(committed, target, value, write);
            Hooks.UseInsertionEffect(run);
        }

        // Two stages, so that a render writes the one the committed effect, which may still be pending, does not read.
        private sealed class Stages<TTarget, T> where TTarget : class
        {
            private readonly Slot _first = new();
            private readonly Slot _second = new();

            public Func<Action?> Unstaged => _first.Run;

            public Func<Action?> Stage(Func<Action?>? committed, TTarget target, T value, Action<TTarget, T> write)
            {
                var slot = ReferenceEquals(committed, _first.Run) ? _second : _first;
                (slot.Target, slot.Value, slot.Write) = (target, value, write);
                return slot.Run;
            }

            private sealed class Slot
            {
                public readonly Func<Action?> Run;
                public TTarget Target = null!;
                public T Value = default!;
                public Action<TTarget, T> Write = null!;

                public Slot() => Run = () =>
                {
                    Write(Target, Value);
                    return null;
                };
            }
        }
    }
}
