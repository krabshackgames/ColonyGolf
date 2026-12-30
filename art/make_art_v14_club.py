"""v1.4 art: a single golf club (iron) held in hand during a defensive swing.
Drawn from scratch with Pillow in the same painted style and palette as the
golf club set (make_art_v06.py). The club points east (head to the right),
the way RimWorld weapon textures are oriented for DrawEquipmentAiming.
Run: python3 art/make_art_v14_club.py
"""
import os
import sys

from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from make_art import TEX, OUTLINE, canvas, s  # noqa: E402
from make_art_v05 import finish_clean  # noqa: E402

STEEL = (186, 190, 196, 255)
STEEL_DARK = (120, 124, 130, 255)
STEEL_LIGHT = (226, 229, 233, 255)
GRIP = (52, 46, 42, 255)
GRIP_LIGHT = (92, 82, 74, 255)
GRIP_BAND = (150, 60, 48, 255)

OUT = os.path.join(TEX, "Things/Item/ColonyGolf/GolfClubHeld.png")


def draw_club():
    """Iron, 128 texels, grip at the left, head at the right."""
    img = canvas(128)
    d = ImageDraw.Draw(img)
    cy = 64

    # Shaft: thin steel tube from the grip to the hosel.
    d.line(s((34, cy, 98, cy)), fill=OUTLINE, width=int(s(8)))
    d.line(s((34, cy, 98, cy)), fill=STEEL_DARK, width=int(s(4.5)))
    d.line(s((36, cy - 1, 96, cy - 1)), fill=STEEL, width=int(s(1.6)))

    # Grip: dark rubber with a lighter top edge and a small red band.
    d.rounded_rectangle(s((8, cy - 7, 42, cy + 7)), radius=s(5), fill=OUTLINE)
    d.rounded_rectangle(s((11, cy - 4.5, 39, cy + 4.5)), radius=s(3.5), fill=GRIP)
    d.rounded_rectangle(s((13, cy - 3.5, 37, cy - 1.5)), radius=s(1), fill=GRIP_LIGHT)
    d.rectangle(s((35, cy - 4.5, 38, cy + 4.5)), fill=GRIP_BAND)

    # Hosel: short neck joining shaft and head.
    d.polygon([tuple(s(p)) for p in ((94, cy - 4), (104, cy - 4), (110, cy + 16), (101, cy + 18))], fill=OUTLINE)
    d.polygon([tuple(s(p)) for p in ((96, cy - 2), (102, cy - 2), (107, cy + 15), (103, cy + 16))], fill=STEEL_DARK)

    # Iron head: blade angled down and back, toe at the bottom right.
    outline = ((96, cy - 3), (112, cy - 1), (121, cy + 8), (122, cy + 24), (113, cy + 31), (99, cy + 27), (95, cy + 14))
    blade = ((99, cy + 0), (111, cy + 2), (118, cy + 9), (119, cy + 22), (112, cy + 28), (101, cy + 25), (98, cy + 14))
    d.polygon([tuple(s(p)) for p in outline], fill=OUTLINE)
    d.polygon([tuple(s(p)) for p in blade], fill=STEEL)
    # Face shading and grooves.
    d.polygon([tuple(s(p)) for p in ((101, cy + 17), (118, cy + 20), (112, cy + 28), (101, cy + 25))], fill=STEEL_DARK)
    for gy in (7, 11, 15):
        d.line(s((102, cy + gy, 115, cy + gy + 2)), fill=STEEL_DARK, width=int(s(1)))
    d.line(s((101, cy + 2, 110, cy + 3)), fill=STEEL_LIGHT, width=int(s(1.5)))
    return img


def make_club():
    finish_clean(draw_club(), 128, OUT)


if __name__ == "__main__":
    make_club()
