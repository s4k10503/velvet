### Fixed

- Where a boundary caught, in its own render or in a walk expanding it, the error of a fallback below it, and its own
  fallback then suspended with no Suspense primary open on the walk, the boundary did not report that catch once the
  read resolved, and what the swap below had thrown while taking its children down was lost or reported without it.
  The boundary now keeps the catch, shows its fallback once the read resolves, and reports the error it caught and
  then what that takedown threw.
- Where a boundary's fallback suspended after its swap had taken down a `V.VirtualList` component row whose layout or
  insertion effect's cleanup threw, that error was dropped. The boundary now reports it after its catch once the read
  resolves.
- A reset of a boundary whose fallback had suspended after a catch, made before the read resolved, left what the
  boundary's own swap had taken down, and it was reported behind the boundary's next catch. The reset now drops it.
