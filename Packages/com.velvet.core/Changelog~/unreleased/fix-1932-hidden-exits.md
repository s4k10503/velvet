### Fixed

- The children a waiting `V.Suspense` hides take no part in the exit of a `V.AnimatePresence` child: they took slots of
  its stagger and held its removal until their own exits had ended.
