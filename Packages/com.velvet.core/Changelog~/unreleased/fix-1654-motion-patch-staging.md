### Fixed

- A Motion element's patch writes now wait for the pass to apply its recorded writes, like an element node's
  do. Before, a Motion patch wrote its classes, props and variant play in the walk, so a reader later in the
  same pass — and a slice that parked — saw the patched element before the pass completed; now the class sync
  (with the inline-hold arrays it was resolved against), the running play's named-property landing, the
  gesture manipulator, the variant play and the stale-token cleanup all land where the recorded child-list
  writes do, while the walk keeps the orchestration claims, the applied-class tables and the play-end report
  it has always read during render.
