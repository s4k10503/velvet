### Fixed

- A change to a relocated `z-*` element, to a relocated `V.Motion` with no `layoutId`, or to the classes and events of a `V.VirtualList`'s `ScrollView` is now written where the render commits, as an ordinary element's change already is: a component rendered later in the same pass reads the old value, and a time-sliced transition does not show the new one until it commits.
