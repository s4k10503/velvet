### Fixed

- A `V.VirtualList` row or a component rendering on its own, behind one node instance placed at several places,
  read the Providers it was created under, or those around another of the places. It now reads the Providers around
  its own place as they currently are, also where the node is a `V.Suspense` that has suspended at only some of the
  places, or a `V.AnimatePresence` with a removed child still exiting at more than one.
