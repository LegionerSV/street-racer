import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


INSCRIPTIONS = (
    (
        "ПОБѢДОНОСНЫМЪ РОССIЙСКИМЪ ВОЙСКАМЪ",
        "ВЪ ПАМЯТЬ ПОДВИГОВЪ ВЪ ПЕРСIИ, ТУРЦIИ И ПРИ УСМИРЕНIИ ПОЛЬШИ",
        "ВЪ 1826, 1827, 1828, 1829, 1830 И 1831 ГОДАХЪ",
        "1838",
    ),
    (
        "VICTRICIBUS COPIIS RUTHENICIS",
        "IN MEMORIAM RERUM PERSIS ET TURCIS DEBELLANDIS AC POLONIS PACANDIS GESTARUM",
        "ANNIS MDCCCXXVI – XXVII – XXVIII – XXIX – XXX – XXXI",
        "1838",
    ),
)

NARVA_INSCRIPTIONS = (
    (
        "ПОБѢДОНОСНОЙ РОССІЙСКОЙ",
        "ИМПЕРАТОРСКОЙ ГВАРДІИ",
        "ПРИЗНАТЕЛЬНОЕ ОТЕЧЕСТВО",
        "ВЪ 17 Д. АВГУСТА 1834",
    ),
    (
        "VICTRICIBUS ROSSICIS",
        "LEGION. IMP. CORP. CUSTOD.",
        "GRATA PATRIA",
        "D. XVII M. AUG. AN. MDCCCXXXIV",
    ),
)


def build(font_path, destination, inscriptions=INSCRIPTIONS, width=2048):
    height = 384
    mask = Image.new("L", (width, height))
    draw = ImageDraw.Draw(mask)
    for face, lines in enumerate(inscriptions):
        font_size = 39 if width == 2048 else 36
        font = ImageFont.truetype(font_path, font_size)
        while max(draw.textlength(line, font=font) for line in lines) > width - 95:
            font_size -= 1
            font = ImageFont.truetype(font_path, font_size)
        for line, y in zip(lines, (47, 79, 111, 148)):
            draw.text((width / 2, face * height / 2 + y), line, font=font, anchor="mm", fill=255)
    image = Image.new("RGBA", mask.size, (255, 255, 255, 0))
    image.putalpha(mask)
    image.save(destination, optimize=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("font", type=Path)
    parser.add_argument("--out", type=Path)
    parser.add_argument("--narva", action="store_true")
    args = parser.parse_args()
    gate = "narva" if args.narva else "moscow"
    destination = args.out or Path(f"native/nevsky/assets/landmarks/{gate}-gate-lettering.png")
    build(args.font, destination, NARVA_INSCRIPTIONS if args.narva else INSCRIPTIONS, 768 if args.narva else 2048)
