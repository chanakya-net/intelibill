#!/usr/bin/env python3
"""Emit NUL-delimited MTP class-filter arguments from native xUnit discovery."""

import argparse
import json
from pathlib import Path
import subprocess
import sys


def class_weights(discovery):
    if not isinstance(discovery, list) or not discovery:
        raise ValueError("Discovery must contain a non-empty JSON test-case array")
    weights = {}
    for test in discovery:
        name = test.get("Class") if isinstance(test, dict) else None
        if not isinstance(name, str) or not name or any(char.isspace() or char in "*?\0" for char in name):
            raise ValueError("Discovery contains an invalid or wildcard class name")
        weights.setdefault(name, 0)
        if not test.get("Skip") and not test.get("Explicit"):
            weights[name] += 1
    return weights


def partition_classes(discovery, total):
    weights = class_weights(discovery)
    if total < 1 or total > len(weights):
        raise ValueError("Shard count must be positive and cannot exceed the discovered class count")
    groups = [[] for _ in range(total)]
    loads = [0] * total
    # Class counts alone skew toward skipped BrowserTests; deferred theories still make this an estimate, not a timer.
    for name in sorted(weights, key=lambda item: (-max(1, weights[item]), item)):
        target = min(range(total), key=lambda index: (loads[index], len(groups[index]), index))
        groups[target].append(name)
        loads[target] += max(1, weights[name])
    if any(not group for group in groups):
        raise ValueError("Every shard must contain at least one class")
    return [sorted(group) for group in groups]


def parse_shard(value):
    parts = value.split("/")
    if len(parts) != 2 or any(not part.isascii() or not part.isdecimal() for part in parts):
        raise ValueError("Shard must have the form INDEX/TOTAL, using one-based indices")
    index, total = map(int, parts)
    if not 1 <= index <= total:
        raise ValueError("Shard index must be between one and the total shard count")
    return index - 1, total


def discover(assembly):
    if not assembly.is_file():
        raise ValueError("Build the test assembly before requesting shards")
    result = subprocess.run(
        ["dotnet", str(assembly.resolve()), "-list", "full/json", "-noLogo", "-noColor"],
        capture_output=True,
        text=True,
        check=True,
    )
    return json.loads(result.stdout)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--assembly", required=True, type=Path)
    parser.add_argument("--shard", required=True, help="One-based INDEX/TOTAL")
    args = parser.parse_args(argv)
    try:
        index, total = parse_shard(args.shard)
        discovery = discover(args.assembly)
        selected = partition_classes(discovery, total)[index]
        weights = class_weights(discovery)
    except (ValueError, OSError, subprocess.CalledProcessError) as error:
        parser.exit(1, f"Test sharding failed: {error}\n")
    print(
        f"Shard {index + 1}/{total}: {len(selected)} classes, "
        f"{sum(weights[name] for name in selected)} runnable discovery entries",
        file=sys.stderr,
    )
    arguments = [argument for name in selected for argument in ("--filter-class", name)]
    sys.stdout.buffer.write(("\0".join(arguments) + "\0").encode("utf-8"))
    return 0


if __name__ == "__main__":
    sys.exit(main())
