### Changed

- Rings and outlines, backdrop filters, lengths in relative units, `inherit` and `currentcolor` colours,
  container-query variants and classes that read a custom property no longer check their element on every frame while
  nothing on its panel changes, except every 250 ms.

### Fixed

- A ring, a backdrop filter and the dashed border of an element that clips its content no longer trail the element's
  opacity by a frame while a transition or an `animate-pulse` changes it.
