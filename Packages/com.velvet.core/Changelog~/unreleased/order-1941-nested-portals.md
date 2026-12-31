### Fixed

- Rows of a Portal declared inside another Portal's children on the same target keep the place React gives them when either
  Portal gains, loses or moves a row. Before, a row the outer Portal gained could land inside the inner one's, and an
  update of one could patch the other's rows, or never end and overflow the stack.
- A row a Portal gains goes ahead of the next of the Portal's own rows that stays, or to the end of the target, as
  `createPortal` places it, also where another Portal or the target's own children have rows there. A child the target
  gains is placed the same way. Before, each Portal's rows were kept in one unbroken run, behind the target's own.
- A keyed reorder leaves in place the children React leaves: each one that no child now ahead of it stood behind. Where
  two swap, the one that was first moves. Before, Velvet moved as few children as it could, which could be others, so
  the rows of Portals sharing a target ended in another order than React's.
