### Fixed

- A row a `V.Suspense` or a `V.Activity` hides no longer stays invisible after the reveal when a `clip-path-*` class was added to it or removed from it meanwhile, when its `V.Anchored` was removed, or when it stopped being a drag overlay.
- A component inside a row a `V.Suspense` hides sets its layout effects, refs and imperative handles up again at the reveal where a `clip-path-*` class was added to the row or removed from it meanwhile.
- A `V.DragOverlay` in a hidden subtree no longer shows its preview beside the fallback when a drag starts, and one hidden during a drag no longer stays shown after a drag that ended while it was hidden.
- A layer `V.Portal` whose `focusOrder` changes while it is hidden takes the Tab stop of the new order once it is revealed.
- A `V.Suspense` that renders again behind its fallback no longer writes `display: none` again to children it has already hidden.
