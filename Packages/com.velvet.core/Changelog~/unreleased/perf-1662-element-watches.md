### Changed

- Rings and outlines, lengths in relative units, `inherit` and `currentcolor` colours, container-query variants and
  classes that read a custom property no longer check their element on every frame while nothing on its panel changes,
  except every 250 ms.

### Fixed

- A ring added to an element whose `animate-pulse` already ran no longer shows a different opacity than the element on
  each frame.
