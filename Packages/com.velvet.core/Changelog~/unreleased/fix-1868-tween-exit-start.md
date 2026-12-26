### Fixed

- A tween enter or exit on a panel that updates its scheduler without styling the element now shows its transition, rather than first styling the element at its target pose.
- A preset exit now starts from the pose the element shows, rather than moving it to the preset's from-pose, on a driven clock (a `MotionClock` other than the panel's, a `PopLayout` ghost, a sequence or a repeat) too.
- A preset or variant exit that replaces an unfinished enter on a driven clock or with a `Bezier` transition now starts from the pose the enter had reached.
