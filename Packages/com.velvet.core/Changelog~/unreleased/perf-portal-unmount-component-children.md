### Changed

- Unmounting many sibling Portals whose children hold components takes less time: from a third to two thirds less for
  1000 of them, measured. Taking down each such component no longer reads every row of the target the Portals share, and where a
  component stands beside the Portals, the components on the target move once for all the Portals that leave together
  rather than once for each. Portals with no component beside them, or each in an element of its own, still have a
  removal read the target's components.
- Reordering keyed children takes less time: moving a child reads its container's row record fewer times and no longer
  works out again which kind of child it is. Reversing 100 keyed children took about a fifth less in the benchmark.
