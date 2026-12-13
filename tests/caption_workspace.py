"""Retain Windows build test executables; standalone cleanup is best effort.

A just-exited emulated x64 executable may remain locked on Windows ARM64.
Cleanup must never mask the compiler/test result or make a passing test fail.
"""
from contextlib import contextmanager
from pathlib import Path
import shutil
import sys
import tempfile
import time


@contextmanager
def caption_workspace(work_dir=None):
    if work_dir is not None:
        directory = Path(work_dir).resolve()
        # Fresh build tree: never overwrite or remove an existing directory.
        directory.mkdir(parents=True, exist_ok=False)
        yield directory
        return

    directory = Path(tempfile.mkdtemp(prefix='plc-caption-'))
    try:
        yield directory
    finally:
        for attempt in range(5):
            try:
                shutil.rmtree(directory)
                break
            except FileNotFoundError:
                if not directory.exists():
                    break
            except OSError as error:
                if attempt == 4:
                    print(f'WARNING: temporary caption test cleanup deferred: {directory}: {error}', file=sys.stderr)
                    break
            if attempt < 4:
                time.sleep(0.25 * (attempt + 1))
