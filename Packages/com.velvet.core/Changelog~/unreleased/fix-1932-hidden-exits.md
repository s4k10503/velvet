### Fixed

- The children a waiting `V.Suspense` hides take no part in the exit of a `V.AnimatePresence` child: they took slots of
  its stagger and held its removal until their own exits had ended.
- A `V.AnimatePresence` child's Motion whose exit lasts no time takes its exit pose at once where another Motion of the child
  is still leaving, as in Framer Motion. Before, it kept its look until the last had left.
