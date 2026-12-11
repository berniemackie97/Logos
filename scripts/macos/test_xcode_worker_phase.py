#!/usr/bin/env python3
"""The Xcode phase that publishes the .NET worker must fail the build when the publish fails.

The phase runs two scripts. Without `set -e` the second one's success hid the first one's failure
and xcodebuild exited 0 with an app that had no worker. This test runs the phase script exactly as
the project defines it, with a dotnet that always fails, and a helper step that would succeed.
"""

import json
import os
from pathlib import Path
import stat
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
PROJECT = Path(os.environ.get("PRAXIS_PBXPROJ", ROOT / "apps/macos/Praxis.xcodeproj/project.pbxproj"))
PHASE = "Publish .NET Worker and Helpers"


def phase_script():
    converted = subprocess.run(["plutil", "-convert", "json", "-o", "-", str(PROJECT)],
                               capture_output=True, text=True, check=True)
    objects = json.loads(converted.stdout)["objects"].values()
    scripts = [o for o in objects if o.get("isa") == "PBXShellScriptBuildPhase" and o.get("name") == PHASE]
    if len(scripts) != 1:
        raise AssertionError(f"expected one '{PHASE}' phase, found {len(scripts)}")
    return scripts[0]["shellPath"], scripts[0]["shellScript"]


@unittest.skipUnless(sys.platform == "darwin", "the Xcode project builds on macOS")
class WorkerPublishPhaseTests(unittest.TestCase):
    def test_a_failed_worker_publish_fails_the_phase_even_if_the_next_step_succeeds(self):
        shell, script = phase_script()
        with tempfile.TemporaryDirectory(prefix="praxis-phase-") as temporary:
            work = Path(temporary)
            failing = work / "dotnet"
            failing.write_text("#!/bin/sh\necho 'synthetic publish failure' >&2\nexit 1\n")
            failing.chmod(failing.stat().st_mode | stat.S_IEXEC)
            product = work / "product"
            resources = product / "Resources"
            resources.mkdir(parents=True)
            # An up-to-date helper makes build-vision-helper.sh succeed immediately.
            helper = resources / "praxis-vision"
            helper.write_text("#!/bin/sh\n")
            helper.chmod(0o755)
            os.utime(helper, (4_000_000_000, 4_000_000_000))
            phase = work / "phase.sh"
            phase.write_text(script)
            environment = {
                "PATH": "/usr/bin:/bin", "HOME": temporary, "PRAXIS_DOTNET_EXECUTABLE": str(failing),
                "SRCROOT": str(ROOT / "apps/macos"), "TARGET_BUILD_DIR": str(product),
                "UNLOCALIZED_RESOURCES_FOLDER_PATH": "Resources", "DERIVED_FILE_DIR": str(work / "derived"),
                "CONFIGURATION": "Release",
            }

            result = subprocess.run([shell, str(phase)], env=environment, capture_output=True, text=True, timeout=120)

            self.assertNotEqual(0, result.returncode, "the phase reported success after a failed publish")
            self.assertIn("synthetic publish failure", result.stderr + result.stdout)
            self.assertFalse((resources / "worker").exists(), "a worker was produced anyway")


if __name__ == "__main__":
    unittest.main()
