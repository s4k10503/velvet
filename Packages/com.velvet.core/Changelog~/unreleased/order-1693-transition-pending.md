### Fixed

- The commit that shows a transition's writes shows `isPending` cleared, as React's does, also where another component
  of the root holds the state they write. Before, that commit still showed it lit and a second render cleared it. An
  `async` action still running keeps it lit, as before.
- An urgent update of the component that declared a transition no longer lets the transition's writes to other
  components commit ahead of the cleared `isPending`: both commit together, after the urgent update.
- An update made in every frame no longer holds back the deferred value of a component it renders, or a transition that
  writes the state of the component it updates, where that work finishes in one pass: it commits behind the update in the
  pass it was queued for. Before, each update put it off by a pass, for up to five seconds.
- The optimistic value of a transition whose write a `V.Suspense` hides goes in the commit that clears `isPending`.
  Before, it stayed until the write was revealed. While another `async` action runs it stays until that one ends, as
  before.
