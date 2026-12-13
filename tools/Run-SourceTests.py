#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Run all source unit tests; CLI engine tests run separately in Build-Engine."""
from pathlib import Path
import sys
import subprocess
import unittest
if not sys.flags.utf8_mode:
    sys.exit(subprocess.call([sys.executable, "-X", "utf8", __file__, *sys.argv[1:]]))
root = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(root / 'tests'))
loader = unittest.TestLoader()
suite = unittest.TestSuite()
for path in sorted((root / 'tests').glob('test_*.py')):
    if path.name not in {'test_hmi_options.py', 'test_window_title.py'}:
        suite.addTests(loader.loadTestsFromName(path.stem))
result = unittest.TextTestRunner(verbosity=2).run(suite)
sys.exit(0 if result.wasSuccessful() else 1)
