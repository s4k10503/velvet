### Fixed

- When one render dropped rows at two turns of one container — a row of the outer component and a row of a
  component it holds — the inner turn's row was taken off the panel first. The container's deletions are now
  chained in turn order, outer before inner, so the outer component's row leaves first, as React commits a
  fiber's deletions ahead of its children's.
- A deferred deletion holding Portals and rows took every Portal row off the panel before any of the deleted
  element's own rows. Such a deletion is now taken down child by child, so the Portal rows and the element's
  own rows leave interleaved in tree order.
- Rows a VirtualList range change took out of view left the panel last first. They are now removed first to
  last, in the order they stood in the list.
- Rows a desync recovery rebuild took out left the panel last first. They are now removed first to last, in
  the order they stood in the range.
- Rows a range take-back removed left the panel last first. They are now removed first to last, in the order
  they stood in the range.
- Rows a recorded clear removed left the panel last first. They are now removed first to last, in the order
  they stood in the container, as an immediate clear removes them.
- When the first of two removals a pass recorded threw before its row left the panel, the second removal
  took the row beside the one it named. A recorded removal now takes the row it recorded, at the index that
  row holds when the removal applies.
