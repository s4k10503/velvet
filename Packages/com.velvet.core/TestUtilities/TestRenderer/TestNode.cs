using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Velvet.TestUtilities.Rendering
{
    /// <summary>
    /// What <see cref="TestHost"/> makes for one node. <see cref="ToString"/> is a snapshot of it and what is below it,
    /// with the attributes in one fixed order, and without the places a Portal keeps in its parent.
    /// </summary>
    internal sealed class TestNode
    {
        internal readonly List<TestNode> Rows = new();
        private readonly string _type;

        /// <summary>The node last written, null for a container.</summary>
        internal VNode? Node { get; set; }
        internal ComponentFiber? Owner { get; }
        internal TestNode? Parent { get; set; }
        internal bool Hidden { get; set; }

        private TestNode(string type, VNode? node, ComponentFiber? owner) => (_type, Node, Owner) = (type, node, owner);

        internal static TestNode Container() => new("container", null, null);

        internal static TestNode For(VNode node, ComponentFiber? owner)
            => node switch
            {
                TextNode => new TestNode("text", node, owner),
                BaseElementNode element => new TestNode(element.ElementType.Name, node, owner),
                PortalNode => new TestNode("portal", node, owner),
                _ => throw new NotSupportedException($"The test host makes nothing for a {node.GetType().Name}."),
            };

        /// <summary>Whether this holds a place among its parent's rows and shows nothing.</summary>
        internal bool IsAnchor => Node is PortalNode;

        internal string? Text => Node switch
        {
            TextNode text => text.Text,
            BaseElementNode element => element.Props?.Text,
            _ => null,
        };

        internal IReadOnlyList<FiberEventBinding> Events
            => (Node as BaseElementNode)?.Events ?? (IReadOnlyList<FiberEventBinding>)Array.Empty<FiberEventBinding>();

        internal bool IsAttached
        {
            get
            {
                var top = this;
                while (top.Parent != null) top = top.Parent;
                return top.Node == null;
            }
        }

        /// <summary>
        /// Every text below this in order, joined by <paramref name="separator"/>, without what a Suspense keeps hidden
        /// and without what stands in a Portal's target.
        /// </summary>
        internal string DisplayedTexts(string separator)
        {
            var texts = new List<string>();
            CollectDisplayedTexts(texts);
            return string.Join(separator, texts);
        }

        private void CollectDisplayedTexts(List<string> texts)
        {
            if (Hidden) return;
            if (Text != null) texts.Add(Text);
            foreach (var row in Rows) row.CollectDisplayedTexts(texts);
        }

        /// <summary>What the recorder calls this: its name, or its type where it has none.</summary>
        internal string Label => (Node as BaseElementNode)?.Name ?? _type;

        /// <summary>What a snapshot prints of the node but its text and key.</summary>
        internal string Attributes
        {
            get
            {
                if (Node is not BaseElementNode element) return "";
                var props = element.Props;
                var printed = new StringBuilder();
                Print(printed, "name", element.Name);
                Print(printed, "class", element.ClassNames.Length == 0 ? null : string.Join(" ", element.ClassNames));
                Print(printed, "tooltip", props?.Tooltip);
                Print(printed, "enabled", props?.Enabled);
                Print(printed, "visible", props?.Visible);
                Print(printed, "value", props?.FieldValue);
                Print(printed, "focusable", props?.Focusable);
                Print(printed, "tabIndex", props?.TabIndex);
                PrintAll(printed, "data-", props?.Data);
                PrintAll(printed, "aria-", props?.Aria);
                return printed.ToString();
            }
        }

        public override string ToString()
        {
            var lines = new List<string>();
            if (Node == null) PrintRows(lines, "");
            else PrintInto(lines, "");
            return string.Join("\n", lines);
        }

        private void PrintInto(List<string> lines, string indent)
        {
            if (IsAnchor) return;
            if (Node is TextNode)
            {
                lines.Add(indent + Quoted(Text) + (Hidden ? " hidden" : ""));
                return;
            }
            var open = new StringBuilder(indent).Append('<').Append(_type);
            Print(open, "key", Node!.Key);
            open.Append(Attributes);
            if (Hidden) open.Append(" hidden");
            var inner = new List<string>();
            if (Text != null) inner.Add(indent + "  " + Quoted(Text));
            PrintRows(inner, indent + "  ");
            if (inner.Count == 0)
            {
                lines.Add(open.Append("/>").ToString());
                return;
            }
            lines.Add(open.Append('>').ToString());
            lines.AddRange(inner);
            lines.Add(indent + "</" + _type + ">");
        }

        private void PrintRows(List<string> lines, string indent)
        {
            foreach (var row in Rows) row.PrintInto(lines, indent);
        }

        private static void PrintAll(StringBuilder printed, string prefix, IReadOnlyDictionary<string, string>? values)
        {
            if (values == null) return;
            foreach (var pair in values.OrderBy(pair => pair.Key, StringComparer.Ordinal)) Print(printed, prefix + pair.Key, pair.Value);
        }

        private static void Print(StringBuilder printed, string name, object? value)
        {
            if (value == null) return;
            printed.Append(' ').Append(name).Append('=')
                .Append(Quoted(value is bool flag ? (flag ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture)));
        }

        private static string Quoted(string? text)
            => "\"" + (text ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";
    }
}
