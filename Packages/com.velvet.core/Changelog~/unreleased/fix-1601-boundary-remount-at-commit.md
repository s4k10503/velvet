### Fixed

- An error boundary that caught an error while its parent's walk was expanding it kept the state of a
  component it had been showing when its fallback held a component of the same type and key: the fallback
  was paired with the shown component instead of mounting afresh. It now mounts afresh.
