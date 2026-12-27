### Fixed

- A class of `whileHoverClass`, `whileTapClass` or `whileFocusClass` whose meaning changes with a stylesheet attached,
  edited or removed while the gesture is on, such as `border-2` with `--color-2`, takes the new meaning at once and
  leaves nothing behind when the gesture ends.
