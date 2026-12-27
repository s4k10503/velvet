### Changed

- Unmounting many sibling Portals together no longer costs the square of their count where their children hold
  components and a component stands beside the Portals. Each removal read every component mounted on the target the
  Portals share to move the ones behind it; those now move once for all the Portals that leave together. Where the
  Portals have no component beside them, or each sits in an element of its own, a removal still reads the target's
  components, and no longer reads every row of the target besides.
- Reordering keyed children takes less time: moving a child reads its container's row record fewer times and no longer
  works out again which kind of child it is. Reversing 100 keyed children took about a fifth less in the benchmark.
