### Fixed

- A `V.Motion` play sets a keyword of its pose, such as `absolute`, `justify-end` or `italic`, a `z-*` and a `bg-[url]` as
  it starts, as Framer Motion sets a value it cannot animate; behind a `BeforeChildren` or `AfterChildren` wait, once that ends. Before, a `Tween` held them until its stagger had passed.
- A class that a pose and the `className` of the same `V.Motion` both name stays when the play leaves that pose. Before,
  the element lost it. Where the pose played to overrides such a class, the class applies again once a later pose does not.
