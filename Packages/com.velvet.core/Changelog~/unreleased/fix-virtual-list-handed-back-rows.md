### Fixed

- A `V.VirtualList` node handed back by instance no longer renders its visible rows again where no component below the one returning the list has work pending. Two shapes that did:
  a `Memoize` component whose whole output is the list bailing out while its parent renders, and a component that
  renders again with the list beside a `null` in its output. React skips an element it is handed back and renders
  below it only the components with work or a changed context.
