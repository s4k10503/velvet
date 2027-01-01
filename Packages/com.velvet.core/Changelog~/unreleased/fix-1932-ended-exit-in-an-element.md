### Fixed

- A `V.AnimatePresence` inside an element handed to a component as a child, as `V.Activity(mode, new[] { V.Div(...) })` is,
  lets go of a child whose exit has ended. Before, the child stayed until the component that made the element rendered again.
