using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Velvet.TestUtilities
{
    /// <summary>
    /// Reaches a <see cref="Reconciler"/>'s <c>ReconcilerContext</c>, which is private and stays private —
    /// the side tables a test wants to read are reached from here rather than through a member added to the
    /// production type for the purpose.
    /// </summary>
    public static class ReconcilerContextProbe
    {
        private static readonly FieldInfo ContextField =
            typeof(Reconciler).GetField("_ctx", BindingFlags.NonPublic | BindingFlags.Instance)!;

        internal static ReconcilerContext Of(Reconciler reconciler)
            => (ReconcilerContext)ContextField.GetValue(reconciler)!;

        internal static ReconcilerContext Of(ReconcilerScope scope) => Of(scope.Reconciler);

        /// <summary>
        /// The properties of a context and of each section of its host context, each with the object that holds it.
        /// </summary>
        // Bypasses: nothing — it only finds, by reflection, what the context holds.
        internal static IEnumerable<(object Owner, PropertyInfo Property)> StatePropertiesForTest(
            this ReconcilerContext context)
            => PropertiesOf(typeof(UIToolkitHostContext))
                .Select(section => section.GetValue(context.Host)!)
                .Prepend(context)
                .SelectMany(owner => PropertiesOf(owner.GetType()).Select(property => (owner, property)));

        private static PropertyInfo[] PropertiesOf(System.Type type)
            => type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
    }
}
