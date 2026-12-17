### Fixed

- When one render dropped rows at two turns of one container — a row of the outer component and a row of a
  component it holds — the inner turn's row was taken off the panel first. The container's deletions are now
  chained in turn order, outer before inner, so the outer component's row leaves first, as React commits a
  fiber's deletions ahead of its children's.
- When one render removed Portals and elements a component declared side by side, a Portal's children could leave the
  panel before the elements declared ahead of it. They now leave at the Portal's place, behind the elements ahead of
  it, as React removes deleted siblings.
- When a removed Portal's child held another Portal, that child could leave the panel before the inner Portal's
  children. The inner Portal's children now leave first, as React removes what is inside an element before the element.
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
- When a Suspense hide's cleanup swapped in a row ahead of a Portal's rows in the element the Portal targets,
  the hide took the Portal's later rows down ahead of its first row. The hide now takes a Portal's rows down
  in the order they stood when the hide began, first row first.
