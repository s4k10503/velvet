### Fixed

- A `V.Motion` leaving to an `exit` pose whose values it already rests at unmounts at once instead of after the exit's
  duration, as in Framer Motion.
- An exit that starts before the enter has finished takes the values both poses name the rest of the way on its own
  timing. Before, they went on at the enter's.
