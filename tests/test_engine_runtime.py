"""Synthetic PE fixtures for recursive import collection (not Windows execution)."""
import importlib.util
from pathlib import Path
import struct
import tempfile
import unittest
spec = importlib.util.spec_from_file_location('runtime', Path(__file__).resolve().parents[1]/'tools/Collect-EngineRuntime.py')
runtime = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runtime)


def fixture(path, machine=0xaa64, normal=(), delay=()):
    dos = bytearray(64); dos[:2] = b'MZ'; struct.pack_into('<I', dos, 60, 64)
    opt = bytearray(240); struct.pack_into('<H', opt, 0, 0x20b)
    struct.pack_into('<Q', opt, 24, 0x140000000)
    struct.pack_into('<I', opt, 60, 512); struct.pack_into('<I', opt, 108, 16)
    section = bytearray(40); section[:6] = b'.idata'; struct.pack_into('<IIII', section, 8, 1024, 4096, 1024, 512)
    data = bytearray(1024)
    name_off = 512
    for index, table, width, names in ((1,0,20,normal),(13,256,32,delay)):
        if not names: continue
        struct.pack_into('<II', opt, 112 + index*8, 4096 + table, (len(names)+1)*width)
        for i, name in enumerate(names):
            b = name.encode('ascii')+b'\0'; data[name_off:name_off+len(b)] = b
            if index == 1: struct.pack_into('<I', data, table+i*width+12, 4096+name_off)
            else: struct.pack_into('<II', data, table+i*width, 1, 4096+name_off)
            name_off += len(b)
    headers = dos+b'PE\0\0'+struct.pack('<HHIIIHH', machine,1,0,0,0,len(opt),2)+opt+section
    path.write_bytes(headers+bytes(512-len(headers))+data)

class RuntimeTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(); self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name); self.bin = self.root/'bin'; self.out = self.root/'out'; self.os = self.root/'sys'
        for p in (self.bin,self.out,self.os): p.mkdir()
        self.exe = self.out/'Z-Passage-HMI.exe'
    def collect(self): return runtime.collect(self.exe,self.bin,self.out,self.os,'ARM64')
    def test_recursive_and_delay_import(self):
        fixture(self.exe, normal=['a.dll','KERNEL32.DLL'], delay=['b.dll','api-ms-win-core-file-l1-1-0.dll'])
        fixture(self.bin/'a.dll', normal=['c.dll']); fixture(self.bin/'b.dll'); fixture(self.bin/'c.dll', normal=['a.dll'])
        (self.os/'kernel32.dll').touch()
        self.assertEqual(self.collect(), ['a.dll','b.dll','c.dll'])
        self.assertFalse((self.out/'kernel32.dll').exists())
    def test_missing(self):
        fixture(self.exe, normal=['absent.dll'])
        with self.assertRaisesRegex(ValueError,'Unresolved import'): self.collect()
    def test_wrong_machine(self):
        fixture(self.exe, normal=['a.dll']); fixture(self.bin/'a.dll', 0x8664)
        with self.assertRaises(ValueError): self.collect()
        self.assertFalse((self.out/'a.dll').exists())
    def test_bad_import_name(self):
        fixture(self.exe, normal=['../a.dll'])
        with self.assertRaisesRegex(ValueError,'Unsafe DLL'): self.collect()
    def test_existing_wrong_machine(self):
        fixture(self.exe, normal=['a.dll']); fixture(self.bin/'a.dll'); fixture(self.out/'a.dll',0x8664)
        with self.assertRaises(ValueError): self.collect()

if __name__ == '__main__': unittest.main()
