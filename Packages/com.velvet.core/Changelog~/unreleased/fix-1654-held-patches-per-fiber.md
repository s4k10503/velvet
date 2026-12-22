### Fixed

- The element patches a parked transition holds back are now written when that transition's own render completes,
  and no longer when some other render finishes or waits for them. Before, a held patch could overwrite a newer
  update the patched component had rendered meanwhile; an update elsewhere under a root whose own transition had
  parked was not shown until that transition completed; a component that suspended elsewhere dropped the held
  patches, leaving the transition's first rows at their old values for good; and one of two parked transitions
  that completed first stayed partly unshown until the other did.
- A held patch is no longer written to an element that has left the tree since: one whose parked component was
  removed, or one its own component replaced, which could otherwise show the old text on a pooled element.
- A `V.Motion` that a parked transition raises or lowers by its z-index no longer moves before the transition
  completes.
- An element wrapping a child that returns to `AnimatePresence` from its exit keeps the transition duration of the
  enter it plays when the same render removes a `duration-[...]` class from it.
