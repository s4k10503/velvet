### Fixed

- A `Tween` play that takes a value back to where the play it interrupts started it, such as an exit cutting its enter
  short, runs for its own duration, as in Framer Motion. Before, UI Toolkit shortened it to the part already covered.
