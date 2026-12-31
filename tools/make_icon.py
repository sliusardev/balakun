"""Піктограма: літера «Б», що говорить. Вона ж хмаринка розмови зі звуком усередині."""
import sys

from PIL import Image, ImageDraw

COLOR = "#5B3FD6"
K = 8  # малюємо з запасом і зменшуємо, щоб краї були рівні


def draw(size):
    im = Image.new("RGBA", (200 * K, 200 * K))
    d = ImageDraw.Draw(im)
    box = lambda *b: [v * K for v in b]
    d.rounded_rectangle(box(0, 0, 200, 200), 46 * K, fill=COLOR)
    d.rectangle(box(56, 40, 140, 62), fill="#FFFFFF")
    d.ellipse(box(129, 40, 151, 62), fill="#FFFFFF")
    d.rectangle(box(56, 40, 78, 160), fill="#FFFFFF")
    d.rectangle(box(56, 82, 112, 160), fill="#FFFFFF")
    d.ellipse(box(73, 82, 151, 160), fill="#FFFFFF")
    d.polygon([(x * K, y * K) for x, y in ((56, 150), (56, 180), (84, 160))], fill="#FFFFFF")
    for x, a, b in ((84, 114, 128), (102, 104, 138), (120, 112, 130)):
        d.rounded_rectangle(box(x - 5, a - 5, x + 5, b + 5), 5 * K, fill=COLOR)
    return im.resize((size, size), Image.LANCZOS)


sizes = (256, 128, 96, 64, 48, 40, 32, 24, 20, 16)
images = [draw(n) for n in sizes]
images[0].save(sys.argv[1], sizes=[(n, n) for n in sizes], append_images=images[1:])
