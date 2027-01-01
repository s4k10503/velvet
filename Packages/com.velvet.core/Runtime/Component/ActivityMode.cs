namespace Velvet
{
    /// <summary>
    /// Whether a <see cref="V.Activity"/> shows its children: React's <c>mode</c> on <c>&lt;Activity&gt;</c>.
    /// </summary>
    public enum ActivityMode
    {
        /// <summary>The children are shown, with their effects set up.</summary>
        Visible,

        /// <summary>The children keep their state and elements, hidden, with their layout and passive effects cleaned up.</summary>
        Hidden,
    }
}
