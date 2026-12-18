### Fixed

- A z-layer parent's layout-order realign now waits for the commit where a pass is recording. Before, the
  realign rebuilt the parent's layout order in the walk, so a slice that parked mid-walk left it changed
  before the pass completed; now the realign is recorded behind the pass's writes and rebuilds the layout
  order from the live list where those writes apply.
- A VirtualList's visible-container rebuild now waits for the commit where a pass is recording. Before,
  the rebuild took rows out of the container and put rows in at their slots in the walk, so a slice that
  parked mid-walk left the container changed before the pass completed; now both writes are recorded
  behind the pass's writes through the commit queue and land where those writes apply.
