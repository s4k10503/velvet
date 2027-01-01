### Fixed

- A class of the project's own stylesheet in a pose is taken value by value, as in Framer Motion: an exit's leaves the
  values it does not write where the `animate` pose has them, its keywords are set ahead of a delay the rest waits, and it
  shows over such a class in the Motion's own `className`. Before, each was swapped whole, and the order of the stylesheet
  decided which showed.
- A scale or a rotation that such a class writes moves along the play beside a skew, and an exit to one lets a skew under
  way go on, as in Framer Motion. Before, it landed at once, and the exit ended the skew.
- A label change to one axis of a scale lets the other run on where the element has a skew of its own, as in Framer Motion.
  Before, it took both.
