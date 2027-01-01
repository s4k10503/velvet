### Fixed

- An `exit` pose a child already rests at, while a `UseAnimate` animation still moves one of its values, takes that value
  from where the animation has it, as in Framer Motion. Before, the exit completed at once.
