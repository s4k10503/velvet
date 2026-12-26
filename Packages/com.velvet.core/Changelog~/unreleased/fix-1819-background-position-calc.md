### Fixed

- `bg-position-[…]` and `bg-[…]` take a math function mixing a percentage with a length, such as
  `calc(50%+10px)`, the percentage being of the box less the image as CSS takes it. These were declined.
