### Fixed

- A removed component's `UseEffect` cleanup runs behind that of an updated component ahead of the Fragment or list it was
  removed from, as in React. Before, it ran first.
