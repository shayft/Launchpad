"""Makes clicks.ps1's test profile: the real layout's items on pages of 48, with two test folders and
the test shortcuts, and the preferences with a shortcut of their own, so the daily Launchpad's keys
are left alone.

    python clicklayout.py <layout.json> <new layout> <preferences.json> <new preferences> <alone> <in folder> <in folder, last>

Pages of 48 items; then at most 46 with the folders Smallfold (3 items) and Bigfold (82, so three
pages of 40, 40 and 2); then one page with the first test shortcut alone. In Bigfold the second
shortcut is the first item of page 2 and the third is the last item of page 3.
"""
import json
import sys

layout_src, layout_dst, prefs_src, prefs_dst, alone, inside, last = sys.argv[1:8]
with open(layout_src, encoding="utf-8-sig") as f:
    layout = json.load(f)
items = []
for page in layout["pages"]:
    for i in page:
        items += layout["folders"][i]["items"] if i.startswith("folder:") else [i]
small, big, rest = items[:3], items[3:83], items[83:]
layout["folders"] = {
    "folder:1": {"name": "Smallfold", "items": small},
    "folder:2": {"name": "Bigfold", "items": big[:40] + [inside] + big[40:] + [last]},
}
pages = []
while len(rest) > 46:
    pages.append(rest[:48])
    rest = rest[48:]
# Bigfold's panel covers most of the screen, its own place included.
page = rest[:]
page.insert(min(19, len(page)), "folder:2")
page.insert(min(7, len(page)), "folder:1")
pages += [page, [alone]]
layout["pages"] = pages
layout["grid"] = "dense"
with open(layout_dst, "w", encoding="utf-8") as f:
    json.dump(layout, f, ensure_ascii=False, indent=2)
with open(prefs_src, encoding="utf-8-sig") as f:
    prefs = json.load(f)
prefs["Shortcuts"] = {"Open": "Ctrl+Alt+Shift+F11"}
prefs["Language"] = "en"
with open(prefs_dst, "w", encoding="utf-8") as f:
    json.dump(prefs, f, ensure_ascii=False, indent=2)
print("pages:", [len(p) for p in pages], "Bigfold:", len(layout["folders"]["folder:2"]["items"]))
