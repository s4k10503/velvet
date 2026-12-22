### Fixed

- When one render dropped a row of a component and a row of a component inside it, the inner component's row left the
  panel first. Where neither row has a `z-*` or `order-*` class, the outer component's row now leaves first, as React
  commits a component's deletions ahead of its children's.
- When one render removed Portals and elements a component declared side by side, a Portal's children could leave the
  panel before an element declared ahead of the Portal. Where that element has no `z-*` or `order-*` class, it now
  leaves first, as React removes deleted siblings.
- When a removed Portal's child held another Portal, that child could leave the panel before the inner Portal's
  children. An inner child with no `z-*` or `order-*` class now leaves first, as React removes what is inside an element
  before the element.
- Rows a VirtualList range change took out of view left the panel last first. They are now removed first to
  last, in the order they stood in the list.
- Rows a desync recovery rebuild took out left the panel last first. Those with no `z-*` or `order-*` class are now
  removed first to last, in the order they stood in the range.
- Rows a range take-back removed left the panel last first. Those with no `z-*` or `order-*` class are now removed
  first to last, in the order they stood in the range.
- Rows a recorded clear removed left the panel last first. They are now removed first to last, in the order
  they stood in the container, as an immediate clear removes them.
- When a removal threw before its row left the panel, a later removal in the same update and the same container took
  the row beside its own. A removal behind one that threw now takes its own row.
- When a cleanup run by a Suspense hide put a row into a Portal's target ahead of the Portal's rows, the first of those
  rows was taken down after the rest. Where none of the Portal's rows has a `z-*` or `order-*` class, they are now taken
  down in order.
- When a component at the end of a Portal's children replaced its root element on its own render, and another Portal on
  the same target reused the replaced element, unmounting the first Portal removed the other Portal's row. Where the
  new root has no `z-*` or `order-*` class, that row now stays.
- When a component inside a Portal added or removed rows on its own render, the Portal could lose count of its rows:
  unmounting it left one of its rows behind or removed a row of another Portal on the same target, and a row that an
  empty Portal there gained later could land among the first Portal's rows. The Portal now counts the change once.
