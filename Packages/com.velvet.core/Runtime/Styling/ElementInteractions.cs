#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.UIElements;

namespace Velvet
{
    // What a press sets: CSS's :active, or Framer Motion's whileTap. Pointer marks the press as a pointer's.
    [Flags]
    internal enum PressKinds
    {
        None = 0,
        Active = 1,
        Tap = 2,
        Pointer = 4,
    }

    internal interface IInteractionFollower
    {
        // Whether Enter on the element, while it holds focus, starts a tap.
        bool TakesTap { get; }

        // A pointer over, out or down, or a focus event, on the element or below it.
        void OnInteraction(EventBase evt);

        void OnPress(PressKinds kinds, bool on);
    }

    // Reports hover, focus and presses on an element from the panel's root on the way down, ahead of the handlers
    // and controls below it that could stop the event: a state in a browser follows the pointer, the keys and the focus, and
    // no listener keeps it from being entered or left. ControlPressPlaybackTests holds it against the controls.
    //
    // A press is on the element it landed on and the ones above it until its pointer is released, wherever that is.
    internal static class ElementInteractions
    {
        // Beside the pointer ids, PointerId.invalidPointerId included, which a keyboard drag settles with.
        private const int SpaceKey = int.MinValue;
        private const int EnterKey = int.MinValue + 1;

        private sealed class Followed
        {
            public IInteractionFollower[] Followers = Array.Empty<IInteractionFollower>();
            public IPanel? Panel;
        }

        private sealed class Press
        {
            public int Id;
            public readonly Dictionary<VisualElement, PressKinds> Held = new();
            public VisualElement? Captor;
        }

        private static readonly ConditionalWeakTable<IPanel, object> s_tracked = new();
        private static readonly ConditionalWeakTable<VisualElement, Followed> s_followed = new();
        private static readonly List<Press> s_presses = new();

        private static readonly EventCallback<AttachToPanelEvent> s_onAttached = OnAttached;
        private static readonly EventCallback<PointerUpEvent> s_onPointerUp = OnPointerUp;
        private static readonly EventCallback<PointerCancelEvent> s_onPointerCancel = evt => EndPress(evt.pointerId);

        public static void Follow(VisualElement element, IInteractionFollower follower)
        {
            if (!s_followed.TryGetValue(element, out var followed))
            {
                followed = new Followed { Panel = element.panel };
                s_followed.Add(element, followed);
                element.RegisterCallback(s_onAttached);
                Track(element.panel);
            }
            var followers = new IInteractionFollower[followed.Followers.Length + 1];
            followed.Followers.CopyTo(followers, 0);
            followers[^1] = follower;
            followed.Followers = followers;
            if ((HeldKinds(element) & PressKinds.Active) != 0)
            {
                follower.OnPress(PressKinds.Active, true);
            }
        }

        public static void Unfollow(VisualElement element, IInteractionFollower follower)
        {
            if (!s_followed.TryGetValue(element, out var followed))
            {
                return;
            }
            followed.Followers = Array.FindAll(followed.Followers, other => !ReferenceEquals(other, follower));
            if (followed.Followers.Length == 0)
            {
                s_followed.Remove(element);
                element.UnregisterCallback(s_onAttached);
            }
        }

        // Ends the press of a pointer whose release something else handled.
        public static void EndPress(int id)
        {
            var index = s_presses.FindIndex(press => press.Id == id);
            if (index < 0)
            {
                return;
            }
            var ended = s_presses[index];
            s_presses.RemoveAt(index);
            ReleaseCaptor(ended);
            foreach (var (element, kinds) in ended.Held)
            {
                Release(element, kinds);
            }
        }

        // An element the pool hands out again is not the one that was pressed.
        public static void Forget(VisualElement element)
        {
            foreach (var press in s_presses)
            {
                press.Held.Remove(element);
            }
        }

        private static void Track(IPanel? panel)
        {
            if (panel != null) s_tracked.GetValue(panel, ListenAt);
        }

        private static object ListenAt(IPanel panel)
        {
            var root = panel.visualTree;
            root.RegisterCallback<PointerOverEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerOutEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<FocusEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<BlurEvent>(OnBlur, TrickleDown.TrickleDown);
            root.RegisterCallback<FocusInEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<FocusOutEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(Relay, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerMoveEvent>(OnPointerMove, TrickleDown.TrickleDown);
            root.RegisterCallback(s_onPointerUp, TrickleDown.TrickleDown);
            root.RegisterCallback(s_onPointerCancel, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerCaptureEvent>(OnCaptured, TrickleDown.TrickleDown);
            root.RegisterCallback<PointerCaptureOutEvent>(OnCaptureLost, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyDownEvent>(OnKeyDown, TrickleDown.TrickleDown);
            root.RegisterCallback<KeyUpEvent>(OnKeyUp, TrickleDown.TrickleDown);
            return panel;
        }

        private static void OnAttached(AttachToPanelEvent evt)
        {
            var element = (VisualElement)evt.currentTarget;
            if (!s_followed.TryGetValue(element, out var followed))
            {
                return;
            }
            var left = followed.Panel;
            followed.Panel = evt.destinationPanel;
            Track(followed.Panel);
            if (left == null || ReferenceEquals(left, followed.Panel))
            {
                return;
            }
            Forget(element);
            Release(element, PressKinds.Active | PressKinds.Tap | PressKinds.Pointer);
        }

        private static void Relay(EventBase evt)
        {
            for (var element = (VisualElement?)evt.target; element != null;)
            {
                var above = element.hierarchy.parent;
                Relay(element, evt);
                element = above;
            }
        }

        private static void Relay(VisualElement element, EventBase evt)
        {
            if (!s_followed.TryGetValue(element, out var followed))
            {
                return;
            }
            foreach (var follower in followed.Followers)
            {
                follower.OnInteraction(evt);
            }
        }

        private static void OnBlur(BlurEvent evt)
        {
            Relay(evt);
            EndPress(SpaceKey);
            EndPress(EnterKey);
        }

        private static void OnPointerDown(PointerDownEvent evt) => PressOn((VisualElement)evt.target, evt);

        // Moves the pointer's press to target, from whichever panel it was on.
        public static void PressOn(VisualElement target, PointerDownEvent evt)
        {
            // A browser sends one pointerdown for the first of several buttons held together.
            if (evt.button >= 0 && (evt.pressedButtons & ~(1 << evt.button)) != 0)
            {
                return;
            }
            Begin(evt.pointerId, target, KindsOf(evt));
        }

        // The primary button, or the first touch, is what Framer Motion's isPrimaryPointer lets start a tap.
        private static PressKinds KindsOf(PointerDownEvent evt)
        {
            var primary = evt.button <= 0 && (evt.isPrimary || evt.pointerType != UnityEngine.UIElements.PointerType.touch);
            return PressKinds.Pointer | PressKinds.Active | (primary ? PressKinds.Tap : PressKinds.None);
        }

        private static void OnPointerUp(PointerUpEvent evt)
        {
            if (evt.pressedButtons == 0)
            {
                EndPress(evt.pointerId);
            }
        }

        // A pointer that moves with nothing pressed was released where no panel heard it.
        private static void OnPointerMove(PointerMoveEvent evt)
        {
            if (s_presses.Count > 0 && evt.pressedButtons == 0)
            {
                EndPress(evt.pointerId);
            }
        }

        // A captured pointer's events go to the element that holds it and to nothing above it.
        private static void OnCaptured(PointerCaptureEvent evt)
        {
            var press = s_presses.Find(candidate => candidate.Id == evt.pointerId);
            if (press == null)
            {
                return;
            }
            var captor = (VisualElement)evt.target;
            if (captor.GetFirstAncestorOfType<ScrollView>()?.contentContainer == captor)
            {
                // A browser cancels the pointer of a touch that starts to scroll.
                EndPress(press.Id);
                return;
            }
            ReleaseCaptor(press);
            press.Captor = captor;
            captor.RegisterCallback(s_onPointerUp, TrickleDown.TrickleDown);
            captor.RegisterCallback(s_onPointerCancel, TrickleDown.TrickleDown);
        }

        // The captor's own handler can stop the release ahead of s_onPointerUp.
        private static void OnCaptureLost(PointerCaptureOutEvent evt)
        {
            if (s_presses.Exists(press => press.Id == evt.pointerId) && !IsDown(evt.pointerId))
            {
                EndPress(evt.pointerId);
            }
        }

        // A capture event does not carry the pressed buttons, which a pointer event reads as it is made.
        private static bool IsDown(int pointerId)
        {
            using var probe = PointerMoveEvent.GetPooled(new Touch
            {
                fingerId = pointerId - PointerId.touchPointerIdBase, phase = TouchPhase.Moved,
            });
            return probe.pressedButtons != 0;
        }

        private static void ReleaseCaptor(Press press)
        {
            press.Captor?.UnregisterCallback(s_onPointerUp, TrickleDown.TrickleDown);
            press.Captor?.UnregisterCallback(s_onPointerCancel, TrickleDown.TrickleDown);
            press.Captor = null;
        }

        private static void OnKeyDown(KeyDownEvent evt)
        {
            if (KeyOf(evt) is not { } key)
            {
                return;
            }
            var control = FocusedControl((VisualElement)evt.target);
            // The key repeats on the control it holds. A press left by a control that is gone holds nothing back.
            if (s_presses.Exists(press => press.Id == key && press.Held.ContainsKey(control)))
            {
                return;
            }
            if (key == EnterKey)
            {
                var followers = s_followed.TryGetValue(control, out var followed)
                    ? followed.Followers
                    : Array.Empty<IInteractionFollower>();
                if (Array.Exists(followers, follower => follower.TakesTap))
                {
                    Begin(key, control, PressKinds.Tap);
                }
            }
            else if (control is Button or RepeatButton or BaseBoolField)
            {
                // A browser's Space makes the control :active and nothing above it.
                Begin(key, control, PressKinds.Active, alone: true);
            }
        }

        private static void OnKeyUp(KeyUpEvent evt)
        {
            if (KeyOf(evt) is { } key)
            {
                EndPress(key);
            }
        }

        private static int? KeyOf(IKeyboardEvent evt) => evt.keyCode switch
        {
            KeyCode.Space => SpaceKey,
            KeyCode.Return or KeyCode.KeypadEnter => EnterKey,
            _ => null,
        };

        // A key event is aimed inside a composite field, whose focus the controller reports as the field's.
        private static VisualElement FocusedControl(VisualElement target)
        {
            var focused = target.focusController?.focusedElement as VisualElement;
            return focused != null && focused.Contains(target) ? focused : target;
        }

        private static void Begin(int id, VisualElement target, PressKinds kinds, bool alone = false)
        {
            EndPress(id);
            var press = new Press { Id = id };
            for (var element = target; element != null; element = alone ? null : element.hierarchy.parent)
            {
                press.Held.Add(element, KindsOn(element, kinds));
            }
            s_presses.Add(press);
            foreach (var (element, held) in new List<KeyValuePair<VisualElement, PressKinds>>(press.Held))
            {
                Notify(element, held, true);
            }
        }

        // A browser makes a pressed disabled button :active, and Framer Motion starts no tap on one.
        private static PressKinds KindsOn(VisualElement element, PressKinds kinds)
            => element.enabledInHierarchy ? kinds : kinds & PressKinds.Active;

        private static void Notify(VisualElement element, PressKinds kinds, bool on)
        {
            if (!s_followed.TryGetValue(element, out var followed))
            {
                return;
            }
            foreach (var follower in followed.Followers)
            {
                follower.OnPress(kinds, on);
            }
        }

        // Leaves what another press still holds on the element.
        private static void Release(VisualElement element, PressKinds kinds)
        {
            var off = kinds & ~HeldKinds(element);
            if (off != PressKinds.None)
            {
                Notify(element, off, false);
            }
        }

        private static PressKinds HeldKinds(VisualElement element)
        {
            var kinds = PressKinds.None;
            foreach (var press in s_presses)
            {
                if (press.Held.TryGetValue(element, out var held))
                {
                    kinds |= held;
                }
            }
            return kinds;
        }
    }
}
