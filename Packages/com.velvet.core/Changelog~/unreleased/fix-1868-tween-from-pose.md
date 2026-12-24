### Fixed

- A tween enter on an element already styled, with no transition running on it, now starts from its from-pose, which takes effect with no transition, instead of swapping after a fixed wait that could land before the pose was styled.
- A classic tween enter replayed for a child re-added mid-exit, where that exit ran as a UI Toolkit transition or on a driven clock, goes on from the values the element shows, rather than transitioning back toward its from-pose first.
- A presence child re-added after its own exit finished, while a descendant's exit still held it, no longer keeps its exit pose.
- A swap between a mounted Motion's `animate` labels starts at the next scheduler update rather than 16 ms later, once the swap before it has run.
