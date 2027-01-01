### Fixed

- An `exit` pose a child already rests at, while a `UseAnimate` animation still moves one of its values, takes that value
  from where the animation has it, as in Framer Motion. Before, the exit completed at once.
- A pose along one axis of a translate lets a `UseAnimate` animation of the other run on, as in Framer Motion.
- A sequence segment or a delayed call of `UseAnimate` still to begin ends with the value it would move, where a pose or a
  later call takes that value, as in Framer Motion. Before, it began over the play that had taken it.
