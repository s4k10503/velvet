### Fixed

- A type selector (`Label`, `Button`, `VisualElement`) in a stylesheet, and in a selector given to `Animate`, matches the
  elements `V.Label`, `V.Text`, `V.Button` and `V.Div` create, as it matches one built by hand. It matched none of them. A
  rule an application already has for one of these types now styles Velvet's elements too.
