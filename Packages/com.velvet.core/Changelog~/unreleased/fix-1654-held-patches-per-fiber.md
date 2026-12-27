### Fixed

- The element patches a parked transition holds back are now written when that transition's own render completes,
  no longer when an unrelated render finishes or
  suspends. Before, a held patch could overwrite a newer update the patched component had rendered meanwhile; a
  component that suspended elsewhere dropped the held patches, leaving the transition's first rows at their old
  values for good; and one of two parked transitions that completed first stayed partly unshown until the other
  did.
- A held patch no longer shows on an element that has left the tree since, which could show the old text on a
  pooled element: one whose parked component was removed, or one its own component replaced.
- A `V.Motion` that a parked transition raises or lowers by its z-index no longer moves before the transition
  completes.
