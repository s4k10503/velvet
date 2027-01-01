### Fixed

- A removed component's `UseEffect` cleanup runs behind that of an updated component ahead of the Fragment or list it was
  removed from, as in React. Before, it ran first.
- A child other code puts among the children of an element Velvet renders no longer takes the place of one of Velvet's.
  Before, a child put ahead of them was patched or removed as if Velvet had rendered it, and one appended stayed behind
  the children that element, or a Portal on it, gained later, which React puts at the end.
- The children of `V.Custom<T>` stand behind what `T`'s constructor put into itself. Before, they stood ahead of it: a
  `V.Custom<Toggle>` showed its children in front of its check mark.
- A time-sliced render that is paused while other code adds, moves or takes out children of an element it is rendering,
  a Portal's target among them, ends with its own children in React's order. Before, one could end up in the wrong
  place, stay on screen after the render that removed it, or make the render throw.
- Two mounted trees that render into one element, through a Portal each or a Portal and the element's own children, keep
  their children where a time-sliced render of one ends while one of the other is paused.
- A label or other pooled element that other code moves into an element of its own while a paused render is removing it
  stays there. Before, a later render could take it back out to show something else.
