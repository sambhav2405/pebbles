"""Packs dist/Pebbles for other people and refuses if private data is inside. Private words come from the command line, so none are stored here."""
import sys, zipfile
from pathlib import Path
src = Path('dist/Pebbles'); out = Path('dist/Pebbles-portable.zip'); words = [w.lower() for w in sys.argv[1:]]; bad = []
files = [f for f in src.rglob('*') if f.is_file()]
for f in files:
    if f.suffix.lower() in ('.db', '.dat', '.log', '.jsonl') or f.name in ('me.md', 'settings.json', 'projects.json'): bad.append(f.name)
    b = f.read_bytes().lower(); bad += [f'{w} in {f.name}' for w in words if w.encode() in b or w.encode('utf-16le') in b]
if bad: sys.exit('NOT PACKED: ' + ', '.join(bad))
with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED, compresslevel=5) as z:
    for f in files: z.write(f, f.relative_to('dist'))
print(len(files), 'files,', out.stat().st_size // 1_000_000, 'MB, no private data found')
