### Fixed

- A tween enter or exit on a panel that updates its scheduler without styling the element now shows its transition, rather than first styling the element at its target pose.
- A preset tween exit whose `ExitFromClass` the element did not show now fades from that class rather than from what the element showed before, unless it replaces an unfinished enter.
