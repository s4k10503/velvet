### Fixed

- `leading-6` and the slash of `text-sm/6` are multiples of a project's `--spacing`, and `leading-gutter` reads
  `--spacing-gutter`. They kept the default 4px step.
- A theme class two prefixes read (`inset-s-5` with `--spacing-s-5` declared) orders each of its rules among the
  others behind `[&>*]:`, as it does on the element itself.
- A theme variable named as a utility with a default meaning is read as Tailwind reads it: `border-x-2` with
  `--color-x-2` declared is a width and a colour, `rounded-t-lg` with `--radius-t-lg` rounds the top by its step and
  the other corners by the key, and `border-2` with `--color-2` is the colour alone. `font-*` reads `--font-*` ahead of
  `--font-weight-*`, `shadow-sm` stays the shadow beside `--color-sm`, and `basis-*` reads `--container-*`.
- `ring-2` or `shadow-md` draws nothing where the project's theme replaces or clears it.
