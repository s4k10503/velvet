### Fixed

- A `V.Motion` play that interrupts another holds what it changes until its stagger and delay have passed in the cases
  that jumped or drifted: a `Tween` enter replayed over a running exit, a `Tween` label change over a running one, and an
  enter with bracket values removed before the panel first styled it.
- A label change made while an earlier `Tween` one, or a `Tween` mount enter, still waits for its stagger starts from the
  pose on screen, its bracket values included. Before, it showed or started from values of the pose that had not been
  shown.
- A `Spring` or `Bezier` exit, and any exit under `PopLayout`, leaves a value it does not name running to where the
  `Tween` enter it replaces was taking it. Before, the value jumped there or stopped for the exit's delay.
- A `Spring` or `Bezier` enter, label change or exit changes `blur-*`, `backdrop-*` and the classes it cannot animate as
  the first of its values starts rather than as its delay begins. The `DelaySec` of a `Tween` holds the classes no
  transition moves as a stagger does, up to the shortest delay its `PropertyOverrides` name.
- A `Spring` or `Bezier` exit cancelled during its delay leaves the values of the unfinished enter it replaced to go on
  to rest from where they were. Before, they jumped there.
- A `Spring` or `Bezier` exit that replaced an unfinished `Tween` enter and is cancelled under way returns to the resting
  pose. Before, it returned to where the enter had been interrupted and jumped from there.
- A `backdrop-*`, or a filter with timing of its own, reversed part way by the pose swap of a `Tween` takes the shortened
  time the reversal of other values takes, where it ran its full duration.
- The layer a `backdrop-*` paints on leaves the tree once a transition to no backdrop has ended.
- A `Spring` or `Bezier` mount enter reads the element's own classes under the theme of the ancestors it mounts in, and
  travels to a class its `animate` pose leaves uncovered. Before, it could end at another value and jump.
- A `Spring` or `Bezier` mount enter that waits for its element to be styled starts on an editor panel that updates
  without repainting.
- A label change of zero duration to a pose with a `bg-[addr:<key>]` image keeps that image once the `Spring` or `Bezier`
  play it interrupts has ended. Before, the image of the pose that play was heading for came back.
