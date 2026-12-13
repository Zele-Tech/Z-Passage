from pathlib import Path
import re
import unittest
ROOT = Path(__file__).resolve().parents[1]

class OpenSSLKeyTool(unittest.TestCase):
    def test_supported_version_pattern(self):
        script = (ROOT / 'tools/Create-UpdateKey.ps1').read_text()
        pattern = re.search(r"\$versionText -match '([^']+)'", script)[1]
        for value in ('OpenSSL 3.5.10 1 Dec 2026', 'OpenSSL 4.1.1 1 Dec 2026'):
            self.assertRegex(value, pattern)
        for value in ('OpenSSL 1.1.1', 'LibreSSL 4.1.1', 'OpenSSL 4.1.1-beta1', 'OpenSSL 5.0.0'):
            self.assertNotRegex(value, pattern)
    def test_key_protection_unchanged(self):
        s = (ROOT / 'tools/Create-UpdateKey.ps1').read_text()
        self.assertIn('rsa_keygen_bits:3072 -aes-256-cbc', s)
        self.assertIn('[IO.File]::Copy($public,$dest,$false)', s)
        self.assertIn("-cne 'CREATE'", s)
        self.assertLess(s.index('Test-Path -LiteralPath $keyDir'), s.index('genpkey'))
        self.assertIn('OpenSSL-Win64-ARM/bin/openssl.exe', s)
