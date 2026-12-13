#!/usr/bin/env python3
"""Collect recursively imported native DLLs from ONE target prefix; reject wrong PE machine.
Handles normal and delay-load import directories. Dynamic LoadLibrary calls need runtime tests.
"""
import argparse
import importlib.util
from pathlib import Path
import os
import shutil
import struct
import sys

spec = importlib.util.spec_from_file_location('verify', Path(__file__).with_name('Verify-Windows-Binaries.py'))
verify = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verify)


def imports(path):
    data = path.read_bytes()
    def read(fmt, off):
        if off < 0 or off + struct.calcsize(fmt) > len(data):
            raise ValueError(f'Truncated PE: {path}')
        return struct.unpack_from(fmt, data, off)
    pe, = read('<I', 60)
    _, n, _, _, _, opt_size, _ = read('<HHIIIHH', pe + 4)
    opt = pe + 24
    if read('<H', opt)[0] != 0x20b or opt_size < 112:
        raise ValueError(f'Expected PE32+: {path}')
    image_base, = read('<Q', opt + 24)
    size_headers, = read('<I', opt + 60)
    n_dirs, = read('<I', opt + 108)
    sections = []
    for i in range(n):
        off = opt + opt_size + i * 40
        vs, va, raw_size, raw_off = read('<IIII', off + 8)
        sections.append((va, vs, raw_off, raw_size))
    def offset(rva, size=1):
        if rva < size_headers and rva + size <= min(size_headers, len(data)):
            return rva
        for va, vs, raw, raw_size in sections:
            if va <= rva and rva + size <= va + raw_size and raw + rva - va + size <= len(data):
                return raw + rva - va
        raise ValueError(f'Unmapped RVA {rva:#x}: {path}')
    names = set()
    for index, width, name_index in ((1, 20, 3), (13, 32, 1)):
        if index >= n_dirs or 112 + (index + 1) * 8 > opt_size:
            continue
        rva, size = read('<II', opt + 112 + index * 8)
        if not rva and not size:
            continue
        if not rva or size < width:
            raise ValueError(f'Invalid import directory: {path}')
        for pos in range(0, size - width + 1, width):
            values = read('<'+'I'*(width//4), offset(rva + pos, width))
            if not any(values):
                break
            name_rva = values[name_index]
            if index == 13 and not values[0] & 1:
                name_rva -= image_base
            start = offset(name_rva)
            end = data.find(b'\0', start, min(len(data), start+260))
            if end < 0:
                raise ValueError(f'Invalid import name: {path}')
            name = data[start:end].decode('ascii').lower()
            if not name.endswith('.dll') or any(c in name for c in '/\\:'):
                raise ValueError(f'Unsafe DLL name {name!r}: {path}')
            names.add(name)
        else:
            raise ValueError(f'Unterminated import table: {path}')
    return names


def collect(exe, prefix, output, system, arch):
    pending = [exe]
    seen = set()
    copied = []
    while pending:
        p = pending.pop()
        verify.require(p, arch)
        if p.name.lower() in seen:
            continue
        seen.add(p.name.lower())
        for name in sorted(imports(p)):
            if name in seen:
                continue
            # Windows API sets are resolved by the OS, not packaged DLLs.
            if name.startswith(('api-ms-win-', 'ext-ms-win-')):
                continue
            # These are OS DLLs. Never copy files from Windows into the package.
            candidate = prefix / name
            if candidate.is_file():
                verify.require(candidate, arch)
                target = output / name
                if not target.exists():
                    shutil.copy2(candidate, target)
                    copied.append(name)
                pending.append(target)
            elif (system / name).is_file():
                continue
            else:
                raise ValueError(f'Unresolved import {name} from {p.name}')
    return sorted(copied)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--arch', choices=verify.MACHINE, required=True)
    p.add_argument('--probe', type=Path)
    p.add_argument('--engine', type=Path)
    p.add_argument('--prefix', type=Path)
    p.add_argument('--system', type=Path, default=Path(os.environ.get('SystemRoot','C:/Windows'))/'System32')
    a = p.parse_args()
    try:
        if a.probe:
            verify.require(a.probe, a.arch)
        elif a.engine and a.prefix:
            copied = collect(a.engine/'Z-Passage-HMI.exe', a.prefix, a.engine, a.system, a.arch)
            print('Imported target DLLs copied:', ', '.join(copied))
        else:
            p.error('Provide --probe or --engine and --prefix')
    except (OSError, ValueError, struct.error) as e:
        print(f'FAIL: {e}', file=sys.stderr)
        return 1
    return 0

if __name__ == '__main__':
    sys.exit(main())
