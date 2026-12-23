### Fixed

- A resumed time-sliced render that drops a ref whose cleanup throws now patches the rows after it, and the
  boundary shows its fallback in a follow-up commit.
- A component whose render an error boundary cut short no longer has its later parent-driven renders discarded.
- A memoized component with a parked time-sliced render now finishes it when its parent renders it with equal props,
  except where that render reaches it after a Suspense primary it is hiding has already suspended.
