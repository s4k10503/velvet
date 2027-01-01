### Fixed

- A filter, a backdrop, `grow` or another value Velvet does not animate itself now moves with a `V.Motion` play that repeats,
  is on a sequence's playback, is on a `MotionClock` other than `Realtime`, or exits inside a `PopLayout` ghost. It used to
  change at once as the play started.
