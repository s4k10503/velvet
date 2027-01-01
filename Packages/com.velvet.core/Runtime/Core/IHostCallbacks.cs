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

        // For what a node's own callback threw inside FinishCreate. It returns where the host is to finish the instance
        // without the callback's result, and throws where a boundary gives up the output being rendered, which the host
        // lets through.
        void Fail(Exception exception);
    }
}
