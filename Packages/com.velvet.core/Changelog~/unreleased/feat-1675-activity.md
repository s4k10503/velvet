### Added

- `V.Activity(mode, children)`, React 19's `<Activity>`: `ActivityMode.Hidden` keeps its children's state and elements
  with `display: none` and cleans their layout and passive effects and refs up, and `ActivityMode.Visible` shows them and
  sets those up again. The children of a hidden one render behind all other work, so a screen can be prepared before it
  is shown or kept for a return to it.
