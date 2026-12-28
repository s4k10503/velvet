### Fixed

- `leading-6` and the slash of `text-sm/6` are multiples of a project's `--spacing`, and `leading-gutter` reads
  `--spacing-gutter`. They kept the default 4px step.
- A theme class two prefixes read (`inset-s-5` with `--spacing-s-5` declared) orders each of its rules among the
  others behind `[&>*]:`, as it does on the element itself.
- A theme variable named as a utility with a default meaning adds to it or takes it over: `border-x-2` with
  `--color-x-2` declared is a width and a colour, `rounded-t-lg` with `--radius-t-lg` rounds the top by its step and
  the other corners by the key, and `border-2` with `--color-2` is the colour alone. `font-*` reads `--font-*` ahead of
  `--font-weight-*`, `shadow-sm` stays the shadow beside `--color-sm`, and `basis-*` reads `--container-*`.
- `ring-2` draws no ring where the theme declares `--color-2`, and `shadow-md` no shadow where it clears `--shadow-*`.
- Which class of a list sets an edge is decided with the project's theme values. With `--spacing: 3px`, `p-13 pt-2`
  took the default 8px at the top, and with `--spacing-s-5` declared, `inset-s-5` beside `left-2` lost every edge.
- A stylesheet class Tailwind emits later wins over a value the theme gives: `rounded-pill rounded-b-none` has square
  bottom corners with `--radius-pill` declared.
- A sheet attached, edited or removed after an element is mounted changes `border-2`, `p-4`, `ring-2`, `shadow-md` and
  a `[&>*]:` payload as it changes the other theme classes. They kept their old meaning until the class list changed.
- `--*: initial` keeps `leading-none`, `shadow-none`, `rounded-none`, `rounded-full` and `p-px`. `p-0-5` follows
  `--spacing`, and `p-1.3` and the line height of `text-sm/px`, which Tailwind has no rule for, do nothing.
- `gap-*`, `grid` and `divide-*` on a `V.VirtualList` stay without effect where a theme key or a variant such as `md:`
  gives them. They moved the list's spacer and row container, which are the scroll view's only children.
- `pointer-events-none` and `pointer-events-auto` on a `V.VirtualList` apply without a variant in front of them.
