### Fixed

- A `Spring` or `Bezier` play, or a `Tween` a driver runs, slides to and from a translate measured on the element, such as
  `translate-x-[calc(100%+16px)]`. Before, it landed there at once, or stood still until the end where the pose named the
  other axis too, and an exit that changed nothing else ended without its delay or stagger.
- Such a play slides between a translate in pixels and one in percent. Before, that axis landed at once.
- A `Spring` or `Bezier` play between a length in pixels and one in percent moves in pixels, as in Framer Motion, so
  resizing the element or its parent meanwhile does not move where it is heading. Before, it moved in the target's unit.
- What waits for a `V.Motion` mounted along with it (`BeforeChildren`, `AfterChildren`) waits for a slide measured on the
  element and for a distance in a `--spacing` a class above declares. Before, it started without the slide, and by the
  root's spacing.
- A child re-added during its `PopLayout` exit keeps a size a variant such as `dark:w-[120px]` gives it. Before, it lost
  the size until the variant changed.
