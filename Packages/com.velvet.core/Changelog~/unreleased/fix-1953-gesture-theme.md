### Fixed

- A class of `whileHoverClass`, `whileTapClass` or `whileFocusClass`, and one of `whileDraggingClass`, `whileOverClass`
  or `whileDragActiveClass`, whose meaning changes with a stylesheet attached, edited or removed while the gesture or the
  drag is on, such as `border-2` with `--color-2`, takes the new meaning and leaves nothing behind at the end.
