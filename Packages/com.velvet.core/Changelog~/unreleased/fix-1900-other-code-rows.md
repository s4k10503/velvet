### Fixed

- On a Portal target that other code also writes to, a Portal that renders nothing no longer ends up a row off
  after components ahead of it, or a patch of a Portal ahead of it, caught up with those writes, and a
  time-sliced render inside a Portal resumes onto its own rows when a row is added ahead while it is paused.
