### Fixed

- While an async `Hooks.UseTransition` action is in flight, no render shows what any transition wrote and no `isPending`
  goes false, and all of it commits together once the last action has completed, as React entangles its async actions.
  Before, each transition committed on its own, the writes an action made ahead of its first `await` included.
- An async action that wrote nothing ahead of its first `await` clears its `isPending` on the Transition lane as it ends,
  as React does. Before, a render ahead of the transition work already queued cleared it.
- A layout effect without dependencies that starts a transition which writes nothing no longer throws "Maximum update
  depth exceeded": a call whose `isPending` is on screen already asks for no render that shows it, as React bails out of
  that one.
