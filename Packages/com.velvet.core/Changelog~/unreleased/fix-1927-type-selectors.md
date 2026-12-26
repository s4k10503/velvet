### Fixed

- A type selector (`Label`, `Button`, `VisualElement`) in a stylesheet, and in a selector given to `Animate`, matches the
  elements `V.Label`, `V.Text`, `V.Button` and `V.Div` create, as it matches one built by hand. It matched none of them.
