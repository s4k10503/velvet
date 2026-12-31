### Changed

- Rings and outlines, backdrop filters, lengths in relative units, `inherit` and `currentcolor` colours,
  container-query variants and classes that read a custom property no longer check their element on every frame while
  nothing on its panel changes, except every 250 ms.

### Fixed

- A ring added to an element whose `animate-pulse` already runs no longer trails the element's opacity by a frame.
