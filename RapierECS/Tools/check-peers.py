"""Start two independent Unity CLI processes on loopback. Compare all 32 digest bytes."""
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import time

root = Path(__file__).resolve().parents[1]
builds = root / "Builds"
package = root / "Packages/com.dimaswift.rapier2d"
meta = json.loads((package / "package.json").read_text())
tarball = builds / (meta["name"] + "-" + meta["version"] + ".tgz")
editor = Path(os.getenv("UNITY_EDITOR", "/Applications/Unity/Hub/Editor/6000.7.0f1/Unity.app"))
cli = editor / "Contents/MacOS/Unity"
if not tarball.is_file():
    raise SystemExit("Run python3 Tools/package.py first")


def launch(role, **settings):
    project = builds / ("Peer-" + role)
    for folder in ("ProjectSettings", "Assets/Editor", "Packages"):
        (project / folder).mkdir(exist_ok=True, parents=True)
    shutil.copy2(root / "ProjectSettings/ProjectVersion.txt", project / "ProjectSettings")
    shutil.copy2(root / "Tools/Peers/PeerCheck.cs", project / "Assets/Editor")
    source = package if role == "authority" else tarball
    dependency = "file:" + os.path.relpath(source, project / "Packages")
    manifest = {"dependencies": {meta["name"]: dependency}}
    (project / "Packages/manifest.json").write_text(json.dumps(manifest, indent=2))
    env = dict(os.environ, RAPIER_TEST_ROLE=role, **settings)
    log = builds / ("peer-" + role + ".log")
    process = subprocess.Popen([cli, "-batchmode", "-nographics", "-quit",
                                "-projectPath", project, "-executeMethod", "PeerCheck.Run",
                                "-logFile", log], env=env)
    running.append(process)
    return process, log


running = []
try:
    with tempfile.TemporaryDirectory() as temp:
        ready = Path(temp) / "port"
        host = launch("authority", RAPIER_TEST_READY=str(ready))
        stop = time.monotonic() + 180
        while not ready.exists() or not ready.stat().st_size:
            if host[0].poll() is not None or time.monotonic() >= stop:
                raise SystemExit(f"Authority failed to start. See {host[1]}")
            time.sleep(.2)
        client = launch("prediction", RAPIER_TEST_PORT=ready.read_text())
        results = []
        for proc, log in (client, host):
            code = proc.wait(timeout=180)
            match = re.search(r"^Peer test passed 1280 ticks, 64 corrections, digest [0-9A-F]{64}$",
                              log.read_text(), re.M)
            if code or not match:
                raise SystemExit(f"Peer verification failed. See {log}")
            results.append(match[0])
        if results[0] != results[1]:
            raise SystemExit("The two processes reported different final digests")
        subprocess.run([sys.executable, root / "Tools/verify-install.py", builds / "Peer-prediction"], check=True)
        print(results[0])
finally:
    for proc in running:
        if proc.poll() is None:
            proc.terminate()
            proc.wait(timeout=30)
