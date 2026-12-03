### Fixed

- A `Tween` enter of a Motion not yet styled on its panel swapped to its `animate` pose at the first scheduler
  update 16 ms of the panel's clock after the play, a frame or more after the style pass that gave it its `initial`
  pose wherever frames are shorter than that. It now swaps at the first scheduler update after that style pass, and
  still after 16 ms where the panel updates its scheduler without styling the element.
