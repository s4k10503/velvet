### Fixed

- A tween enter or classic exit on an element already styled, with no transition running on it, now starts from its from-pose, which takes effect with no transition, instead of swapping after a fixed wait that could land before the pose was styled.
- A swap between a mounted Motion's `animate` labels starts at the next scheduler update rather than 16 ms later, once the swap before it has run.
