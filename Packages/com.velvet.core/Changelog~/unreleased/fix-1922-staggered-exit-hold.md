### Fixed

- An exit with a stagger or delay that replaces an unfinished enter on the panel clock now holds the opacity, translate, scale, rotation, size and color it changes where the enter had brought them until the stagger and delay have passed, rather than letting them run on toward the resting pose while it waits.
- A `Spring` exit that replaces an unfinished enter now starts its opacity, translate, scale, rotation, sizes and colors from what the element shows, and a `Tween` exit on the panel clock that replaces an unfinished `Spring` or `Bezier` enter starts them from what that enter had drawn, rather than jumping to the resting pose first.
- The ring of an element whose exit replaces an unfinished enter starts at the opacity the element shows rather than fully opaque.
