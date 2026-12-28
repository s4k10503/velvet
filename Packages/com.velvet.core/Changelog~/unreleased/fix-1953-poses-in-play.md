### Fixed

- A stylesheet attached, edited or removed while a `V.Motion` enters, changes label or leaves changes what the classes of
  its poses mean, as it does for a Motion at rest. Before, `border-2` in a pose stayed a width under a sheet that declares
  `--color-2` while the play waited its delay, `text-center` kept its alignment there under one that declares
  `--color-center`, and a pose a child was leaving for went to the old meaning. A preset play's classes follow too.
