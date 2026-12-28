### Fixed

- A stylesheet attached, edited or removed while a `V.Motion` enters, changes label or leaves changes what the classes of
  its poses mean, as it does for a Motion at rest. Before, `border-2` in a pose stayed a width under a sheet that declares
  `--color-2` until the next render, and one that had been a color could stay on the element after the play. A preset
  play's classes follow too.
