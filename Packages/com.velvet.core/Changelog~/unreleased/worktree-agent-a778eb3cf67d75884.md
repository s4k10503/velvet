### Fixed

- A tween enter or exit on a panel that updates its scheduler without styling the element now shows its transition, rather than first styling the element at its target pose.
- A preset exit that runs on a driven clock (a `MotionClock` other than the panel's, a `PopLayout` ghost, a sequence or a repeat) now starts from what the element shows, rather than from the preset's from-pose, one replacing an unfinished enter included.
