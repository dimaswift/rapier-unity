"""Measure projectile spacing on the regular Unity Update path at both native tick rates."""
import argparse
import csv
import math
import os
from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / 'Builds/Flight'
player = root / 'Builds/Threadmill.app/Contents/MacOS/RapierECS'


def measure(path, hz):
    with path.open(newline="") as stream:
        samples = [{key: float(value) for key, value in row.items()} for row in csv.DictReader(stream)]
    if {r['throw'] for r in samples} != {1, 2, 3}:
        raise ValueError(f'Incomplete throws in {path}')
    display = samples[0]['display_hz']
    if display <= 0 or any(r['physics_hz'] != hz or r['vsync'] != 1 for r in samples):
        raise ValueError('Missing display frequency or unexpected clock settings')

    # Horizontal velocity is 8 m/s with no damping. Exclude launch and landing.
    pairs = [(a, b) for a, b in zip(samples, samples[1:])
             if a['throw'] == b['throw'] and -6.2 < a['x'] < 5.9]
    if len(pairs) < 60:
        raise ValueError('Too few in-flight poses')
    seconds = [(b['x'] - a['x']) / 8 for a, b in pairs]
    if any(not math.isfinite(dt) or dt < 0 for dt in seconds):
        raise ValueError('Invalid or reversed flight')
    errors = [abs(dt - b['unity_dt_s']) for dt, (a, b) in zip(seconds, pairs)
              if b['unity_dt_s'] < min(1.5/display, 1/hz*4)]
    if not errors or max(errors) > .000025:
        raise ValueError('Interpolated position diverged from the game clock on an ordinary frame')
    ordered = sorted(seconds)
    return {
        'physics_hz': hz, 'display_hz': display, 'intervals': len(seconds),
        'motion_p05_ms': round(1000*ordered[int(.05*len(ordered))], 4),
        'motion_p95_ms': round(1000*ordered[int(.95*len(ordered))], 4),
        'long_intervals': sum(dt > 1.5/display for dt in seconds),
        'repeated_positions': seconds.count(0),
        'max_regular_error_us': round(1e6*max(errors), 3),
    }


if __name__ == '__main__':
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument('--verify-only', action='store_true')
    args.add_argument('--fullscreen', action='store_true')
    options = args.parse_args()
    output.mkdir(exist_ok=True, parents=True)
    label = 'fullscreen' if options.fullscreen else 'window'
    results = []
    for hz in (60, 120):
        path = output / f'{label}-{hz}.csv'
        log = path.with_suffix('.log')
        if not options.verify_only:
            env = dict(os.environ, THREADMILL_TRACE=str(path), THREADMILL_HZ=str(hz))
            for key in ('THREADMILL_CAPTURE', 'UNITY_USE_METAL_DISPLAY_LINK'):
                env.pop(key, None)
            mode = (['-screen-fullscreen','1','-window-mode','borderless'] if options.fullscreen
                    else ['-screen-fullscreen','0','-screen-width','1440','-screen-height','810'])
            subprocess.run([player, *mode, '-logFile', log], env=env, timeout=180, check=True,
                           stdout=subprocess.DEVNULL)
        text = log.read_text()
        if 'Flight trace ' not in text or 'CAMetalDisplayLink created' not in text or 'Exception:' in text:
            raise RuntimeError(f'Check the player log at {log}')
        results.append(measure(path, hz))
        print(results[-1])
    with (output / (label+'-summary.csv')).open('w', newline='') as stream:
        writer=csv.DictWriter(stream, fieldnames=results[0].keys())
        writer.writeheader()
        writer.writerows(results)
