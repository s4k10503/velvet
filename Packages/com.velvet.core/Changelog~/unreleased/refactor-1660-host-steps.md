### Fixed

- An exception a `CustomStyleResolvedEvent` callback throws while a commit lays the tree out for a layout effect, an
  imperative handle or a callback ref now goes to the error boundary of the component the layout is for, as an error the
  effect itself throws does; with no boundary, the root unmounts. Before, it left through whoever ran the commit, a
  `V.Mount` call for one.
