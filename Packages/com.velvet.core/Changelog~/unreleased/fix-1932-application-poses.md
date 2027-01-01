### Fixed

- A class of the project's own stylesheet in a pose is taken value by value, as in Framer Motion: an exit's leaves the
  values it does not write where the `animate` pose has them, its keywords are set ahead of a delay the rest waits, and it
  shows over such a class in the Motion's own `className`. Before, each was swapped whole, and the order of the stylesheet
  decided which showed.
