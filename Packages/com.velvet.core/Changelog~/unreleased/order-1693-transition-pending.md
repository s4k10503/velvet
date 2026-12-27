### Fixed

- The commit that shows a transition's writes shows `isPending` cleared, as React's does, whichever component declared
  the `Hooks.UseTransition` that started it. Before, that commit still showed it lit and a second render cleared it.
- An urgent update of the component that declared a transition no longer lets the transition's writes to other
  components commit ahead of the cleared `isPending`: both commit together, after the urgent update.
