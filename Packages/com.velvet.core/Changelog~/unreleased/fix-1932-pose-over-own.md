### Fixed

- A value a `V.Motion` pose gives now shows over the one its own `className` gives at rest too, as Framer Motion's `animate` does.
  A bracket value, a `hover:` or another variant of the `className` used to take it back once the play ended, and such a value
  was not animated. Write it as important (`!opacity-50`) to keep it over every pose.
- A variant exit's bracket value (`exit` to `opacity-[0]`) now shows over a `whileHoverClass` or `whileTapClass` that holds
  the value when the Motion leaves. It used to stay at the gesture's value until it was removed.
- A `Spring` or `Bezier` variant exit of a Motion at rest starts from the value such a gesture class shows, rather than from
  the one of the pose under it.
- On an element with `transition-filter`, a filter that changes between a `blur-*` or another filter utility and the one a
  stylesheet rule gives now goes from the one to the other. It used to fade through no filter and jump at one end.
- A child of a `V.AnimatePresence` that comes back with another `exit` pose, once its own exit is over and a Motion inside it
  still leaves, no longer keeps what the old pose wrote.
