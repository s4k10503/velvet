### Fixed

- A pose with `hidden` or `invisible`, or a class of your own that gives `display: none` or `visibility: hidden`, takes a
  `V.Motion` away as the play to it ends, as Framer Motion does, rather than as it starts, so `opacity-0 hidden` fades out
  before it leaves the layout. A `PropertyOverrides` entry for `display` or `visibility` gives it a time of its own.
