### Fixed

- An element with a `whileTapClass` can take focus and joins the Tab order, as Framer Motion makes one with a
  `whileTap`, so Enter starts its tap. A declared `Focusable` or `TabIndex` wins.
