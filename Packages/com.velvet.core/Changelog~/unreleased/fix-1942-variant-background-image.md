### Fixed

- `bg-[addr:<key>]` behind a variant (`dark:`, `hover:`, `md:`, `group-hover:`, `data-[…]:`), in `whileHoverClass` and
  its siblings, and on a field control, whose input box takes it, shows its image. It showed nothing.
- A `bg-[addr:<key>]` image comes back once a gradient behind a variant stops matching. It stayed off.
- Of a `bg-[addr:<key>]` image and a gradient on one element the image shows, as Tailwind orders the two rules. Which one
  showed depended on whether the image was there at mount or added later.
- Of two gradient shapes behind one variant the one Tailwind emits last shows, as without a variant:
  `hover:bg-linear-to-r hover:bg-conic` is conic.
- A text size behind a variant written with its line height (`dark:text-lg/6`) goes once the variant stops
  matching where an `animate-*` loop ended meanwhile. It stayed on. An inline value behind a variant, such as
  `dark:opacity-[0.5]`, comes back when the loop that covered it ends. It stayed off until the variant matched again.
- A recycled `TextField` keeps nothing on its input box from a `data-[…]:`, `aria-[…]:`, `first:`, `has-[…]:` or
  `supports-[…]:` utility that was on when it unmounted.
- `StyleBackgroundImageResolver.Apply(element, texture)` keeps its image over the element's own unprefixed `bg-*` image
  or gradient until `Clear(element)`, under a variant's or an important one. Whichever was written last showed.
  `Clear` withdraws that image alone, and the element's own shows again. It took off a class's image or a gradient too.
- `bg-[addr:<key>]` in a preset play's classes (`EnterFromClass` and its siblings) shows while the play shows the
  class. It showed nothing.
