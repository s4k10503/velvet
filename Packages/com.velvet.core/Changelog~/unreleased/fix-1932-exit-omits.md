### Fixed

- A value of a `V.Motion`'s `animate` pose that its `exit` pose omits stays as it is while the child leaves, as in Framer
  Motion. Before, the exit took the whole `animate` pose off, so a width beside an exit's `opacity-0` went with it. An
  `exit` pose with no class now unmounts the child at once instead of after its duration.
