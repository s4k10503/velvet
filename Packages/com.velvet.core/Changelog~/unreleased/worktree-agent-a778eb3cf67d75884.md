### Fixed

- A tween enter or exit now applies the panel's styles itself before it swaps, rather than waiting for the panel's style pass or for 16 ms, so a panel that updates its scheduler without styling still shows the transition.
- A preset tween exit whose `ExitFromClass` the element did not show now fades from that class rather than from what the element showed before, unless it replaces an unfinished enter.
