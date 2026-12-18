### Changed

- A PopLayout exit's pin out of flow, and the restore that returns a cancelled exit's child to the flow, are
  now written where the walk's commit applies its removals and reorder rather than in the walk itself: a
  pass that parks or is discarded leaves the child's geometry as it was, and a committed pass pins or
  restores it with the rest of that commit's host writes.
