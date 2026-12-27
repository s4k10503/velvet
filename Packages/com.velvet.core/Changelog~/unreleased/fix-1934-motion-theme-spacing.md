### Fixed

- A `V.Motion` pose naming a spacing class travels to the value the class resolves to under the project's theme. With
  `--spacing: 3px`, a play to `p-4` headed for 16px and jumped to 12px when it settled, and a named step such as
  `p-gutter` was not animated at all. A class whose `--text-*` or `--radius-*` variable the project declares again is
  read the same way.
- A `V.Motion` pose overrides a base class of the project's spacing scale, as it does a bracket: a base `pt-gutter`
  beside a pose `p-8` held the top edge.
- A tween enter or exit whose pose names a spacing class of the project's theme shows that pose, which it left out.
- Where no other class sets an inset, `inset-s-5` beside a declared `--spacing-s-5` gives the start edge the `5` step and the other edges `--spacing-s-5`,
  as Tailwind's two rules do. The other inset, `gap-x-*` / `gap-y-*` and `translate-x-*` / `translate-y-*` utilities follow it.
