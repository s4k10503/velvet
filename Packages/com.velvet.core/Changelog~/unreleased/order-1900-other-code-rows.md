### Fixed

- A removed component's `UseEffect` cleanup runs behind that of an updated component ahead of the Fragment or list it was
  removed from, as in React. Before, it ran first.
- A child other code puts among the children of an element Velvet renders no longer takes the place of one of Velvet's.
  Before, a child put ahead of them was patched or removed as if Velvet had rendered it, and one appended stayed behind
  the children that element, or a Portal on it, gained later, which React puts at the end.
- The children of `V.Custom<T>` stand behind what `T`'s constructor put into itself. Before, they stood ahead of it: a
  `V.Custom<Toggle>` showed its children in front of its check mark.
