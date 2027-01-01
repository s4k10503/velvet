### Fixed

- A `V.Motion` whose label changes part way through a play, to a pose that moves a translate or a scale along one axis,
  goes on along the other as it was going. Before, the change took both axes, and the other one jumped or was timed anew.
