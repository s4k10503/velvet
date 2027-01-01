### Fixed

- Rows of a Portal declared inside another Portal's children on the same target keep the place React gives them when either
  Portal gains, loses or moves a row. Before, a row the outer Portal gained could land inside the inner one's, and an
  update of one could patch the other's rows, or never end and overflow the stack.
- A row a Portal gains goes ahead of the next of the Portal's own rows that stays, or behind every rendered child of the
  target, whichever other Portal or the target itself has it. That is where `createPortal` puts it on a target with no
  child of other code's. A child the target gains is placed the same way. Before, each Portal's rows were kept in one
  unbroken run, behind the target's own.
- A keyed reorder moves as few children as the new order takes and, among as few, the ones React moves. Beside rows of a
  Portal or children of other code, or where an effect, a cleanup or a ref would see the children half placed, it moves
  the ones React moves even where those are more. Before, which ones moved could differ from React's in both cases, so
  the rows of Portals sharing a target ended in another order than React's.
- A child a keyed reorder moves stays on its panel, so a transition on it goes on and it keeps a pointer it captured.
  Before, moving it took it off the panel and put it back, which ended both.
