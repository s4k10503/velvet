### Fixed

- A `V.Motion` with an `animate` pose whose key comes back mid-exit plays that pose from where the exit had brought it, on
  the pose's own transition, delay and stagger, and calls `onEnterComplete` once it is there, as in Framer Motion. Before,
  it went back on the exit's timing, every child at once, with the callback at the start, and one whose own exit had ended
  jumped to its `animate` pose.
