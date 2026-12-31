### Fixed

- A `Tween` or `Bezier` transition with a `DurationSec` of 0 waits its `DelaySec`, and the stagger a parent or
  `V.AnimatePresence` gives it, before it lands on its pose, as Framer Motion's instant transitions and Velvet's instant
  springs do. It landed at once, and an exit removed the child at once.
