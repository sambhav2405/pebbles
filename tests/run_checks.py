"""Run suites against an isolated test build. Some legacy checks only print failures."""
import os
import re
import subprocess
import sys
from pathlib import Path

def main():
    # Windows runners default to a legacy code page when stdout is redirected.
    sys.stdout.reconfigure(encoding='utf-8')
    exe = Path(sys.argv[1]).resolve(strict=True)
    failures = []
    for name in sys.argv[2:] or ['guard', 'journey', 'vault', 'luna', 'web', 'privacy']:
        if not re.fullmatch('[a-z_]+', name):
            raise ValueError('Expected a test suite name')
        script = Path(__file__).with_name(name + '.py')
        try:
            run = subprocess.run([sys.executable, '-u', str(script), str(exe)],
                                 env={**os.environ, 'PYTHONIOENCODING': 'utf-8'},
                                 stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                 encoding='utf-8', errors='replace', timeout=900)
        except subprocess.TimeoutExpired:
            print(f'{name} timed out', flush=True)
            failures.append(name)
            continue
        print(run.stdout, flush=True)
        if run.returncode or re.search(r'(?im)^FAIL(?:ED)?\b|\b[1-9]\d* failed\b', run.stdout):
            failures.append(name)
    print('Failed suites', failures)
    return bool(failures)

if __name__ == '__main__':
    sys.exit(main())
