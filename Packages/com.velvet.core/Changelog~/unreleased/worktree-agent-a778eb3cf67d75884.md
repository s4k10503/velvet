### Fixed

- A tween enter or exit on a panel that updates its scheduler without styling the element now shows its transition, rather than first styling the element at its target pose.
- A preset exit now starts from the pose the element shows, rather than moving it to the preset's from-pose: a staggered one no longer drifts there while it waits, and one on a driven clock (a `MotionClock` other than the panel's, a `PopLayout` ghost, a sequence or a repeat) no longer starts there.
