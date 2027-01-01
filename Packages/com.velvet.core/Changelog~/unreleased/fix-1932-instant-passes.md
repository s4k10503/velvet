### Fixed

- A `Tween` or `Bezier` pose transition with a `DurationSec` of 0, a `Repeat` and a `RepeatDelaySec` plays its passes, as
  in Framer Motion, rather than landing at once and repeating nothing.
