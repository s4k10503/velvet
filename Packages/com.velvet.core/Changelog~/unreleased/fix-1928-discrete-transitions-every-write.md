### Fixed

- Under an element Velvet renders into, a property UI Toolkit can only switch, such as `justify-content`, takes its new
  value in the frame that changes it, and sends no transition event for it, in the cases that still switched a frame
  late: a value written to `style`, a stylesheet attached while the tree is up, an inline `transition-duration` or a
  timing class the application adds through a ref, an element the application adds itself, and a part a control builds,
  the text input a `selection:` utility draws over among them.
