### Fixed

- The element patches a parked transition holds back are now written when that transition's own render completes,
  when a component it rendered renders again (for the elements of that component and those below it), or ahead of
  a patch the next render writes at once to the same element; no longer when an unrelated render finishes or
  suspends. Before, a held patch could overwrite a newer update the patched component had rendered meanwhile; an
  update elsewhere under a root whose own transition had parked was not shown until that transition completed; a
  component that suspended elsewhere dropped the held patches, leaving the transition's first rows at their old
  values for good; and one of two parked transitions that completed first stayed partly unshown until the other
  did.
- A held patch no longer shows on an element that has left the tree since, which could show the old text on a
  pooled element: one whose parked component was removed, or one its own component replaced.
- A `V.Motion` that a parked transition raises or lowers by its z-index no longer moves before the transition
  completes.
- An element wrapping a child that returns to `AnimatePresence` from its exit keeps the transition duration of the
  enter it plays when the same render removes a `duration-[...]` class from it.
