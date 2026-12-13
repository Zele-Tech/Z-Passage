"""Copy the application resource index and compiled XAML from build to publish.
Windows App SDK unpackaged Publish can omit these files (issue #6720).
No search across target directories and no substitution of SDK resource indexes.
"""
from pathlib import Path
import argparse
import hashlib
import shutil
import sys

REQUIRED = ('Z-Passage.pri', 'App.xbf', 'MainWindow.xbf')


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def publish_resources(compiled, publish):
    compiled, publish = Path(compiled).resolve(), Path(publish).resolve()
    if compiled == publish or not publish.is_dir():
        raise ValueError('Expected separate existing build and publish directories')
    # Validate all inputs before modifying the destination.
    for name in REQUIRED:
        src = compiled / name
        if not src.is_file() or src.stat().st_size == 0:
            raise ValueError(f'Missing or empty compiled application resource: {src}')
    for name in REQUIRED:
        src, dst = compiled / name, publish / name
        expected = digest(src)
        if not dst.is_file() or digest(dst) != expected:
            shutil.copy2(src, dst)
        if digest(dst) != expected:
            raise ValueError(f'Published resource differs from build: {dst}')
        print(f'Application XAML resource verified: {name} ({dst.stat().st_size} bytes) SHA256={expected}')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--compiled', required=True, type=Path)
    parser.add_argument('--publish', required=True, type=Path)
    args = parser.parse_args()
    try:
        publish_resources(args.compiled, args.publish)
    except (OSError, ValueError) as exc:
        print(exc, file=sys.stderr)
        sys.exit(1)
