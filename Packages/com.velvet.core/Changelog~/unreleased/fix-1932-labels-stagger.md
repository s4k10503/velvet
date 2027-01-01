### Fixed

- A `V.Motion` that names an `animate` label and holds no pose for it now staggers and delays the enters of the children that
  mount with it, as it already did for a change of the label. It no longer warns that its `initial` has no enter, and
  `When = BeforeChildren` on it no longer holds the children for a play it does not have.
