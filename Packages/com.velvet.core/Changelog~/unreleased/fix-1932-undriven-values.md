### Fixed

- A `Spring` and a `Bezier` move a filter, a `backdrop-*`, a `grow`, an em letter spacing and a value only a project's
  stylesheet declares along the play's curve. Before, each landed with the pose, and one an unfinished enter was moving
  went on at the enter's timing under such an exit.
- A `BeforeChildren` parent on a `Spring` or a `Bezier` whose pose moves such a value holds its children until it has
  played, on its own `PropertyOverrides` entry where it has one.
