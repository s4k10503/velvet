### Fixed

- A `has-[…]:` element and an element using a structural variant (`first:`, `last:`, `only:`, `odd:`, …) now match
  again after a write the application makes through a ref, as `:has()` and the structural pseudo-classes match the
  tree after a script's change. A class added to or removed from a descendant, a toggle set with
  `SetValueWithoutNotify`, and a child added, removed or moved left the match as it was until a render of the tree
  re-derived it; each is now matched at a later update of the panel. This holds for a tree mounted into an element
  before that element joins a panel, and for the elements a `V.Portal` puts on another panel.
