"""Writes VerticalForms.ttf, the face CompositeFontWithoutProgramTests draws vertical writing in.

Four glyphs and a GSUB 'vert' feature: U+3001 is a square low on the left and its vertical form
the same square high on the right, where a vertical font puts an ideographic comma; U+30FC is a
bar across and its vertical form a bar down. Run with fontTools 4.x from this directory:

    python generate-vertical-forms.py
"""
from fontTools.feaLib.builder import addOpenTypeFeaturesFromString
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen


def box(left, bottom, right, top):
    pen = TTGlyphPen(None)
    pen.moveTo((left, bottom))
    pen.lineTo((left, top))
    pen.lineTo((right, top))
    pen.lineTo((right, bottom))
    pen.closePath()
    return pen.glyph()


order = [".notdef", "comma", "comma.vert", "bar", "bar.vert"]
builder = FontBuilder(1000, isTTF=True)
builder.setupGlyphOrder(order)
builder.setupCharacterMap({0x3001: "comma", 0x30FC: "bar"})
builder.setupGlyf({
    ".notdef": box(100, 0, 900, 800),
    "comma": box(100, 0, 300, 200),
    "comma.vert": box(700, 600, 900, 800),
    "bar": box(100, 350, 900, 450),
    "bar.vert": box(450, -100, 550, 700),
})
builder.setupHorizontalMetrics({name: (1000, 100) for name in order})
builder.setupHorizontalHeader(ascent=880, descent=-120)
builder.setupNameTable({"familyName": "Vertical Forms Test", "styleName": "Regular"})
builder.setupOS2(sTypoAscender=880, sTypoDescender=-120, usWinAscent=880, usWinDescent=120)
builder.setupPost()
addOpenTypeFeaturesFromString(builder.font, """
languagesystem DFLT dflt;
languagesystem hani dflt;
languagesystem kana dflt;
feature vert { sub comma by comma.vert; sub bar by bar.vert; } vert;
""")
builder.save("VerticalForms.ttf")
