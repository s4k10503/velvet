### Fixed

- A `V.Motion` play that interrupts another holds what it changes until its stagger and delay have passed in the cases
  that jumped or drifted: a `Tween` enter replayed over a running exit, a `Tween` label change over a running one, and an
  enter with bracket values removed before the panel first styled it.
- A `Spring` or `Bezier` exit, and any exit under `PopLayout`, leaves a value it does not name running to where the
  `Tween` enter it replaces was taking it. Before, the value jumped there or stopped for the exit's delay.
- A `Spring` or `Bezier` exit changes `blur-*`, `backdrop-*` and the classes it cannot animate when its delay has passed
  rather than as the delay begins. The `DelaySec` of a `Tween` holds the classes no transition moves as a stagger does.
- A `backdrop-*`, or a filter with timing of its own, reversed part way by a pose swap takes the shortened time the
  reversal of other values takes, where it ran its full duration.
- A `Spring` or `Bezier` mount enter reads the element's own classes under the theme of the ancestors it mounts in, and
  travels to a class its `animate` pose leaves uncovered. Before, it could end at another value and jump.
- A `Spring` or `Bezier` mount enter that waits for its element to be styled starts on an editor panel that updates
  without repainting.
