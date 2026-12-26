### Fixed

- A re-render now writes these where its pass applies its writes, rather than while it is still rendering, so a
  component rendered later in the same pass reads the previous values: the classes, props and events of an element
  that is raised or lowered by its z-index, is inside a `clip-path` wrapper or gains or loses one; the same of such a
  `V.Motion`, or of one with a `layoutId`; a `V.VirtualList` ScrollView's classes and events; the `first:`, `last:`
  and `nth-` variants of the rows of a Portal's target and of a container a component re-renders into; a
  `V.WorldSpace` host's placement, size and focus order; and the focus order of a `V.Portal(layer:)`.
- A re-render now also applies with those writes, so that such a component reads the previous values: a
  `V.VirtualList`'s scroll mode, spacer, row sizes, ref and row variants, and the inline styles and mask a
  `clip-path` wrapper moves or drops as it goes on or comes off.
- A Normal-priority update no longer renders between the time slices of a parked transition: it renders once the
  transition has completed, ahead of any transition queued meanwhile, or together with Urgent or sync-lane work.
- A transition is no longer promoted to Normal priority after thirty flushes. One pending for five seconds renders
  without time slicing, and a deferred value that urgent updates keep moving stops moving then.
- An update whose render suspends with no `V.Suspense` above it commits nothing. The rows, effects, props and new
  components of the parts that rendered ahead of the read used to stay, and the components rendered in the same frame
  used to commit without it. The update renders again when the read settles or with the next update, and a component it
  mounts again takes up the resource it had started. An update that changes the key of a read and suspends keeps the
  resource on screen, where it used to be disposed.
- An update of a component below a `V.Suspense` that suspends no longer commits what it rendered ahead of the read
  before the fallback shows.
- A layout effect cleanup or a ref that throws as a `V.Suspense` hides its children now reaches its error boundary once
  the hide has committed, and a boundary among the hidden children shows its fallback with the reveal. The boundary used
  to swap its fallback in while the hide was still being applied.
- The children of a `V.Portal` and of a `V.WorldSpace` a render mounts now render where the render reaches them, ahead
  of the components behind them, as React's do. They used to render once the rest of the render had.
- A `V.VirtualList` range a scroll asks for that suspends with no `V.Suspense` above the list now leaves the rows shown
  before the scroll in place until the read settles. The list used to show the new range without the row that read.
- Where the part a render removes holds a `V.Portal`, and where a Portal's target changes, the cleanups of the effects,
  refs and components removed now run at the commit. They used to run while the render was still going.
- A `startTransition` action that throws before it returns a task now shows its pending flag first, as an action that
  throws later does. It used to end with the flag never having been shown.
