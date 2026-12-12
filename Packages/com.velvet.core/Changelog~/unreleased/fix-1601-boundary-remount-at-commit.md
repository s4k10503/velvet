### Fixed

- An error boundary that caught an error while its parent's walk was expanding it kept the state of a
  component it had been showing when its fallback held a component of the same type and key: the fallback
  was paired with the shown component's fiber instead of mounting afresh. The shown fibers the failed
  output reused are now hidden from the registry as the catch is taken, so the fallback mounts afresh,
  and the hide is journaled with the pass so a walk that is given up instead of committing puts the
  entries it removed back.
