### Fixed

- A removed component's `UseEffect` cleanup ran ahead of an earlier updated component's where that component
  renders nothing and stands just ahead of the element the removal came out of, or where the removal came out of
  a `V.Portal`. The updated component's cleanup now runs first, as React runs it.
