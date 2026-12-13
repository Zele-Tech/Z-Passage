import contextlib
import io
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from caption_workspace import caption_workspace

ROOT = Path(__file__).resolve().parents[1]

class CaptionWorkspaceTests(unittest.TestCase):
    def test_build_directory_retained(self):
        with tempfile.TemporaryDirectory() as temp:
            work = Path(temp) / 'caption-test'
            with patch('caption_workspace.shutil.rmtree') as cleanup:
                with caption_workspace(work) as path:
                    (path / 'caption.exe').write_bytes(b'test')
                cleanup.assert_not_called()
            self.assertEqual((work / 'caption.exe').read_bytes(), b'test')
            with self.assertRaises(FileExistsError):
                with caption_workspace(work):
                    self.fail('existing work directory must not be reused')

    def test_standalone_cleanup(self):
        with caption_workspace() as path:
            self.assertTrue(path.is_dir())
        self.assertFalse(path.exists())

    def test_transient_lock_retries(self):
        with tempfile.TemporaryDirectory() as temp:
            work = Path(temp) / 'caption'
            work.mkdir()
            with patch('caption_workspace.tempfile.mkdtemp', return_value=str(work)), patch('caption_workspace.shutil.rmtree', side_effect=[PermissionError('locked'), None]) as cleanup, patch('caption_workspace.time.sleep'):
                with caption_workspace():
                    pass
                self.assertEqual(cleanup.call_count, 2)

    def test_persistent_lock_warns_not_fails(self):
        with tempfile.TemporaryDirectory() as temp:
            work = Path(temp) / 'caption'
            work.mkdir()
            log = io.StringIO()
            with patch('caption_workspace.tempfile.mkdtemp', return_value=str(work)), patch('caption_workspace.shutil.rmtree', side_effect=PermissionError('WinError 5')) as cleanup, patch('caption_workspace.time.sleep'), contextlib.redirect_stderr(log):
                with caption_workspace():
                    pass
                self.assertEqual(cleanup.call_count, 5)
            self.assertIn('cleanup deferred', log.getvalue())

    def test_real_test_failure_remains_failure(self):
        with tempfile.TemporaryDirectory() as temp:
            work = Path(temp) / 'caption'
            work.mkdir()
            with patch('caption_workspace.tempfile.mkdtemp', return_value=str(work)), patch('caption_workspace.shutil.rmtree', side_effect=PermissionError('locked')), patch('caption_workspace.time.sleep'), contextlib.redirect_stderr(io.StringIO()):
                with self.assertRaises(subprocess.CalledProcessError) as exc:
                    with caption_workspace():
                        raise subprocess.CalledProcessError(17, ['caption.exe'])
                self.assertEqual(exc.exception.returncode, 17)

    def test_build_keeps_execution_gate(self):
        engine = (ROOT/'tools/Build-Engine.ps1').read_text(encoding="utf-8")
        caption = (ROOT/'tests/test_window_title.py').read_text(encoding="utf-8")
        self.assertIn("--work-dir (Join-Path $build 'caption-test')", engine)
        self.assertIn("Assert-Exit 'HMI caption regression test'", engine)
        self.assertIn("subprocess.run([str(exe)], check=True)", caption)
        self.assertIn("'-UNDEBUG'", caption)

if __name__ == '__main__':
    unittest.main()
