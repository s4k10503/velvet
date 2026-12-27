### Fixed

- An exit that replaces an unfinished `Spring` or `Bezier` enter, or a `Tween` one a driver runs, leaves a value it does
  not name going on to where that enter was taking it, on the enter's own timing: a skew, a `shadow-*` and a
  `bg-gradient-*` among them, after the rest of its wait where the enter still had one. Before, the value jumped to rest
  or restarted on the exit's timing.
- An exit that moves a translate or a scale along one axis to a plain length or number, as a toast that came in along y and leaves along x, lets an
  unfinished enter go on along the other. Before, the other axis stood still until the exit's slot and then started over.
- An exit that replaces an enter still waiting for its slot, and moves one side of a `p-16`, holds that side and lets
  the other three head for rest. Before, all four waited.
- A class of an application's stylesheet in a `V.Motion` pose holds the values its rules write through the play's
  delay. Before, it held every value neither pose's other classes write. One on the element itself that writes a value
  the exit uncovers has that value held.
- A `Tween` exit to a `skew-*` animates the values of its pose the Bezier driver cannot read, an application class's
  color among them, on UI Toolkit's transition. Before, they landed at once.
- A `Spring` or `Bezier` play puts a translate the element has to measure, such as `translate-x-[calc(100%+16px)]`, where
  the class says. Before, it drew that axis at zero until it ended.
