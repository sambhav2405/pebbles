"""Makes icons.ttf: the few symbols of the window from Microsoft's Fluent UI System Icons (MIT licence), at the code points the Windows window uses.
    python cross/icons.py FluentSystemIcons-Regular.ttf FluentSystemIcons-Regular.json      (needs fonttools; files from github.com/microsoft/fluentui-system-icons/fonts)"""
import json, pathlib, sys
from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.ttLib.tables._c_m_a_p import CmapSubtable
MAP = {0xE711: "dismiss", 0xE721: "search", 0xE8B7: "folder", 0xE716: "people", 0xE72E: "lock_closed", 0xE91F: "circle", 0xE70D: "chevron_down", 0xE72B: "arrow_left", 0xE71F: "zoom_out",
       0xE8A3: "zoom_in", 0xE9A6: "full_screen_maximize", 0xE7A7: "arrow_undo", 0xE8F2: "chat_multiple", 0xE909: "globe", 0xE77B: "person", 0xE713: "settings", 0xE82D: "book_open", 0xE946: "info", 0xE74D: "delete", 0xE8A5: "document", 0xE943: "code"}
font, names = TTFont(sys.argv[1]), json.load(open(sys.argv[2])); cmap = font.getBestCmap()
new = {to: cmap[names[f"ic_fluent_{n}_20_regular"]] for to, n in MAP.items()}
s = subset.Subsetter(subset.Options(glyph_names=False, notdef_outline=True, layout_features=[], name_IDs=["*"])); s.populate(glyphs=list(new.values())); s.subset(font)
t = CmapSubtable.newSubtable(4); t.platformID, t.platEncID, t.language, t.cmap = 3, 1, 0, new; font["cmap"].tables = [t]
for r in font["name"].names:
    if r.nameID in (1, 4, 16): r.string = "Pebbles Icons"
    if r.nameID == 6: r.string = "PebblesIcons"
out = pathlib.Path(__file__).with_name("icons.ttf"); font.save(out); print(out.stat().st_size, "bytes,", len(new), "symbols")
