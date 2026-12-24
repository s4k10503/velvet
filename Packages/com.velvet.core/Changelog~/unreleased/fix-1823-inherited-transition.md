### Fixed

- An element that inherits a property while an ancestor transitions it, and has a transition of its own for it, now
  starts that transition at the ancestor's style change and runs it to the ancestor's end value on its own duration,
  delay and curve, as CSS does. UI Toolkit restarted it toward each value the ancestor passed through, so it trailed the
  ancestor, and started it only once the ancestor's delay had passed.
