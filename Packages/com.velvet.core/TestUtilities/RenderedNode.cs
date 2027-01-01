#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;
using Velvet.TestUtilities.Rendering;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// What a case asks of an instance a ref or <see cref="EventLogRenderer.CreatePortalTarget"/> gave it, whichever
    /// renderer made it: a <see cref="VisualElement"/> or a <see cref="TestNode"/>.
    /// </summary>
    public static class RenderedNode
    {
        /// <summary><c>V.Portal</c> into <paramref name="target"/>.</summary>
        public static PortalNode Portal(object? target, VNode?[] children, string? key = null)
            => new() { Key = key, HostTarget = target, Children = children };

        /// <summary>Whether <paramref name="container"/>, or anything below it, is named <paramref name="name"/>.</summary>
        public static bool Holds(object container, string name)
            => container switch
            {
                VisualElement element => element.name == name || element.Q<VisualElement>(name) != null,
                TestNode node => NameOf(node) == name || node.Rows.Any(row => Holds(row, name)),
                _ => throw Unknown(container),
            };

        public static IEnumerable<string?> RowNames(object container)
            => container switch
            {
                VisualElement element => element.Children().Select(static row => row.name),
                TestNode node => node.Rows.Select(NameOf),
                _ => throw Unknown(container),
            };

        public static string? TextOf(object instance)
            => instance switch
            {
                TextElement element => element.text,
                TestNode node => node.Text,
                _ => throw Unknown(instance),
            };

        public static string DisplayedTexts(object container, string separator)
            => container switch
            {
                VisualElement element => element.DisplayedLabelTexts(separator),
                TestNode node => node.DisplayedTexts(separator),
                _ => throw Unknown(container),
            };

        /// <summary>Whether a hide was written to <paramref name="instance"/> itself.</summary>
        public static bool IsHidden(object instance)
            => instance switch
            {
                VisualElement element => element.style.display == DisplayStyle.None,
                TestNode node => node.Hidden,
                _ => throw Unknown(instance),
            };

        /// <summary>Takes <paramref name="instance"/> out of its parent as an application would, behind the core's back.</summary>
        public static void TakeOut(object instance)
        {
            switch (instance)
            {
                case VisualElement element:
                    element.RemoveFromHierarchy();
                    break;
                case TestNode node:
                    node.Parent?.Rows.Remove(node);
                    node.Parent = null;
                    break;
                default:
                    throw Unknown(instance);
            }
        }

        /// <summary>Puts an instance the core did not make ahead of the rows of <paramref name="container"/>.</summary>
        public static void InsertForeignRowFirst(object container)
        {
            switch (container)
            {
                case VisualElement element:
                    element.Insert(0, new VisualElement());
                    break;
                case TestNode node:
                    var row = TestNode.Container();
                    row.Parent = node;
                    node.Rows.Insert(0, row);
                    break;
                default:
                    throw Unknown(container);
            }
        }

        private static string? NameOf(TestNode node) => (node.Node as BaseElementNode)?.Name;

        private static Exception Unknown(object instance)
            => new ArgumentException($"No renderer makes a {instance.GetType().Name}.", nameof(instance));
    }
}
