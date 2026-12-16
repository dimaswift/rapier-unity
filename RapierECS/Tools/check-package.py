"""Install the package in an isolated project and execute the README and package tests."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[1]
builds = root / 'Builds'
builds.mkdir(exist_ok=True)
package = root / 'Packages/com.dimaswift.rapier2d'
metadata = json.loads((package / 'package.json').read_text())
name, version = metadata['name'], metadata['version']
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--git', action='store_true', help='Install the exact Git URL documented in README.md')
args = parser.parse_args()
label = 'git-consumer' if args.git else 'consumer'
editor = Path(os.getenv('UNITY_EDITOR', '/Applications/Unity/Hub/Editor/6000.7.0f1/Unity.app'))
readme = (package / 'README.md').read_text()
git_url = re.search(r'```text\n(ssh://[^\n]+)\n```', readme)[1]
examples = re.findall(r'```csharp\n(.*?)\n```', readme, re.S)
if len(examples) != 3:
    raise RuntimeError('Update consumer checks for the current README examples')
example, timestep, direct = examples
archive = builds / (name + '-' + version + '.tgz')
if not archive.is_file():
    raise SystemExit('Run python3 Tools/package.py first')
with tempfile.TemporaryDirectory(prefix='Consumer-', dir=builds) as tmp:
    project = Path(tmp)
    for folder in ('Assets/Editor', 'ProjectSettings', 'Packages'):
        (project / folder).mkdir(parents=True)
    shutil.copy2(root / 'ProjectSettings/ProjectVersion.txt', project / 'ProjectSettings')
    source = git_url if args.git else 'file:' + os.path.relpath(archive, project / 'Packages')
    manifest = {'dependencies': {name: source, 'com.unity.test-framework': '1.9.0'}, 'testables': [name]}
    (project / 'Packages/manifest.json').write_text(json.dumps(manifest, indent=2))
    editor_dir = project / 'Assets/Editor'
    definition = json.loads((package / 'Tests/Editor/Rapier2D.Tests.asmdef').read_text())
    definition['name'] = 'Rapier2D.Readme'
    (editor_dir / 'Rapier2D.Readme.asmdef').write_text(json.dumps(definition, indent=2))
    (editor_dir / 'RapierExample.cs').write_text(example)
    checks = """using NUnit.Framework;
using Rapier2D;
using Unity.Entities;
using Unity.Mathematics;
namespace Rapier2D.Readme {
    public class Examples {
        [Test] public void Simulate() {
            var ball=RapierExample.Simulate();
            Assert.AreEqual(2,ball.Id);
            Assert.AreEqual(.5f,ball.Position.y,.03f);
            Assert.Greater(ball.Position.x,0f);
        }
        [Test] public void ConfigureRate() {
            using var world=new World("Clock");
            TIMESTEP
            Assert.AreEqual(1f/120f,world.GetOrCreateSystemManaged<FixedStepSimulationSystemGroup>().Timestep,1e-6f);
        }
        static byte[] Checkpoint() {
            DIRECT
        }
        [Test] public void DirectApi() {
            using var restored=new RapierWorld();
            restored.Restore(Checkpoint());
            Assert.AreEqual(1,restored.Tick);
            Assert.Greater(restored.GetBody(1).Position.x,0f);
        }
    }
}
"""
    (editor_dir / 'Examples.cs').write_text(checks.replace('TIMESTEP', timestep).replace('DIRECT', direct))
    log = builds / (label + '.log')
    result = builds / (label + '.xml')
    fresh = project / 'results.xml'
    command = [editor / 'Contents/MacOS/Unity', '-batchmode', '-nographics', '-projectPath', project,
               '-runTests', '-testPlatform', 'EditMode', '-testFilter', 'Rapier2D',
               '-testResults', fresh, '-logFile', log]
    status = subprocess.run(command)
    if fresh.exists():
        shutil.copy2(fresh, result)
    if status.returncode or not fresh.exists():
        raise SystemExit(f'Unity exited with {status.returncode}. Check {log}')
    report = ET.parse(fresh).getroot()
    cases = report.findall('.//test-case')
    docs = [case for case in cases if case.get('fullname','').startswith('Rapier2D.Readme.')]
    if len(docs) != 3 or len(cases)-len(docs) < 17 or any(case.get('result')!='Passed' for case in cases):
        raise SystemExit(f'Incomplete or failed test run. Check {result}')
    source_type = 'git' if args.git else 'local-tarball'
    subprocess.run([sys.executable, root / 'Tools/verify-install.py', project, source_type], check=True)
    entry = json.loads((project / 'Packages/packages-lock.json').read_text())['dependencies'][name]
    if args.git:
        revision = subprocess.check_output(['git', 'rev-parse', git_url.split('#')[-1]+'^{commit}'],
                                           cwd=root, text=True).strip()
        if entry['hash'] != revision:
            raise RuntimeError(f"Expected {revision}, Unity installed {entry['hash']}")
        print('Git revision', revision)
    print(f'{name} from {source_type}: {len(cases)-len(docs)} package tests and {len(docs)} README examples passed')
