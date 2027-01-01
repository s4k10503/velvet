### Fixed

- An element that a later render uses again is no longer laid out with the size, margin, padding or other layout value
  its last use set through an arbitrary class or an inline style. Before, that could happen where the same style sheet
  rules match both uses.
