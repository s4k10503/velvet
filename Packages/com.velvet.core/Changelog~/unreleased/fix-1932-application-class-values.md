### Fixed

- A scale or a rotation that a class of the project's own stylesheet writes moves along the play beside a skew, and an
  exit to one lets a skew under way go on, as in Framer Motion. Before, it landed at once, and the exit ended the skew.
- A label change to one axis of a scale lets the other run on where the element has a skew of its own, as in Framer Motion.
  Before, it took both.
