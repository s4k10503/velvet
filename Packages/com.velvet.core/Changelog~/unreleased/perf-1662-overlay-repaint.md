### Fixed

- An element that clips its content and has a dashed or dotted border, a shadow or a dashed divider no longer has that
  paint drawn again on every frame while nothing on its panel changes.
- A shadow at rest keeps its picture when many differently sized shadows are drawn after it, as one that animates its
  size does. The picture was destroyed while still in use.
