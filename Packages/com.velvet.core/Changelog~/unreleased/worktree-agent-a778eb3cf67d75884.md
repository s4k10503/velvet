### Fixed

- A tween enter or exit no longer waits for the panel to run a style pass, or for 16 ms, before it swaps: it applies the panel's styles itself and swaps at the next scheduler update, so a panel that updates its scheduler without styling still shows the transition.
- A preset tween exit whose `ExitFromClass` the element did not show now fades from that class rather than from what the element showed before, unless it replaces an unfinished enter.
