"""Check dual-rate player QA, interpolation, stress loads and recorded frames."""
from pathlib import Path
import re
import csv
import math
import struct

builds = Path(__file__).resolve().parents[1] / "Builds"
log = (builds / "qa.log").read_text()
problems = re.findall(
    r"^.*(?:Exception|DllNotFound|Shader error|Replay mismatch|Bridge broke|"
    r"Bridge did not|Bridge stayed|Cut did not|PID did not|Wagon did not|Pacing error|"
    r"Interpolation error|Single step error|Escaped bead|Wrong number of awake|"
    r"failed to create|is not supported|invalid pass|buffer is not set).*$",
    log, flags=re.MULTILINE | re.IGNORECASE,
)
if problems or "Threadmill QA complete" not in log:
    raise SystemExit("\n".join(problems) or "Incomplete player run")
digests = re.findall(r"Replay matched\s+/\s+([A-F0-9]+)", log)
if len(digests) != 2:
    raise SystemExit("Missing replay result")

def image(name):
    path = builds / "Captures" / f"{name}.png"
    data = path.read_bytes()
    if (data[:8] != b"\x89PNG\r\n\x1a\n" or data[-8:-4] != b"IEND" or
            min(struct.unpack(">II", data[16:24])) < 400):
        raise SystemExit(f"Invalid frame in {path}")
    return data

for hz in (60, 120):
    pacing = re.search(rf"Pacing {hz} Hz / native speed ([\d.]+) / tick count (\d+) / interpolation checked", log)
    if not pacing or abs(float(pacing[1]) - 2.4525) > .002 or int(pacing[2]) != hz // 4:
        raise SystemExit(f"Clock verification failed at {hz} Hz")
    counts = {}
    for i in range(9):
        for label in ("before", "action"):
            row = re.search(rf"^Threadmill {hz}Hz {i} {label} tick (\d+) pieces (\d+) broken (\d+)$", log, re.M)
            if not row:
                raise SystemExit(f"Missing stage {i} {label} result at {hz} Hz")
            counts[i, label] = tuple(map(int, row.groups()))
        if counts[i, "action"][0] <= counts[i, "before"][0]:
            raise SystemExit(f"Stage {i} did not advance")
        if hz == 60 and image(f"{i}-start") == image(f"{i}-action"):
            raise SystemExit(f"Stage {i} has identical frames")
    if counts[1, "action"][1] <= counts[1, "before"][1]:
        raise SystemExit("Cloth did not split")
    if counts[2, "before"][2] or not counts[2, "action"][2]:
        raise SystemExit("Incorrect bridge failure")
    if not re.search(rf"Frame sample Stress test {hz} Hz / \d+ FPS / .*?awake", log):
        raise SystemExit(f"Missing live performance sample at {hz} Hz")
image("8-120hz")
image("stress-results")
with (builds / "Captures" / "stress.csv").open(newline="") as stream:
    samples = list(csv.DictReader(stream))
expected = {(n,hz) for n in (250,500,1000,2000,4000) for hz in (60,120)}
if len(samples) != len(expected):
    raise SystemExit("Incorrect benchmark length")
for row in samples:
    n,hz=int(row["beads"]),int(row["physics_hz"])
    if (n,hz) not in expected or f"Stress check {n} beads {n} awake at {hz} Hz" not in log:
        raise SystemExit(f"Unverified bead count {n} and rate {hz}")
    expected.remove((n,hz))
    if any(not math.isfinite(float(value)) or float(value)<0 for value in row.values()):
        raise SystemExit(f"Invalid timing sample {row}")
    if float(row["elapsed_s"])<2.5 or float(row["ticks_per_s"])<=0 or float(row["render_fps"])<=0:
        raise SystemExit(f"Short timing sample {row}")
print("Passed 9 stages at 60 and 120 Hz, 20 frames, 10 benchmark runs, timing, interpolation and replay", *digests)
