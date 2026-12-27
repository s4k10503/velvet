### Fixed

- An exit that replaces an unfinished `Spring` or `Bezier` enter, or a `Tween` one a driver runs, leaves a value it does
  not name going on to where that enter was taking it, on the enter's own timing: a skew, a `shadow-*` and a
  `bg-gradient-*` among them. Before, the value jumped to rest or restarted on the exit's timing.
- An exit that replaces an enter still waiting for its slot, and moves one side of a `p-16`, holds that side and lets
  the other three head for rest. Before, all four waited, as did both axes of a translate when a `Tween` exit moved one.
- A class of an application's stylesheet in a `V.Motion` pose holds the values its rules write through the play's
  delay. Before, it held every value neither pose's other classes write. One on the element itself that writes a value
  the exit uncovers has that value held.
