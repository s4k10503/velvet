### Fixed

- The commit that shows a transition's writes shows `isPending` cleared, as React's does, also where another component
  of the root holds the state they write. Before, that commit still showed it lit and a second render cleared it. An
  `async` action still running keeps it lit, as before.
- An urgent update of the component that declared a transition no longer lets the transition's writes to other
  components commit ahead of the cleared `isPending`: both commit together, after the urgent update.
