import importlib.util
from pathlib import Path
import tempfile
import unittest

spec = importlib.util.spec_from_file_location('publish_xaml', Path(__file__).resolve().parents[1] / 'tools/Publish-XamlResources.py')
mod = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mod)


class PublishResourcesTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.source = Path(self.tmp.name) / 'ARM64 build (with spaces)'
        self.dest = Path(self.tmp.name) / 'published output'
        self.source.mkdir(); self.dest.mkdir()
        for name in mod.REQUIRED:
            (self.source / name).write_bytes(name.encode())

    def test_copy_missing(self):
        mod.publish_resources(self.source, self.dest)
        for name in mod.REQUIRED:
            self.assertEqual((self.dest / name).read_bytes(), (self.source / name).read_bytes())

    def test_correct_existing_files(self):
        mod.publish_resources(self.source, self.dest)
        mod.publish_resources(self.source, self.dest)
        self.assertEqual(len(list(self.dest.iterdir())), 3)

    def test_replace_stale_resource_preserve_sdk(self):
        (self.dest / 'Z-Passage.pri').write_bytes(b'old')
        (self.dest / 'Microsoft.UI.pri').write_bytes(b'sdk')
        mod.publish_resources(self.source, self.dest)
        self.assertEqual((self.dest / 'Z-Passage.pri').read_bytes(), b'Z-Passage.pri')
        self.assertEqual((self.dest / 'Microsoft.UI.pri').read_bytes(), b'sdk')

    def test_missing_source_blocks_even_if_dest_exists(self):
        (self.source / 'MainWindow.xbf').unlink()
        (self.dest / 'MainWindow.xbf').write_bytes(b'stale')
        with self.assertRaises(ValueError):
            mod.publish_resources(self.source, self.dest)
        self.assertFalse((self.dest / 'Z-Passage.pri').exists())

    def test_empty_source_blocks(self):
        (self.source / 'Z-Passage.pri').write_bytes(b'')
        with self.assertRaises(ValueError):
            mod.publish_resources(self.source, self.dest)

    def test_same_directory_rejected(self):
        with self.assertRaises(ValueError):
            mod.publish_resources(self.source, self.source)


if __name__ == '__main__':
    unittest.main()
