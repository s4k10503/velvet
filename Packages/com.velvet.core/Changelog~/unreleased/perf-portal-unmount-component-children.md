### Changed

- Unmounting many sibling Portals in one update no longer costs the square of their count where their children hold
  components. Each removal read every component mounted on the target the Portals share to move the ones behind it, and a
  component that rendered nothing read every Portal placed. An update now moves the components on a target once for all
  the Portals it removes from it, and reads the Portals once for each container it takes such components out of.
- Reordering keyed children reads and classifies each moved child fewer times.
