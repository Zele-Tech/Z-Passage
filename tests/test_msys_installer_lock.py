"""Static regression for the exact V0.11 nightly/stable asset selection failure.
Does not execute PowerShell or install MSYS2.
"""
import re
import unittest
from pathlib import Path

SOURCE = (Path(__file__).resolve().parents[1] / 'tools/Provision-Windows.ps1').read_text(encoding="utf-8")

class InstallerLock(unittest.TestCase):
    def test_stable_release_and_both_architectures(self):
        block = SOURCE.split('function Get-MsysInstallerAsset', 1)[1].split('function Get-MsysRoot', 1)[0]
        self.assertIn("$tag = '2026-11-20'", block)
        self.assertIn('https://github.com/msys2/msys2-installer/releases/download/$tag/$name', block)
        hashes = dict(re.findall(r"'(arm64|x86_64)'\s*\{\s*\$sha = '([0-9a-f]{64})'", block))
        self.assertEqual(hashes, {
            'arm64': '727a09f3c010bacaaeb4af2f3a28f90893c3e7d6a632086dffa8d4eae2cc8759',
            'x86_64': '8b715fa9e2a667f5c21b34a02d75185eead325370b9a7e5851cf56ae09160370',
        })
        self.assertIn('msys2-$AssetArch-$($tag.Replace', block)
        self.assertIn('Unsupported MSYS2 installer architecture', block)

    def test_no_latest_api_and_verification_before_execution(self):
        root = SOURCE.split('function Get-MsysRoot', 1)[1].split('function Ensure-MsysTarget', 1)[0]
        self.assertNotIn('https://api.github.com/repos/msys2/msys2-installer/releases/latest', root)
        self.assertIn('Get-MsysInstallerAsset $cfg.Asset', root)
        self.assertIn('Get-Download $asset.Url $asset.Name', root)
        self.assertIn('Remove-Item -LiteralPath $cached -Force', root)
        self.assertLess(root.index('MSYS2 installer SHA256 mismatch'), root.index('Start-Installer $file'))
        self.assertIn('Remove-Item -LiteralPath $file -Force', root)

    def test_probe_cleanup_is_best_effort(self):
        cleanup = SOURCE.split('function Remove-CompilerProbe', 1)[1].split('function Invoke-CompilerProbe', 1)[0]
        self.assertIn('$attempt -le 5', cleanup)
        self.assertIn('-ErrorAction Stop', cleanup)
        self.assertIn('catch {', cleanup)
        self.assertIn('Write-Warning "Temporary probe cleanup deferred:', cleanup)
        self.assertNotIn('throw ', cleanup)
        probe = SOURCE.split('function Ensure-MsysTarget', 1)[1].split('function New-TargetToolchain', 1)[0]
        self.assertIn("[guid]::NewGuid().ToString('N')", probe)
        self.assertIn('} finally { Remove-CompilerProbe $probe }', probe)
        self.assertLess(probe.index('Collect-EngineRuntime.py'), probe.index('Invoke-CompilerProbe'))

    def test_probe_execution_remains_mandatory(self):
        run = SOURCE.split('function Invoke-CompilerProbe', 1)[1].split('function Ensure-MsysTarget', 1)[0]
        self.assertIn('$process.WaitForExit(30000)', run)
        self.assertIn('$code = $process.ExitCode', run)
        self.assertIn('$null -eq $code -or $code -ne 0', run)
        self.assertIn('throw "Compiler probe execution failed', run)
        self.assertIn('} finally { $process.Dispose() }', run)

    def test_target_failure_isolated(self):
        build = (Path(__file__).resolve().parents[1] / 'tools/Build-All.ps1').read_text(encoding="utf-8")
        body = build.split('$results = @{}',1)[1].split("Write-Host '=== Target results ==='",1)[0]
        self.assertIn('foreach ($arch in $targets) {\n        try {', body)
        self.assertLess(body.index('Ensure-MsysTarget $arch'), body.index('Build-Engine.ps1'))
        self.assertLess(body.index('Build-Installer.ps1'), body.index("$results[$arch] = 'PASS (installer ready; GUI runtime not tested)'"))
        self.assertIn("$results[$arch] = 'FAIL: '", body)
        self.assertIn('$rc = 1', body)
        self.assertIn('exit $rc', build)

if __name__ == '__main__':
    unittest.main()
