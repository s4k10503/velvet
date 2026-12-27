### Fixed

- A `V.Motion` whose mount enter has nothing to animate now calls `onEnterComplete` once its render has committed. It
  used to be called while the render was still going, so a render that suspended and rendered again called it twice.
