### Fixed

- When one render dropped rows at two turns of one container — a row of the outer component and a row of a
  component it holds — the inner turn's row was taken off the panel first. The container's deletions are now
  chained in turn order, outer before inner, so the outer component's row leaves first, as React commits a
  fiber's deletions ahead of its children's.
