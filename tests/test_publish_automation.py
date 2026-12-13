# SPDX-License-Identifier: GPL-2.0-or-later
import importlib.util
from pathlib import Path
import subprocess
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import patch
from zipfile import ZipFile

spec = importlib.util.spec_from_file_location('publisher', Path(__file__).resolve().parents[1] / 'tools/Publish-Release.py')
publisher = importlib.util.module_from_spec(spec)
spec.loader.exec_module(publisher)

class PublishAutomationTests(unittest.TestCase):
    def test_r2_profile(self):
        args = SimpleNamespace(r2_endpoint='https://example.invalid', bucket='example', aws_profile='z-passage')
        command = publisher.r2_command(args, 'get-object', 'stable.json')
        self.assertEqual(command[command.index('--profile') + 1], 'z-passage')

    def test_git_roundtrip_and_exclusion(self):
        with tempfile.TemporaryDirectory() as tmp:
            base = Path(tmp); root = base / 'checkout'; root.mkdir()
            remote = base / 'remote.git'
            def git(*args):
                return subprocess.run(['git', '-C', str(root), *map(str, args)], check=True, capture_output=True)
            git('init', '-b', 'main'); git('config', 'user.name', 'Fixture'); git('config', 'user.email', 'fixture@example.invalid')
            git('init', '--bare', remote); git('remote', 'add', 'origin', remote)
            (root / 'README.md').write_bytes(b'initial\n'); git('add', 'README.md'); git('commit', '-m', 'initial')
            (root / 'README.md').write_bytes(b'reviewed\n'); (root / 'private.txt').write_bytes(b'fixture secret')
            source = base / 'source.zip'
            with ZipFile(source, 'w') as z: z.write(root/'README.md', 'source/README.md')
            original = publisher.git_bytes
            def local_git(*args):
                # Simulate the MSYS native-process argument limitation.
                self.assertFalse(any('{' in arg or '}' in arg for arg in args))
                if args == ('remote', 'get-url', 'origin'):
                    return b'https://github.com/Zele-Tech/Z-Passage.git\n'
                return original(*args)
            with patch.object(publisher, 'ROOT', root), patch.object(publisher, 'git_bytes', side_effect=local_git):
                publisher.verify_git(source, 'v1.0.12', sync=True)
                publisher.verify_git(source, 'v1.0.12')
                self.assertEqual(set(publisher.commit_blobs('HEAD')), {'README.md'})
                git('tag', '-a', 'v1.0.12-annotated', '-m', 'Fixture')
                git('push', 'origin', 'refs/tags/v1.0.12-annotated')
                publisher.verify_git(source, 'v1.0.12-annotated')
                git('add', 'private.txt')
                with self.assertRaises(ValueError): publisher.verify_git(source, 'v1.0.13', sync=True)

    def test_dependency_archive_rejects_traversal(self):
        with tempfile.TemporaryDirectory() as tmp:
            archive = Path(tmp) / 'Z-Passage-V1.0.12-Dependency-Source.zip'
            with ZipFile(archive, 'w') as z: z.writestr('../bad', b'fixture')
            with self.assertRaises(ValueError): publisher.verify_dependency_archive(archive, '1.0.12')

if __name__ == '__main__': unittest.main()
