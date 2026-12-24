### Fixed

- A time-sliced pass in the editor and in development builds no longer compares every child of each container it
  wrote at the end of every slice. The comparison that checks Velvet's record of a container against the live child
  list now runs whole on those containers once no walk of the tree is parked, and a slice that parks runs a cheaper
  check.
