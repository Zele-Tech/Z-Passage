#!/usr/bin/env python3
"""Verify PE machine and architecture for core launch binaries. NOT a runtime test."""
import argparse
from pathlib import Path
import struct
import sys

MACHINE = {'x64': 0x8664, 'ARM64': 0xAA64}

def machine(path):
    with path.open('rb') as f:
        dos = f.read(64)
        if len(dos) != 64 or dos[:2] != b'MZ':
            raise ValueError(f'Not a PE file: {path}')
        offset, = struct.unpack_from('<I', dos, 60)
        if offset < 64 or offset > path.stat().st_size - 24:
            raise ValueError(f'Invalid PE offset: {path}')
        f.seek(offset)
        coff = f.read(24)
        if coff[:4] != b'PE\0\0':
            raise ValueError(f'Invalid PE signature: {path}')
        arch, sections, _, _, _, optional_size, characteristics = struct.unpack('<HHIIIHH', coff[4:])
        if not sections or optional_size < 112 or not characteristics & 2:
            raise ValueError(f'Not an executable PE image: {path}')
        optional = f.read(optional_size)
        if len(optional) != optional_size or struct.unpack_from('<H', optional)[0] != 0x20b:
            raise ValueError(f'Not a complete PE32+ image: {path}')
        return arch

def require(path, arch):
    if not path.is_file():
        raise ValueError(f'Missing required binary: {path}')
    actual = machine(path)
    if actual != MACHINE[arch]:
        raise ValueError(f'{path}: machine 0x{actual:04X}, expected {arch} (0x{MACHINE[arch]:04X})')
    print(f'{arch}: {path.name}')

def case_file(directory, name):
    files = [p for p in directory.iterdir() if p.is_file() and p.name.casefold() == name.casefold()]
    if len(files) != 1:
        raise ValueError(f'Missing or ambiguous {name} in {directory}')
    return files[0]

def verify_engine(directory, arch):
    require(case_file(directory, 'Z-Passage-HMI.exe'), arch)
    if any(p.is_file() and p.name.casefold() == 'vncviewer.exe' for p in directory.iterdir()):
        raise ValueError('Legacy viewer unexpectedly present in HMI payload')
    # Engine is all native, unlike the managed WinUI assembly directory.
    for p in sorted(directory.rglob('*')):
        if p.is_file() and p.suffix.lower() == '.dll':
            require(p, arch)

def verify_manager(directory, arch, with_engine=False):
    # Do not misclassify AnyCPU managed assemblies as foreign native binaries.
    for name in ('Z-Passage.exe', 'coreclr.dll', 'hostfxr.dll', 'Microsoft.UI.Xaml.dll'):
        require(case_file(directory, name), arch)
    if with_engine:
        verify_engine(directory / 'engine', arch)

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--arch', required=True, choices=MACHINE)
    group = parser.add_mutually_exclusive_group(required=True)
    group.add_argument('--engine', type=Path)
    group.add_argument('--manager', type=Path)
    parser.add_argument('--with-engine', action='store_true')
    args = parser.parse_args()
    try:
        if args.engine:
            if args.with_engine: raise ValueError('--with-engine requires --manager')
            verify_engine(args.engine, args.arch)
        else:
            verify_manager(args.manager, args.arch, args.with_engine)
    except (ValueError, OSError, struct.error) as e:
        print(f'FAIL: {e}', file=sys.stderr)
        return 1
    print('PE architecture gate PASS; not an import-closure, signature, installer or runtime test.')
    return 0

if __name__ == '__main__':
    sys.exit(main())
