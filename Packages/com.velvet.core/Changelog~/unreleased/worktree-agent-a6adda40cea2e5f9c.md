### Fixed

- A change to the classes, props or events of a relocated `z-*` element, a relocated `V.Motion`, or a `V.VirtualList`'s own `ScrollView` is now written where the render commits, as other elements' changes already are: a component rendered later in the same pass reads the old value, and a time-sliced transition that has not finished does not show the new one.
