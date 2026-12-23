### Fixed

- An error thrown by a `UseSyncExternalStore` unsubscribe while a component was removed in an update could render its
  boundary's fallback ahead of that commit's layout effects. Where the removal waits for the commit, the fallback now
  renders in a follow-up commit, after them.
