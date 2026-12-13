"""Synthetic PE header fixtures verify fail-closed architecture checks; no actual EXEs."""
import importlib.util
from pathlib import Path
import struct
import tempfile
import unittest
spec = importlib.util.spec_from_file_location('verify_pe', Path(__file__).resolve().parents[1]/'tools/Verify-Windows-Binaries.py')
verify = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verify)

def fixture(path, machine, magic=0x20b):
    dos = bytearray(64); dos[:2] = b'MZ'; struct.pack_into('<I', dos, 60, 64)
    optional = bytearray(112); struct.pack_into('<H', optional, 0, magic)
    path.write_bytes(dos + b'PE\0\0' + struct.pack('<HHIIIHH', machine, 1, 0, 0, 0, len(optional), 2) + optional)

class TestPE(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.addCleanup(self.tmp.cleanup); self.root = Path(self.tmp.name)
    def test_x64_and_arm64(self):
        p = self.root/'Z-Passage-HMI.exe'
        for arch, machine in verify.MACHINE.items():
            fixture(p, machine); verify.verify_engine(self.root, arch)
    def test_reject_x64_in_arm64(self):
        fixture(self.root/'Z-Passage-HMI.exe', 0x8664)
        with self.assertRaises(ValueError): verify.verify_engine(self.root, 'ARM64')
    def test_reject_mixed_engine_dll(self):
        fixture(self.root/'Z-Passage-HMI.exe', 0xAA64); fixture(self.root/'bad.dll', 0x8664)
        with self.assertRaises(ValueError): verify.verify_engine(self.root, 'ARM64')
    def test_reject_missing_or_invalid(self):
        with self.assertRaises(ValueError): verify.verify_engine(self.root, 'ARM64')
        (self.root/'Z-Passage-HMI.exe').write_bytes(b'MZ')
        with self.assertRaises(ValueError): verify.verify_engine(self.root, 'ARM64')
    def test_reject_32bit(self):
        fixture(self.root/'Z-Passage-HMI.exe', 0x14c, 0x10b)
        with self.assertRaises(ValueError): verify.verify_engine(self.root, 'x64')
    def test_manager_requires_runtime(self):
        for name in ('Z-Passage.exe','coreclr.dll','hostfxr.dll','Microsoft.UI.Xaml.dll'):
            fixture(self.root/name, 0xAA64)
        # Managed assemblies may have an AnyCPU PE32 header; intentionally not checked as native.
        fixture(self.root/'managed.dll', 0x14c, 0x10b)
        verify.verify_manager(self.root, 'ARM64')
        with self.assertRaises(OSError): verify.verify_manager(self.root, 'ARM64', True)
        (self.root/'coreclr.dll').unlink()
        with self.assertRaises(ValueError): verify.verify_manager(self.root, 'ARM64')

if __name__ == '__main__': unittest.main()
