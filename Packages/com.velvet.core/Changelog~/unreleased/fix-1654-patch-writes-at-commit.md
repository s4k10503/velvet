### Fixed

- A transition whose first slice parks no longer shows most of that slice's patches to existing elements. Before,
  the recorded patch writes applied where the parked slice ended, so the first patched element changed while the
  transition was still pending. Still written as the slice runs are a patch of an element raised or lowered by
  its z-index or wrapped for its clip-path, a `V.VirtualList`'s own classes and events, and what a Portal or a
  world-space node writes to its host; the rows the slice inserts, moves or removes also appear with it. A
  component the slice rendered that renders again before the transition completes shows the slice's patches to
  its own elements with its update.
- When a stacking settle at the commit exchanges two elements in a container, the exchange is now recorded
  and applied where the commit's own recording ends, in settle order, instead of sorting the live list as the
  settle runs. Before, the settle rebuilt the container's ranking on the spot, allocating a ranking table and
  a comparison closure for every exchange.
