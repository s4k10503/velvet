### Changed

- A PopLayout exit's pin out of flow, and the restore that returns a cancelled exit's child to the flow, are
  now written where the walk's commit applies its removals and reorder rather than in the walk itself: a
  pass that parks or is discarded leaves the child's geometry as it was, and a committed pass pins or
  restores it with the rest of that commit's host writes.
- An AnimatePresence exit or enter now starts where the pass's recorded host writes apply rather than in
  the walk that decided it: a transition pass that parks after rendering a presence change starts no exit
  and no enter until the pass commits, and the starts then run in the order the walk queued them. An exit
  that animates nothing and so completes inside its start settles after that commit, in the passive flush,
  as it did when its completion fired during the walk.
