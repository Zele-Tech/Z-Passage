#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-2.0-or-later
"""Check fork licence metadata against bundled upstream; not a legal clearance."""
from pathlib import Path
from zipfile import ZipFile
import re
ROOT = Path(__file__).resolve().parents[1]

def verify(root):
    engine = root / 'engine-source'
    with ZipFile(root/'upstream/tigervnc-1.16.2.zip') as z:
        upstream = {n.split('/',1)[1]: z.read(n) for n in z.namelist() if '/' in n and not n.endswith('/')}
    files = {p.relative_to(engine).as_posix(): p.read_bytes() for p in engine.rglob('*') if p.is_file()}
    if files['LICENCE.TXT'] != upstream['LICENCE.TXT'] or (root/'LICENSE').read_bytes() != upstream['LICENCE.TXT']:
        raise ValueError('GPL text changed or missing')
    for f in ('COPYRIGHT.md','README.md','LICENSE-MIT.txt','installer/THIRD_PARTY.txt','engine-source/FORK_CHANGES.md'):
        if not (root/f).is_file(): raise ValueError(f'Missing {f}')
    import hashlib
    if hashlib.sha256((root/'LICENSE-MIT.txt').read_bytes().replace(b'\r\n', b'\n')).hexdigest() != 'd6661f717ae1c3b0a05de9e32a1436a46f38f07541670083bd2ab568977615fc':
        raise ValueError('Manager MIT license missing or changed')
    if upstream.keys() - files.keys(): raise ValueError('Missing upstream files')
    changed = [k for k in upstream if files[k] != upstream[k]]
    for k in changed:
        if not re.search(rb'Modified for Z-Passage by Zele-Tech; this notice added \d{4}-\d{2}-\d{2}',files[k]):
            raise ValueError(f'Missing dated fork notice: {k}')
        for line in upstream[k].splitlines():
            if re.match(rb'\s*(/\*|\*|//|#)?\s*Copyright\b', line, re.I) and line not in files[k].splitlines():
                raise ValueError(f'Upstream author notice changed: {k}')
    added = sorted(files.keys() - upstream.keys())
    for k in added:
        if k.endswith(('.cxx','.h')) and b'SPDX-License-Identifier: GPL-2.0-or-later' not in files[k]:
            raise ValueError(f'Missing licence for fork source: {k}')
        if f'`{k}`' not in (engine/'FORK_CHANGES.md').read_text(encoding="utf-8") and k != 'FORK_CHANGES.md':
            raise ValueError(f'Unrecorded fork file: {k}')
    for f in (root/'manager').rglob('*.cs'):
        if not {'obj','bin'}.intersection(f.relative_to(root).parts) and b'SPDX-License-Identifier: MIT OR GPL-2.0-or-later' not in f.read_bytes()[:256]:
            raise ValueError(f'Missing manager source licence: {f.name}')
    return len(changed),len(added)

if __name__=='__main__':
    changed,added=verify(ROOT)
    print(f'Fork licence metadata: PASS ({changed} modified, {added} new files); dependency obligations not certified')
