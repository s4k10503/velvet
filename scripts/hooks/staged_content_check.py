#!/usr/bin/env python3
"""Run the commit-time fast checks over the index, with no agent client involved.

The checks are the ones `.harness/hooks/refuse/commit_failing_fast_checks.py` runs. That
guard reaches them by taking a `git commit` invocation apart — which form it takes, which
paths it names, what it would record — because a tool call is the only surface it is handed.
A git pre-commit hook is handed the index instead, and for the commit that records the index
the two readings are the same content. So this entry calls the guard's own audit over the
index — no pathspecs, nothing taken from the working tree — and exits with its code: 0
allows, and a refusal prints the guard's own account and exits 2.

The guard stays. A commit naming paths, taking `-a`, or using `--include` records content
this reading does not see, and only the guard stands in front of those. What this entry moves
is the plain index commit — the form a terminal, an editor and every agent client alike make
— onto a surface git itself fires, so the checks no longer depend on a client having
registered the harness. Lefthook's `pre-commit` runs it (see `lefthook.yml`).

Run: python3 scripts/hooks/staged_content_check.py
"""

import importlib.util
import os
import sys
from pathlib import Path

GUARD = (Path(__file__).resolve().parents[2] / ".harness" / "hooks" / "refuse"
         / "commit_failing_fast_checks.py")


def load_guard():
    """Imports the guard by path, since .harness/hooks is not a package."""
    spec = importlib.util.spec_from_file_location("commit_failing_fast_checks", GUARD)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def main():
    return load_guard().audit(os.getcwd(), [], False, [])


if __name__ == "__main__":
    sys.exit(main())
