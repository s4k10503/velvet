### Fixed

- An exit with a stagger or delay that replaces an unfinished enter on the panel clock now holds the values it moves where the enter had brought them until the stagger and delay have passed, rather than letting them run on toward the resting pose while it waits. An enter still waiting for its own slot holds its initial pose. A reorder that moves the element during the wait no longer ends the hold.
- A `Spring` exit that replaces an unfinished enter now starts from the values the element shows, and a `Tween` exit on the panel clock that replaces an unfinished `Spring` or `Bezier` enter from the values that enter had drawn, rather than jumping to the resting pose first.
- The ring of an element whose exit replaces an unfinished enter starts at the opacity the element shows rather than fully opaque.
