### Fixed

- A `V.VirtualList` node handed back by instance no longer calls its `renderer` again for the rows it has rendered, so
  only a row with work of its own renders again, where every visible row rendered again. Two shapes that did: a
  `Memoize` component whose whole output is the list bailing out while its parent renders, and a component that
  renders again with the list beside a `null` in its output. React skips an element it is handed back and renders
  below it only the components with work or a changed context.
