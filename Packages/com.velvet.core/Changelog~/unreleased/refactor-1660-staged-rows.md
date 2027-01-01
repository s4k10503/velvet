### Fixed

- `pointer-events-none` in another tree reaches a row that a component inside a `V.Portal` into it adds in a render of its
  own: the row took pointers until either tree rendered around it.
