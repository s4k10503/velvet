### Fixed

- A value a `V.Motion` pose gives now shows over the one its own `className` gives at rest too, as Framer Motion's `animate` does.
  A bracket value, a `hover:` or another variant of the `className` used to take it back once the play ended, and such a value
  was not animated. Write it as important (`!opacity-50`) to keep it over every pose.
