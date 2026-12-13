"""Exercise actual CMake FindFLTK discovery on a synthetic MSYS2 layout.
No real FLTK link/ABI or Windows execution is tested by this fixture.
"""
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CACHE = ROOT / 'tools/cmake/Installed-FLTK13.cmake'
CMAKE = shutil.which('cmake')

@unittest.skipUnless(CMAKE, 'CMake is required')
class InstalledFltkTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='plc fltk test ')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.prefix = self.root / 'target prefix'
        for rel in ('include/FL/Fl.H', 'lib/libfltk.dll.a', 'lib/libfltk_images.dll.a', 'share/fltk/FLTKConfig.cmake'):
            p = self.prefix / rel
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_text('# synthetic fixture\n')
        self.src = self.root / 'src'
        self.src.mkdir()
        (self.src / 'CMakeLists.txt').write_text('''cmake_minimum_required(VERSION 3.20)
project(FindInstalledFltk NONE)
# Exercise Windows branch without requiring a host Windows compiler.
set(WIN32 TRUE)
set(UNIX FALSE)
set(APPLE FALSE)
set(FLTK_SKIP_FLUID TRUE)
set(FLTK_SKIP_OPENGL TRUE)
set(FLTK_SKIP_FORMS TRUE)
find_package(FLTK REQUIRED MODULE)
if(NOT FLTK_INCLUDE_DIR STREQUAL "${PLC_FLTK_PREFIX}/include")
  message(FATAL_ERROR "Incorrect header prefix: ${FLTK_INCLUDE_DIR}")
endif()
foreach(lib IN ITEMS libfltk.dll.a libfltk_images.dll.a)
  if(NOT "${PLC_FLTK_PREFIX}/lib/${lib}" IN_LIST FLTK_LIBRARIES)
    message(FATAL_ERROR "Expected target import library ${lib}, got ${FLTK_LIBRARIES}")
  endif()
endforeach()
''')

    def configure(self, *extra):
        return subprocess.run([CMAKE, '-S', str(self.src), '-B', str(self.root / 'build'), '-G', 'Ninja',
                               f'-DPLC_FLTK_PREFIX={self.prefix.as_posix()}', *extra],
                              text=True, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

    def test_old_hint_triggers_missing_build_cache(self):
        result = self.configure(f'-DFLTK_DIR={self.prefix.as_posix()}/share/fltk')
        # The old behavior is a reproducer, not a requirement on future CMake releases.
        if 'CMakeCache.txt' not in result.stdout:
            self.skipTest('This CMake no longer reproduces the old cache lookup')
        self.assertNotEqual(result.returncode, 0, result.stdout)

    def test_manual_import_libraries_work_without_build_cache(self):
        result = self.configure('-C', str(CACHE))
        self.assertEqual(result.returncode, 0, result.stdout)
        self.assertIn('using installed FLTK 1.3', result.stdout)
        self.assertNotIn('Cannot load cache', result.stdout)

    def test_missing_import_library_is_actionable(self):
        (self.prefix / 'lib/libfltk_images.dll.a').unlink()
        result = self.configure('-C', str(CACHE))
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertIn('FLTK 1.3 target package incomplete', result.stdout)
        self.assertIn('libfltk_images.dll.a', result.stdout)

if __name__ == '__main__':
    unittest.main()
