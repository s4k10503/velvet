### Fixed

- Where a boundary caught, in its own render or in a walk expanding it, the error of a fallback below it, and its own
  fallback then suspended, the boundary did not report that catch once the read resolved, and what the swap below
  had thrown while taking its children down was lost or reported without it. The boundary now keeps the catch, shows
  its fallback once the read resolves, and reports the error it caught and then what that takedown threw.
- Where a boundary's fallback suspended after its swap had taken down a `V.VirtualList` component row whose effect
  cleanup threw, that error was dropped. The boundary now reports it after its catch once the read resolves.
