#!/usr/bin/env python3
"""Generate a connected brick mesh with repeated FRD stress fields for profiling."""

import argparse
from pathlib import Path


def write_fixture(path: Path, elements: int, frames: int) -> None:
    node_count = 4 * (elements + 1)
    with path.open("x", encoding="ascii", newline="\n") as output:
        output.write("    1C\n    1UProfile fixture HASH: frd-profile\n    1UMAT    1ELASTIC\n")
        output.write(f"    2C{node_count:30d}{1:38d}\n")
        for x in range(elements + 1):
            for index, (y, z) in enumerate(((0, 0), (1, 0), (0, 1), (1, 1)), 1):
                output.write(f" -1{4 * x + index:10d}{x:12.5E}{y:12.5E}{z:12.5E}\n")
        output.write(f" -3\n    3C{elements:30d}{1:38d}\n")
        for index in range(elements):
            base = 4 * index + 1
            connectivity = (0, 4, 5, 1, 2, 6, 7, 3)
            output.write(f" -1{index + 1:10d}{1:5d}{0:5d}{1:5d}\n")
            output.write(" -2" + "".join(f"{base + offset:10d}" for offset in connectivity) + "\n")
        output.write(" -3\n")
        values = "".join(f"{value:12.5E}" for value in (1., 0., 0., .01, 0., 0.))
        rows = "".join(f" -1{node_id:10d}{values}\n" for node_id in range(1, node_count + 1))
        for frame in range(1, frames + 1):
            output.write(f"    1PSTEP{frame:26d}{frame:12d}{1:12d}\n")
            output.write(f"  100CL{100 + frame:5d}{frame:12.5E}{node_count:12d}{0:22d}{1:5d}{1:12d}\n")
            output.write(" -4  STRESS      6    1\n")
            for name in ("SXX", "SYY", "SZZ", "SXY", "SYZ", "SZX"):
                output.write(f" -5  {name}\n")
            output.write(rows)
            output.write(" -3\n")
        output.write(" 9999\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--elements", type=int, default=16_383)
    parser.add_argument("--frames", type=int, default=80)
    args = parser.parse_args()
    if args.elements < 1 or not 1 <= args.frames <= 99_899:
        parser.error("use a positive element count and between 1 and 99899 frames")
    write_fixture(args.output, args.elements, args.frames)
