### Fixed

- A component with an urgent update waiting beside an ordinary one renders once for both, as in React: a state set in the
  callback that starts its transition or changes a store it reads, and one a click adds to an update still waiting.
  Before, it rendered twice, and the second render could show an older value for one frame.
