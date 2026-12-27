#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine.UIElements;

namespace Velvet
{
    // Lets go of an element whose transition was cancelled before its run event was sent. UI Toolkit withdraws the event
    // but keeps the element in its record of events to send, which it clears only once it has one, so an unmounted element
    // would stay reachable until then
    // (Given_ATransitionCancelledAsItStarted_When_ItsTreeIsUnmounted_Then_TheEngineKeepsNoRecordOfIt).
    internal static class CancelledTransitionEvents
    {
        private static readonly PropertyInfo? s_system = EngineMember.PanelStyleAnimationSystem.ResolveProperty();
        private static readonly FieldInfo? s_valuesByProperty = EngineMember.AnimationSystemValues.ResolveField();
        private static readonly FieldInfo? s_next = EngineMember.AnimationValuesNextEvents.ResolveField();
        private static readonly MethodInfo? s_changed = EngineMember.AnimationEventsStateChanged.ResolveMethod();
        private static readonly MethodInfo? s_clear = EngineMember.AnimationEventsClear.ResolveMethod();

        // The three members closed over the type of value a set of transitions holds.
        private static readonly Dictionary<Type, (FieldInfo Next, MethodInfo StateChanged, MethodInfo Clear)> s_closed = new();

        // After a cancel of the element's transition of the property, whose engine id is boxed in id. The record is
        // cleared whole, and left alone while an event of any element waits in it.
        internal static void Forget(VisualElement element, object? id)
        {
            if (!NativeTransitionVelocity.Resolves || s_next == null || s_changed == null || s_clear == null
                || element.panel == null || id == null)
            {
                return;
            }
            try
            {
                if (s_system!.GetValue(element.panel) is { } system
                    && s_valuesByProperty!.GetValue(system) is IDictionary byProperty && byProperty[id] is { } values)
                {
                    var members = Of(values);
                    var next = members.Next.GetValue(values);
                    if (members.StateChanged.Invoke(next, null) is false)
                    {
                        members.Clear.Invoke(next, null);
                    }
                }
            }
            catch (Exception exception) when (exception is TargetInvocationException or TargetException
                or ArgumentException or MemberAccessException or NotSupportedException)
            {
            }
        }

        private static (FieldInfo Next, MethodInfo StateChanged, MethodInfo Clear) Of(object values)
        {
            if (!s_closed.TryGetValue(values.GetType(), out var members))
            {
                var next = NativeTransitionVelocity.Closed(s_next!, NativeTransitionVelocity.ClosedValues(values));
                members = (next, NativeTransitionVelocity.Closed(s_changed!, next.FieldType),
                    NativeTransitionVelocity.Closed(s_clear!, next.FieldType));
                s_closed[values.GetType()] = members;
            }
            return members;
        }
    }
}
