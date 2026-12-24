### Fixed

- A tween enter or classic exit on an element already styled now starts from its from-pose, which takes effect with no transition, instead of swapping after a fixed wait that could land before the pose was styled.
- A swap between a mounted Motion's `animate` labels starts at the next scheduler update rather than 16 ms later.
