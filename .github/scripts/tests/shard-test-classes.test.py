#!/usr/bin/env python3
"""Check dynamic shard coverage, deterministic balancing and fail-closed CLI output."""

import contextlib
import importlib.util
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

SCRIPT = Path(__file__).resolve().parents[1] / "shard-test-classes.py"
SPEC = importlib.util.spec_from_file_location("test_sharding", SCRIPT)
SHARDING = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(SHARDING)


def discovered(names):
    return [{"Class": name} for name in names]


class ClassShardingTests(unittest.TestCase):
    def test_disjoint_nonempty_union_covers_every_class_once(self):
        for count in range(2, 20):
            names = [f"Tests.Class{index}" for index in range(count)]
            for total in range(1, count + 1):
                groups = SHARDING.partition_classes(discovered(names), total)
                self.assertTrue(all(groups))
                flattened = [name for group in groups for name in group]
                self.assertCountEqual(names, flattened)
                self.assertEqual(len(names), len(set(flattened)))

    def test_reordered_discovery_does_not_change_assignment(self):
        rows = discovered(["Tests.B", "Tests.A", "Tests.B", "Tests.C"])
        self.assertEqual(SHARDING.partition_classes(rows, 2), SHARDING.partition_classes(list(reversed(rows)), 2))

    def test_added_and_renamed_classes_are_covered_without_lists(self):
        for names in [["Tests.A", "Tests.B"], ["Tests.Renamed", "Tests.B", "Tests.New"]]:
            groups = SHARDING.partition_classes(discovered(names), 2)
            self.assertCountEqual(names, [name for group in groups for name in group])

    def test_weights_use_runnable_entries_not_alphabetical_pairing(self):
        rows = []
        for name, count in [("Tests.A", 9), ("Tests.B", 8), ("Tests.C", 2), ("Tests.D", 1)]:
            rows.extend(discovered([name] * count))
        groups = SHARDING.partition_classes(rows, 2)
        weights = SHARDING.class_weights(rows)
        self.assertEqual([10, 10], [sum(weights[name] for name in group) for group in groups])

    def test_skipped_and_explicit_classes_still_run_in_exactly_one_shard(self):
        rows = [{"Class": "Tests.Skipped", "Skip": "opt in"}, {"Class": "Tests.Explicit", "Explicit": True}]
        self.assertEqual({"Tests.Skipped": 0, "Tests.Explicit": 0}, SHARDING.class_weights(rows))
        self.assertTrue(all(SHARDING.partition_classes(rows, 2)))

    def test_invalid_discovery_and_empty_shards_fail_closed(self):
        for data in [[], {}, [None], [{}], [{"Class": ""}], [{"Class": "Tests.*"}], [{"Class": "Tests.\nBad"}]]:
            with self.subTest(data=data), self.assertRaises(ValueError):
                SHARDING.partition_classes(data, 2)
        for total in [0, -1, 3]:
            with self.subTest(total=total), self.assertRaises(ValueError):
                SHARDING.partition_classes(discovered(["Tests.A", "Tests.B"]), total)

    def test_shard_indices_are_one_based_and_validated(self):
        self.assertEqual((0, 2), SHARDING.parse_shard("1/2"))
        self.assertEqual((1, 2), SHARDING.parse_shard("2/2"))
        for value in ["0/2", "3/2", "1/0", "1/-2", "1", "x/2", "1/2/3", "١/٢"]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                SHARDING.parse_shard(value)

    def test_native_discovery_uses_machine_readable_output(self):
        with tempfile.TemporaryDirectory() as directory:
            assembly = Path(directory) / "Tests.dll"
            assembly.touch()
            result = subprocess.CompletedProcess([], 0, stdout=json.dumps(discovered(["Tests.A"])))
            with patch.object(SHARDING.subprocess, "run", return_value=result) as run:
                self.assertEqual(discovered(["Tests.A"]), SHARDING.discover(assembly))
            self.assertEqual(
                ["dotnet", str(assembly.resolve()), "-list", "full/json", "-noLogo", "-noColor"], run.call_args.args[0]
            )
            self.assertTrue(run.call_args.kwargs["check"])

    def test_real_cli_propagates_discovery_failure_and_never_emits_filters(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            assembly = root / "Tests.dll"
            assembly.touch()
            dotnet = root / "dotnet"
            dotnet.write_text("#!/bin/sh\nexit 17\n")
            dotnet.chmod(0o755)
            env = dict(os.environ, PATH=str(root) + os.pathsep + os.environ["PATH"])
            result = subprocess.run(
                [sys.executable, str(SCRIPT), "--assembly", str(assembly), "--shard", "1/2"],
                env=env,
                capture_output=True,
            )
            self.assertEqual(1, result.returncode)
            self.assertEqual(b"", result.stdout)
            self.assertIn(b"Test sharding failed", result.stderr)

    def test_cli_emits_only_nul_delimited_mtp_arguments(self):
        output = io.TextIOWrapper(io.BytesIO(), encoding="utf-8")
        with patch.object(SHARDING, "discover", return_value=discovered(["Tests.Outer+Nested", "Tests.Other"])):
            with patch.object(SHARDING.sys, "stdout", output), contextlib.redirect_stderr(io.StringIO()):
                self.assertEqual(0, SHARDING.main(["--assembly", "Tests.dll", "--shard", "1/2"]))
        values = output.buffer.getvalue().decode().split("\0")
        self.assertEqual("", values.pop())
        self.assertEqual("--filter-class", values[0])
        self.assertEqual(2, len(values))

    def test_discovery_failures_and_malformed_json_are_not_silently_unfiltered(self):
        for error in [subprocess.CalledProcessError(9, ["dotnet"]), json.JSONDecodeError("bad", "", 0), OSError("missing")]:
            with patch.object(SHARDING, "discover", side_effect=error), contextlib.redirect_stderr(io.StringIO()):
                with self.subTest(error=error), self.assertRaises(SystemExit) as stopped:
                    SHARDING.main(["--assembly", "Tests.dll", "--shard", "1/2"])
                self.assertEqual(1, stopped.exception.code)


if __name__ == "__main__":
    unittest.main()
