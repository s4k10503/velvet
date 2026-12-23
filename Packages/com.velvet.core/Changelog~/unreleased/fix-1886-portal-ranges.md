### Fixed

- When a `z-*` or `order-*` class made an element among a Portal's rows leave or return to the slot it stands in, the
  Portal could lose track of its rows: unmounting it left that element on the target, or removed a row of another
  Portal or of other code.
- A component inside a Portal that began a render of its own after other code had added or removed a row ahead of the Portal's
  rows patched a row that was not its own.
