### Changed

- Rings and outlines, backdrop filters, lengths in relative units, `inherit` and `currentcolor` colours,
  container-query variants and classes that read a custom property no longer check their element on every frame while
  nothing on its panel changes, except every 250 ms.

### Fixed

- A ring, a backdrop filter and the dashed border of an element that clips its content now show the opacity the element
  shows in the same frame while a transition or an `animate-pulse` changes it. They could be one frame behind.
