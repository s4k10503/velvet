### Fixed

- `active:`, `whileTapClass`, `group-active:` and `peer-active:` light when a `V.Button`, or anything inside one, is
  pressed with the primary button. The button's own click handling stops that press, so it lit nothing on the button
  or above it.
  Fields such as `V.Toggle`, `V.Slider` and `V.TextField` light their ancestors too.
- A handler that stops a pointer or focus event no longer keeps `hover:`, `active:`, `focus:`, their `group-`, `peer-`
  and `has-` forms or the `while*` classes from lighting or going off, as no listener does in a browser.
- `active:` and `whileTapClass` hold until the pointer is released, wherever that is, as in a browser and in Framer
  Motion. They went off when the pointer was dragged off the element. A touch that starts to scroll ends them.
- `whileTapClass` answers the primary button and the first touch only, and Enter held on the focused element. Space held
  on a focused button or toggle lights its `active:`.
- A pressed disabled element lights its `active:`, as a disabled button does in a browser. It lights no `whileTapClass`,
  as Framer Motion starts no tap on a disabled button.
- A press the main panel hands to a `V.Portal(layer:)` drawn over it lights `active:` on the layer's element.
- A `group-active:` or `peer-active:` element that mounts while its source is pressed lights at once.
