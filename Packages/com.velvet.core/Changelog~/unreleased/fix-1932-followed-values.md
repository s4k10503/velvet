### Fixed

- A filter, a backdrop, `grow` or another value Velvet does not animate itself now moves with a `V.Motion` play that repeats,
  is on a sequence's playback, is on a `MotionClock` other than `Realtime`, or exits inside a `PopLayout` ghost. It used to
  change at once as the play started.
- A `PropertyOverrides` entry of a `V.Motion` play that repeats without end runs once, as in Framer Motion. It started over each
  time the play came round, and one longer than that never arrived.
- A value a gesture class takes out of such a play stays where the gesture has it, and goes back once as the gesture ends.
