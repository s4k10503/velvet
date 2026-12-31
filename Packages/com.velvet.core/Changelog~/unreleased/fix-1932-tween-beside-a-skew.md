### Fixed

- A `Tween` enter or label change that skews its `V.Motion` moves the rest of the pose on UI Toolkit's transition, as an
  exit does. Before, a value only the transition can move, such as a color a stylesheet of the project's sets, landed as
  the play started.
- A label change that interrupts a `Tween` out of a skew leaves the angle to finish on that `Tween`, or, where it names a
  skew itself, takes it from the angle shown rather than from the one before the first change.
- An exit to a color of the theme moves the color there under `Spring` and `Bezier` too where the `V.Motion` has an
  important class such as `!bg-[#ff0000]`.
- An exit times a value by a per-property transition that names its shorthand, such as `flex` for `grow`.
