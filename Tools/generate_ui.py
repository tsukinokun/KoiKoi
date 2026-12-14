"""
和風UI（朱・金・黒漆）の画像を作るスクリプト。Pillow が必要。
作り直すときは、リポジトリのルートで実行する:

    python Tools/generate_ui.py

出力先: Assets/Graphics/Sprites/UI/Wafu/*.png
9スライスの枠幅は Assets/Editor/WafuThemeApplier.cs の SpriteBorders と合わせてある。
"""

import math
import os
import random

from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT_DIR = os.path.join(ROOT, "Assets", "Graphics", "Sprites", "UI", "Wafu")

SS = 4  # なめらかにするため4倍で描いて縮める

SUMI = (43, 33, 24)
WASHI = (244, 235, 214)
SHU = (192, 57, 43)
SHU_DARK = (138, 32, 24)
SHU_LIGHT = (222, 92, 64)
KIN = (217, 180, 90)
KIN_LIGHT = (246, 222, 150)
KIN_DARK = (150, 112, 40)
KURO = (22, 17, 14)
KURO_LIGHT = (48, 36, 28)

random.seed(20261214)


def lerp(a, b, t):
    return tuple(int(round(a[i] + (b[i] - a[i]) * t)) for i in range(3))


def vertical_gradient(size, top, bottom):
    w, h = size
    img = Image.new("RGB", size)
    px = img.load()
    for y in range(h):
        c = lerp(top, bottom, y / max(1, h - 1))
        for x in range(w):
            px[x, y] = c
    return img


def rounded_mask(size, radius):
    mask = Image.new("L", size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, size[0] - 1, size[1] - 1], radius=radius, fill=255)
    return mask


def finish(img, size):
    return img.resize(size, Image.LANCZOS)


def save(img, name):
    os.makedirs(OUT_DIR, exist_ok=True)
    path = os.path.join(OUT_DIR, name)
    img.save(path)
    print(f"  {os.path.relpath(path, ROOT)}  {img.size[0]}x{img.size[1]}")


def button_shu():
    """朱漆のボタン：上が明るく下が濃いグラデ、金の縁、上部に艶"""
    w, h = 160, 80
    W, H = w * SS, h * SS
    r = 14 * SS

    body = vertical_gradient((W, H), SHU_LIGHT, SHU_DARK).convert("RGBA")

    # 上半分の艶
    gloss = Image.new("L", (W, H), 0)
    ImageDraw.Draw(gloss).rounded_rectangle([6 * SS, 5 * SS, W - 6 * SS, H * 0.45], radius=r, fill=55)
    gloss = gloss.filter(ImageFilter.GaussianBlur(4 * SS))
    body = Image.composite(Image.new("RGBA", (W, H), (255, 240, 220, 255)), body, gloss)

    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    img.paste(body, (0, 0), rounded_mask((W, H), r))

    d = ImageDraw.Draw(img)
    # 金の外枠と内側の細線
    d.rounded_rectangle([1 * SS, 1 * SS, W - 1 * SS, H - 1 * SS], radius=r, outline=KIN, width=3 * SS)
    d.rounded_rectangle([6 * SS, 6 * SS, W - 6 * SS, H - 6 * SS], radius=r - 5 * SS, outline=KIN_DARK, width=1 * SS)
    return finish(img, (w, h))


def corner_ornament(d, cx, cy, sx, sy, size, color, width):
    """四隅の鉤（かぎ）形の飾り。sx, sy は内側へ向かう向き（+1 / -1）"""
    s = size
    d.line([(cx, cy + sy * s), (cx, cy), (cx + sx * s, cy)], fill=color, width=width)
    d.line([(cx + sx * s * 0.45, cy + sy * s * 0.45), (cx + sx * s * 0.45, cy + sy * s * 0.2)], fill=color, width=width)
    d.line([(cx + sx * s * 0.2, cy + sy * s * 0.45), (cx + sx * s * 0.45, cy + sy * s * 0.45)], fill=color, width=width)


def panel_kuro():
    """黒漆の板：ほんのりグラデ、金の二重線の縁、四隅の飾り"""
    w = h = 160
    W, H = w * SS, h * SS
    r = 10 * SS

    body = vertical_gradient((W, H), KURO_LIGHT, KURO).convert("RGBA")
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    img.paste(body, (0, 0), rounded_mask((W, H), r))

    d = ImageDraw.Draw(img)
    d.rounded_rectangle([2 * SS, 2 * SS, W - 2 * SS, H - 2 * SS], radius=r, outline=KIN, width=3 * SS)
    m = 11 * SS
    d.rectangle([m, m, W - m, H - m], outline=KIN_DARK, width=1 * SS)

    o = 16 * SS
    size = 22 * SS
    for cx, cy, sx, sy in [(o, o, 1, 1), (W - o, o, -1, 1), (o, H - o, 1, -1), (W - o, H - o, -1, -1)]:
        corner_ornament(d, cx, cy, sx, sy, size, KIN_LIGHT, 2 * SS)
    return finish(img, (w, h))


def panel_washi():
    """和紙：生成り色に繊維のムラと漉きムラ、細い朱の縁"""
    w = h = 256
    img = Image.new("RGB", (w, h), WASHI)
    px = img.load()

    # 漉きムラ（ぼかしたノイズ）
    blot = Image.new("L", (w // 8, h // 8))
    bp = blot.load()
    for y in range(h // 8):
        for x in range(w // 8):
            bp[x, y] = random.randint(0, 255)
    blot = blot.resize((w, h), Image.BICUBIC).filter(ImageFilter.GaussianBlur(6))
    blp = blot.load()
    for y in range(h):
        for x in range(w):
            k = (blp[x, y] - 128) / 128 * 7 + random.uniform(-3, 3)
            c = px[x, y]
            px[x, y] = (int(c[0] + k), int(c[1] + k), int(c[2] + k * 1.2))

    # 繊維
    d = ImageDraw.Draw(img)
    for _ in range(160):
        x, y = random.uniform(0, w), random.uniform(0, h)
        ang = random.uniform(0, math.pi)
        ln = random.uniform(6, 22)
        pts = []
        for i in range(6):
            t = i / 5
            pts.append((x + math.cos(ang) * ln * t + random.uniform(-1, 1),
                        y + math.sin(ang) * ln * t + random.uniform(-1, 1)))
        shade = random.randint(205, 228)
        d.line(pts, fill=(shade, shade - 8, shade - 24), width=1)

    img = img.convert("RGBA")
    d = ImageDraw.Draw(img)
    d.rectangle([1, 1, w - 2, h - 2], outline=SHU, width=2)
    d.rectangle([6, 6, w - 7, h - 7], outline=SHU_DARK + (120,), width=1)
    return img


def band_kuro():
    """黒の帯：上下に金の線、中はうっすら青海波（タイル状に並べて使う）"""
    w, h = 128, 64
    W, H = w * SS, h * SS
    img = Image.new("RGBA", (W, H), KURO + (255,))
    d = ImageDraw.Draw(img)

    # 青海波：横の周期は W を割り切る（タイルの継ぎ目を出さない）
    pattern = KURO_LIGHT + (255,)
    rr = 16 * SS
    step_x = rr * 2
    rows = [(H * 0.5, 0), (H * 0.5 + rr * 0.5, rr)]
    for base_y, shift in rows:
        for i in range(-1, W // step_x + 2):
            cx = i * step_x + shift
            for k in range(3, 0, -1):
                rad = rr * k / 3
                d.arc([cx - rad, base_y - rad, cx + rad, base_y + rad], 180, 360, fill=pattern, width=SS)

    # 上下の金の線
    d.rectangle([0, 0, W, 3 * SS], fill=KIN)
    d.rectangle([0, 6 * SS, W, 7 * SS], fill=KIN_DARK)
    d.rectangle([0, H - 3 * SS, W, H], fill=KIN)
    d.rectangle([0, H - 7 * SS, W, H - 6 * SS], fill=KIN_DARK)
    return finish(img, (w, h))


def scroll_track():
    """スクロールバーの溝：細い黒漆に金の細線（縦に伸ばして使う）"""
    w, h = 24, 64
    W, H = w * SS, h * SS
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.rounded_rectangle([0, 0, W - 1, H - 1], radius=10 * SS, fill=KURO + (230,), outline=KIN_DARK, width=SS)
    d.line([(W / 2, 8 * SS), (W / 2, H - 8 * SS)], fill=KIN_DARK, width=SS)
    return finish(img, (w, h))


def scroll_handle():
    """スクロールバーのつまみ：朱漆＋金の縁"""
    w, h = 24, 64
    W, H = w * SS, h * SS
    body = Image.new("RGBA", (W, H))
    grad = vertical_gradient((W, H), SHU_LIGHT, SHU_DARK).convert("RGBA")
    body.paste(grad, (0, 0))
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    img.paste(body, (0, 0), rounded_mask((W, H), 10 * SS))
    ImageDraw.Draw(img).rounded_rectangle([1 * SS, 1 * SS, W - 1 * SS, H - 1 * SS], radius=10 * SS, outline=KIN, width=2 * SS)
    return finish(img, (w, h))


def row_kuro():
    """役一覧の行：少し明るい黒漆の帯、下に金の細線"""
    w, h = 64, 48
    img = Image.new("RGBA", (w, h), KURO_LIGHT + (200,))
    d = ImageDraw.Draw(img)
    d.line([(0, h - 2), (w, h - 2)], fill=KIN_DARK + (255,), width=1)
    d.line([(0, 0), (w, 0)], fill=(70, 55, 42, 255), width=1)
    return img


# ---------------------------------------------------------------- 上がりの演出（Resources/UI/Victory）

def ray_burst():
    """後光：朱と金の放射線。外側ほど透明"""
    n = 512
    N = n * 2
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    c = N / 2
    rays = 24
    for i in range(rays):
        a0 = (i / rays) * 2 * math.pi
        a1 = ((i + 0.5) / rays) * 2 * math.pi
        color = (SHU if i % 2 == 0 else KIN) + (255,)
        r = N * 0.75
        d.polygon([(c, c), (c + math.cos(a0) * r, c + math.sin(a0) * r), (c + math.cos(a1) * r, c + math.sin(a1) * r)], fill=color)
    # 中心から外へ透明にしていく
    fade = Image.new("L", (N, N), 0)
    fp = fade.load()
    for y in range(N):
        for x in range(N):
            dist = math.hypot(x - c, y - c) / (N / 2)
            fp[x, y] = int(255 * max(0.0, min(1.0, 1.0 - dist)) ** 0.55)
    img.putalpha(Image.composite(fade, Image.new("L", (N, N), 0), img.getchannel("A")))
    return img.resize((n, n), Image.LANCZOS)


def medallion_ring():
    """顔のまわりの金の二重円"""
    n = 512
    N = n * SS
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    m = 4 * SS
    d.ellipse([m, m, N - m, N - m], outline=KIN, width=16 * SS)
    m2 = 24 * SS
    d.ellipse([m2, m2, N - m2, N - m2], outline=KIN_DARK, width=4 * SS)
    m3 = 2 * SS
    d.ellipse([m3, m3, N - m3, N - m3], outline=KIN_LIGHT, width=3 * SS)
    return finish(img, (n, n))


def circle_mask():
    n = 256
    N = n * SS
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    ImageDraw.Draw(img).ellipse([0, 0, N - 1, N - 1], fill=(255, 255, 255, 255))
    return finish(img, (n, n))


def speech_bubble():
    """吹き出し：和紙色の角丸＋墨の縁、左下にしっぽ"""
    w, h = 360, 180
    W, H = w * SS, h * SS
    img = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    body = [10 * SS, 10 * SS, W - 10 * SS, H - 44 * SS]
    tail = [(60 * SS, H - 50 * SS), (110 * SS, H - 50 * SS), (34 * SS, H - 6 * SS)]
    # 縁（墨）を少し大きく描いてから中身（和紙）を重ねる
    d.rounded_rectangle([b + (-6 * SS if i < 2 else 6 * SS) for i, b in enumerate(body)], radius=46 * SS, fill=SUMI)
    d.polygon([(tail[0][0] - 8 * SS, tail[0][1]), (tail[1][0] + 8 * SS, tail[1][1]), (tail[2][0] - 6 * SS, tail[2][1] + 4 * SS)], fill=SUMI)
    d.rounded_rectangle(body, radius=40 * SS, fill=WASHI)
    d.polygon(tail, fill=WASHI)
    return finish(img, (w, h))


def confetti():
    """金の紙吹雪（ひし形）"""
    n = 32
    N = n * SS
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    d.polygon([(N / 2, 0), (N, N / 2), (N / 2, N), (0, N / 2)], fill=KIN + (255,))
    d.polygon([(N / 2, N * 0.15), (N * 0.85, N / 2), (N / 2, N / 2)], fill=KIN_LIGHT + (255,))
    return finish(img, (n, n))


def sakura():
    """桜の花びら（先が割れたしずく形）"""
    n = 48
    N = n * SS
    img = Image.new("RGBA", (N, N), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    pink = (246, 178, 196, 255)
    # 形は楕円＋先端の切れ込みで表す
    d.ellipse([N * 0.2, N * 0.08, N * 0.8, N * 0.95], fill=pink)
    d.polygon([(N * 0.42, N * 0.06), (N * 0.5, N * 0.2), (N * 0.58, N * 0.06)], fill=(0, 0, 0, 0))
    d.ellipse([N * 0.38, N * 0.55, N * 0.62, N * 0.85], fill=(252, 214, 224, 255))
    return finish(img, (n, n))


def main():
    print("UI:")
    save(button_shu(), "ButtonShu.png")
    save(panel_kuro(), "PanelKuro.png")
    save(panel_washi(), "PanelWashi.png")
    save(band_kuro(), "BandKuro.png")
    save(scroll_track(), "ScrollTrack.png")
    save(scroll_handle(), "ScrollHandle.png")
    save(row_kuro(), "RowKuro.png")

    print("Victory:")
    global OUT_DIR
    OUT_DIR = os.path.join(ROOT, "Assets", "Resources", "UI", "Victory")
    save(ray_burst(), "RayBurst.png")
    save(medallion_ring(), "MedallionRing.png")
    save(circle_mask(), "CircleMask.png")
    save(speech_bubble(), "SpeechBubble.png")
    save(confetti(), "Confetti.png")
    save(sakura(), "Sakura.png")


if __name__ == "__main__":
    main()
