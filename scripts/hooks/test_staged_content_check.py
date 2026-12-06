#!/usr/bin/env python3
"""Tests for staged_content_check.py, the client-free entry to the commit-time fast checks.

Each case builds a real repository in a temporary directory and runs the entry there as a
subprocess, because what it reads is that repository's index: the verdict is about staged
blobs, not about files on disk, so a case stages its content and, where the content is broken,
breaks it in a way only the blob can carry.

Run: python3 scripts/hooks/test_staged_content_check.py
"""

import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

ENTRY = Path(__file__).with_name("staged_content_check.py")


class StagedContentCheckTests(unittest.TestCase):
    def setUp(self):
        self.scratch = tempfile.TemporaryDirectory()
        self.addCleanup(self.scratch.cleanup)
        self.repo = Path(self.scratch.name)
        self.git("init", "--quiet")
        self.git("config", "user.email", "test@example.invalid")
        self.git("config", "user.name", "Test")

    def git(self, *args):
        subprocess.run(["git", "-C", str(self.repo), *args], check=True,
                       capture_output=True, text=True)

    def stage(self, name, content):
        (self.repo / name).write_text(content, encoding="utf-8")
        self.git("add", name)

    def run_entry(self):
        return subprocess.run([sys.executable, str(ENTRY)], cwd=self.repo,
                              capture_output=True, text=True)

    def test_Given_NothingStaged_When_TheEntryRuns_Then_ItAllows(self):
        # Act
        done = self.run_entry()

        # Assert
        self.assertEqual(done.returncode, 0)

    def test_Given_ABrokenJsonBlobStaged_When_TheEntryRuns_Then_ItRefusesAndNamesTheFile(self):
        # Arrange
        self.stage("broken.json", "{ not json")

        # Act
        done = self.run_entry()

        # Assert — the code counts only where the refusal names the file, so a refusal for
        # another reason, or none, reads as None and fails here.
        self.assertEqual(done.returncode if "broken.json" in done.stderr else None, 2)

    def test_Given_ABrokenPythonBlobStaged_When_TheEntryRuns_Then_ItRefuses(self):
        # Arrange
        self.stage("broken.py", "def broken(:\n")

        # Act
        done = self.run_entry()

        # Assert — as with the JSON case, the code counts only where the refusal names the
        # file: an entry that cannot be run at all also exits 2, and that reading must not
        # pass for a refusal.
        self.assertEqual(done.returncode if "broken.py" in done.stderr else None, 2)

    def test_Given_SoundContentStaged_When_TheEntryRuns_Then_ItAllows(self):
        # Arrange
        self.stage("sound.py", "VALUE = 1\n")
        self.stage("sound.json", "{ \"value\": 1 }\n")

        # Act
        done = self.run_entry()

        # Assert
        self.assertEqual(done.returncode, 0)


if __name__ == "__main__":
    unittest.main()
