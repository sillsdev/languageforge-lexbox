# Noto Sans

The viewer's UI font, bundled whole. Google Fonts serves Noto Sans in `unicode-range` slices that leave out most
combining marks (e.g. U+032F in the IPA `ɐ̯`), so those showed as boxes wherever the device had no fallback font.

- Source: `NotoSans/googlefonts/variable-ttf/` in `NotoSans-v2.015.zip` from
  https://github.com/notofonts/latin-greek-cyrillic/releases/tag/NotoSans-v2.015 (the build Google Fonts serves:
  Latin, Greek, Cyrillic, IPA, combining marks and Devanagari).
- License: SIL Open Font License 1.1, see `OFL.txt` (from the same zip).
- Changes: width axis pinned to 100 and weight limited to 400–700 (the weights the viewer uses), saved as WOFF2. Made
  with fontTools 4.69 (`pip install fonttools brotli`), run next to the two `.ttf` files:

```python
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

for src, dst in [
    ('NotoSans[wdth,wght].ttf', 'NotoSans-Variable.woff2'),
    ('NotoSans-Italic[wdth,wght].ttf', 'NotoSans-Italic-Variable.woff2'),
]:
    font = instancer.instantiateVariableFont(TTFont(src, recalcTimestamp=False), {'wdth': 100, 'wght': (400, 400, 700)})
    font.flavor = 'woff2'
    font.save(dst)
```
