### Fixed

- A `Tween` exit with a stagger or delay that replaces an unfinished enter on the panel clock now holds the value the enter had reached until the stagger and delay have passed, rather than moving toward the resting pose while it waits. An enter still waiting for its own slot holds its initial pose.
- The ring of an element whose exit replaces an unfinished enter starts at the opacity the element shows rather than fully opaque.
- A `Tween` exit on the panel clock that replaces an unfinished `Spring` or `Bezier` enter now starts from the values that enter had drawn, rather than jumping to the resting pose first.
