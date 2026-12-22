### Added

- The corner classes `bg-top-left`, `bg-top-right`, `bg-bottom-left` and `bg-bottom-right`.
- `bg-position-[…]` takes CSS's three- and four-value forms and offsets in units the element measures, such as
  `em` and `vw`, and collapses repeated underscores. `bg-[position:…]`, `bg-[percentage:…]` and an untyped
  position such as `bg-[50%]` or `bg-[center_top]` write `background-position`.

### Fixed

- A `V.Motion` pose change between two keyword positions, such as `bg-position-[left]` and
  `bg-position-[right]`, was read as no change.
- A `bg-position-(…)` whose custom property is not set now writes `background-position`'s initial value.
- A position class added or removed during `animate-gradient` or `animate-shimmer` was lost or came back when
  the animation ended.
