### Fixed

- `V.Memo` skipped its component without calling `areEqual` where the parent built a new node with the props
  instance the last one carried. It now asks `areEqual` about every new node whose props and whose last props
  are not null, as React does about every new element, so one returning `false` renders. A node the compiler or
  a memo hands back is still skipped without the call.
