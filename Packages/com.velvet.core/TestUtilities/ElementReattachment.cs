#nullable enable
using UnityEngine.UIElements;

namespace Velvet.TestUtilities
{
    internal static class ElementReattachment
    {
        /// <summary>Takes the element off its panel and puts it back where it stood.</summary>
        public static void TakeOutAndPutBack(this VisualElement element)
        {
            var host = element.hierarchy.parent.hierarchy;
            var at = host.IndexOf(element);
            element.RemoveFromHierarchy();
            host.Insert(at, element);
        }
    }
}
