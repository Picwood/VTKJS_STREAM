#!/usr/bin/env python3
"""Compare the Rust result worker with the staged portable C# reader on Linux."""

import argparse
import hashlib
import json
from pathlib import Path
import shlex
import statistics
import subprocess
import tempfile
import time


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run(command, rss_file):
    start = time.perf_counter()
    result = subprocess.run(
        ["/usr/bin/time", "-f", "%M", "-o", rss_file, *command],
        check=True, capture_output=True, timeout=120,
    )
    elapsed = time.perf_counter() - start
    return result.stdout, {"seconds": elapsed, "peakRssKiB": int(rss_file.read_text())}


def median(samples):
    return {key: statistics.median(item[key] for item in samples) for key in samples[0]}


def replay(executable, directory, commands, fixtures):
    root = directory / "replay"
    root.mkdir()
    cases = root / "inputs.jsonl"
    cases.write_text("".join(json.dumps({"name": fixture.name, "args": [str(fixture)]}) + "\n"
                             for fixture in fixtures))
    record = subprocess.run(
        [executable, "app", "record", root, "--inputs", cases, "--no-traps", "--timeout", "120",
         "--name", "mustelem-result-worker", "--", *commands["csharp"]],
        check=True, stdout=subprocess.PIPE, text=True,
    )
    check = subprocess.run(
        [executable, "app", "replay", root, "--build", shlex.join(commands["rust"]), "--timeout", "120"],
        check=True, stdout=subprocess.PIPE, text=True,
    )
    return {"record": record.stdout.strip(), "replay": check.stdout.strip()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csharp", type=Path, help="Release MeshIO.Characterization executable")
    parser.add_argument("rust", type=Path)
    parser.add_argument("fixtures", type=Path, nargs="+", help="Directories created by --stage-result-pilot")
    parser.add_argument("--samples", type=int, default=5)
    parser.add_argument("--rust-anything", type=Path)
    args = parser.parse_args()
    if args.samples < 1:
        parser.error("--samples requires at least one sample")
    commands = {"csharp": [str(args.csharp.resolve()), "--result-pilot"], "rust": [str(args.rust.resolve())]}
    fixtures = [fixture.resolve() for fixture in args.fixtures]
    results = []
    with tempfile.TemporaryDirectory(prefix="mustelem-rust-benchmark-") as scratch:
        temporary = Path(scratch)
        for fixture in fixtures:
            paths = [fixture / "results.bin", fixture / "surface.bin", fixture / "oracle.json"]
            starting_hashes = {path.name: sha256(path) for path in paths}
            oracle = json.loads(paths[-1].read_text())
            samples = {language: [] for language in commands}
            expected = None
            for index in range(args.samples):
                order = list(commands)
                for language in order if index % 2 == 0 else reversed(order):
                    output, sample = run([*commands[language], fixture], temporary / "rss")
                    report = json.loads(output)
                    if report["surfaceSha256"] != oracle["surfaceSha256"]:
                        raise ValueError(f"{fixture} {language} differs from the production C# surface digest")
                    if expected is None:
                        expected = output
                    if output != expected:
                        raise ValueError(f"{fixture} {language} differs from the reference CLI output")
                    samples[language].append(sample)
            if {path.name: sha256(path) for path in paths} != starting_hashes:
                raise ValueError(f"{fixture} inputs changed during the benchmark")
            if {path.name for path in fixture.iterdir()} != set(starting_hashes):
                raise ValueError(f"{fixture} contains unexpected staged files")
            results.append({
                "fixture": fixture.name,
                "inputBytes": {path.name: path.stat().st_size for path in paths[:2]},
                "sha256": starting_hashes,
                "units": oracle["units"],
                "records": len(report["catalog"]),
                "surfaceNodes": report["nodes"],
                "surfaceSha256": report["surfaceSha256"],
                "samples": samples,
                "medians": {language: median(rows) for language, rows in samples.items()},
            })
        tool = replay(args.rust_anything.resolve(), temporary, commands, fixtures) if args.rust_anything else None
    print(json.dumps({"fixtures": results, "rustAnything": tool}, indent=2))


if __name__ == "__main__":
    main()
