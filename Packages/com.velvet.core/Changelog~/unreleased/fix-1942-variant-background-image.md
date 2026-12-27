### Fixed

- `bg-[addr:<key>]` behind a variant (`dark:`, `hover:`, `md:`, `group-hover:`, `data-[…]:`), in `whileHoverClass` and
  its siblings, and on a field control, whose input box takes it, shows its image. It showed nothing.
- A `bg-[addr:<key>]` image comes back once a gradient behind a variant stops matching. It stayed off.
- Of a `bg-[addr:<key>]` image and a gradient on one element the image shows, as Tailwind orders the two rules. Which one
  showed depended on whether the image was there at mount or added later.
- Of two gradient shapes behind one variant the one Tailwind emits last shows, as without a variant:
  `hover:bg-linear-to-r hover:bg-conic` is conic.
