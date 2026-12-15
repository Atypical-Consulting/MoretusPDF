"""Builds Roboto-Collection.ttc (test asset): Roboto Regular and Bold 2.138, subset to
Basic Latin + Latin-1, with all layout features kept, joined in one TrueType collection.
Run: python -I make_collection.py <Fonts directory>   (needs fontTools, MIT)."""
import os, sys
from fontTools import subset
from fontTools.ttLib import TTFont, TTCollection

folder = sys.argv[1]
faces = []
for name in ("Roboto-Regular.ttf", "Roboto-Bold.ttf"):
    font = TTFont(os.path.join(folder, name))
    options = subset.Options()
    options.layout_features = ["*"]
    options.name_IDs = ["*"]
    options.notdef_outline = True
    subsetter = subset.Subsetter(options)
    subsetter.populate(unicodes=list(range(0x20, 0x7F)) + list(range(0xA0, 0x100)))
    subsetter.subset(font)
    faces.append(font)
collection = TTCollection()
collection.fonts = faces
collection.save(os.path.join(folder, "Roboto-Collection.ttc"))
