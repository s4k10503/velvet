using System;

namespace Velvet
{
    // What a host may call of the core that renders into it. The mount hands it to the factory that builds the host,
    // ahead of the first render.
    internal interface IHostCallbacks
    {
        // Runs handler as one discrete event (a click, a key, a change): what it updates has rendered when this returns.
        // Called inside a render or a commit, the update renders once that ends.
        void RunDiscrete(Action handler);
    }
}
