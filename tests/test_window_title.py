"""Compile and exercise the patched caption method with minimal stand-ins.
This is a C++ regression test, not a real FLTK or Windows GUI test.
"""
import argparse
from pathlib import Path
import os
import shutil
import subprocess
from caption_workspace import caption_workspace

ROOT = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--compiler', default=os.environ.get('CXX', 'g++'))
parser.add_argument('--source', type=Path, help='Already patched TigerVNC source')
parser.add_argument('--work-dir', type=Path, help='New retained test directory within the build tree')
args = parser.parse_args()
with caption_workspace(args.work_dir) as directory:
    source = args.source or directory / 'source'
    if not args.source:
        import sys
        subprocess.run([sys.executable, str(ROOT/'tools/Prepare-PlcEngine.py'), '--output', str(source)], check=True)
    viewer = source/'vncviewer'
    desktop = (viewer/'DesktopWindow.cxx').read_text(encoding='utf-8')
    header = (viewer/'DesktopWindow.h').read_text(encoding='utf-8')
    loop = (viewer/'vncviewer.cxx').read_text(encoding='utf-8')
    assert 'const std::string plcTargetName;' in header
    assert 'plcTargetName(targetName)' in desktop
    assert 'new DesktopWindow(800, 600, nullptr, vncserver ? vncserver : "")' in loop
    start = desktop.index('void DesktopWindow::updateCaption()')
    end = desktop.index('// Copy the areas of the framebuffer', start)
    method = desktop[start:end]
    # No declaration of the old, out-of-scope global is provided: V0.14 would fail.
    harness = r'''
#include <string>
#include <cstring>
#include <cstdio>
#include <cassert>
#define _(x) x
namespace core { std::string format(const char* fmt, const char* name) {
  char buf[512]; std::snprintf(buf,sizeof(buf),fmt,name); return buf;
}}
struct ProfileName { std::string value; std::string getValueStr() const { return value; } } plcProfileName;
bool plcPersistentWindow = true;
struct Connection { struct Server { std::string name() const { return "Remote HMI"; } } server; };
struct DesktopWindow {
  bool keyboardGrabbed = false;
  Connection* cc = nullptr;
  const std::string plcTargetName;
  std::string caption;
  explicit DesktopWindow(const std::string& name): plcTargetName(name) {}
  void copy_label(const char* value) { caption = value; }
  void updateCaption();
};
'''+ method + r'''
int main() {
  Connection connection;
  DesktopWindow window("192.168.1.100::5900");
  window.updateCaption(); assert(window.caption == "192.168.1.100::5900 - Z-Passage");
  DesktopWindow unnamed("");
  unnamed.updateCaption(); assert(unnamed.caption == "Z-Passage");
  plcProfileName.value = "ProCNC";
  window.updateCaption(); assert(window.caption == "ProCNC - Z-Passage");
  window.cc = &connection;
  window.updateCaption(); assert(window.caption == "ProCNC - Z-Passage");
  window.cc = nullptr;
  window.updateCaption(); assert(window.caption == "ProCNC - Z-Passage");
  plcProfileName.value.clear(); window.cc = &connection;
  window.updateCaption(); assert(window.caption == "Remote HMI - Z-Passage");
  plcPersistentWindow = false;
  window.updateCaption(); assert(window.caption == "Remote HMI - TigerVNC");
  window.keyboardGrabbed = true;
  window.updateCaption(); assert(window.caption == "Remote HMI - TigerVNC (keyboard grabbed)");
  std::puts("8 caption cases PASS (isolated C++ method; not FLTK GUI)");
}
'''
    cpp = directory/'caption.cxx'; cpp.write_text(harness, encoding='utf-8')
    exe = directory/('caption.exe' if os.name == 'nt' else 'caption')
    compiler = shutil.which(args.compiler) or args.compiler
    subprocess.run([compiler, '-std=c++11', '-UNDEBUG', str(cpp), '-o', str(exe)], check=True)
    subprocess.run([str(exe)], check=True)
