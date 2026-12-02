### Fixed

- An exception an element of a boundary's fallback threw as it attached to the panel, a `refCallback:` the boundary
  gave such an element threw as it was set up, or the cleanup of such a ref threw as a render replaced or dropped it,
  went above the boundary that had caught, and with no boundary there it was reported as uncaught. The boundary now
  takes it and mounts its fallback again, as React captures a placement's or a ref's error from the element's nearest
  mounted ancestor whether or not that boundary has caught; a fallback element that throws on every attach stops at
  the nested-update limit with "Maximum update depth exceeded".
- Where a boundary's fallback threw after its swap had taken its children down, what that takedown threw was still
  dropped in two cases: where the swap was for an error a commit captured, and where a boundary above caught the
  fallback's error in a walk, its own render's or one expanding it, and then showed its own fallback without
  suspending. The boundary that replaces it now reports it after the fallback's error. Such
  an exception's `ErrorInfo.ComponentStack` started at the boundary that swapped rather than at the component that
  threw; it now starts at that component.
