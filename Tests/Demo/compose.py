# Two Screens Side By Side, Ten Frames A Second: The Sharing PC Left, The Helping PC Right
# Usage: python compose.py <record folder> <bar folder> <output.webp> <icon>
import bisect
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont

record, demo, output = sys.argv[1], sys.argv[2], sys.argv[3]
events = json.load(open(os.path.join(record, "events.json"), encoding="utf-8"))
left = [json.loads(line) for line in open(os.path.join(record, "left", "frames.jsonl"), encoding="utf-8")]
right = [json.loads(line) for line in open(os.path.join(record, "right.jsonl"), encoding="utf-8") if line.strip()]
live = Image.open(os.path.join(demo, "live.png")).convert("RGB")
place = json.load(open(os.path.join(demo, "bar.json"), encoding="utf-8"))
bar = live.crop((place["left"], place["top"], place["right"], place["bottom"]))
# The Taskbar Shows Whoever's Own Apps, So The Clean Stage Covers Its Strip (Inside The Red Frame, Stretched)
TASKBAR = 1015
strip = live.crop((4, TASKBAR, 1916, 1076)).resize((1920, 1080 - TASKBAR))
fonts = "C:/Windows/Fonts/"
label_font = ImageFont.truetype(fonts + "seguisb.ttf", 17)
title_font = ImageFont.truetype(fonts + "segoeui.ttf", 18)

SCREEN = (1920, 1080)
SHOWN = (768, 432)
WIDTH, TOP, GAP = 1600, 64, 16
HEIGHT = TOP + SHOWN[1] + 24
RED = (246, 78, 98)
BLUE = (177, 209, 254)
WINDOW = (360, 150, 1200, 780)
CAPTION = 40


def cursor(draw, x, y):
    # The Windows Arrow At 125%, White With A Dark Edge
    points = [(0, 0), (0, 26), (6, 20), (11, 31), (15, 29), (10, 19), (19, 19)]
    draw.polygon([(x + px, y + py) for px, py in points], fill=(255, 255, 255), outline=(0, 0, 0), width=2)


def wallpaper():
    # The Helping PC Gets A Calm Wallpaper Of Its Own
    image = Image.new("RGB", SCREEN, (18, 24, 28))
    glow = Image.new("RGB", SCREEN, (0, 0, 0))
    ImageDraw.Draw(glow).ellipse((900, 300, 1900, 1100), fill=(28, 90, 84))
    ImageDraw.Draw(glow).ellipse((-200, 500, 700, 1300), fill=(40, 52, 96))
    glow = glow.filter(ImageFilter.GaussianBlur(220))
    return Image.blend(image, glow, 0.85)


helping_wall = wallpaper()
icon = Image.open(sys.argv[4]).convert("RGBA").resize((22, 22)) if len(sys.argv) > 4 else None
times_left = [frame["t"] for frame in left]
times_right = [frame["t"] for frame in right]
hand = events.get("hand", [])
times_hand = [each["t"] for each in hand]


def latest(times, t):
    return max(0, bisect.bisect_right(times, t) - 1)


def sharing_screen(t):
    frame = left[latest(times_left, t)]
    image = Image.open(os.path.join(record, "left", frame["file"])).convert("RGB")
    image.paste(strip, (0, TASKBAR))
    draw = ImageDraw.Draw(image)
    if events["live"] <= t < events["end"]:
        # Kept Out Of Every Capture, The Bar And Frame Are Drawn Where The Sharer Sees Them
        image.paste(bar, (place["left"], place["top"]))
        for inset, color in ((0, RED), (1, RED), (2, RED), (3, (188, 64, 84))):
            draw.rectangle((inset, inset, SCREEN[0] - 1 - inset, SCREEN[1] - 1 - inset), outline=color)
    cursor(draw, frame["x"], frame["y"])
    return image


def helping_screen(t):
    image = helping_wall.copy()
    x, y, w, h = WINDOW
    shadow = Image.new("L", SCREEN, 0)
    ImageDraw.Draw(shadow).rounded_rectangle((x - 6, y + 4, x + w + 6, y + h + 16), 12, fill=150)
    image.paste((0, 0, 0), (0, 0), shadow.filter(ImageFilter.GaussianBlur(18)))
    window = Image.new("RGB", (w, h), (32, 32, 32))
    page = Image.open(os.path.join(record, "right", right[latest(times_right, t)]["file"])).convert("RGB")
    page = page.resize((w, round(page.height * w / page.width)))
    window.paste(page, (0, CAPTION))
    draw = ImageDraw.Draw(window)
    draw.rectangle((0, 0, w, CAPTION - 1), fill=(20, 20, 20))
    if icon:
        window.paste(icon, (12, 9), icon)
    draw.text((44, 8), "LetsControl", font=title_font, fill=(217, 217, 217))
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, w - 1, h - 1), 10, fill=255)
    image.paste(window, (x, y), mask)
    if hand and t >= times_hand[0]:
        spot = hand[latest(times_hand, t)]
        scale = w / events["viewport"]
        cursor(ImageDraw.Draw(image), round(x + spot["x"] * scale), round(y + CAPTION + spot["y"] * scale))
    return image


def framed(image, label, dot):
    # A Screen With Its Bezel And A Label Saying Whose It Is
    shown = image.resize(SHOWN, Image.LANCZOS)
    mask = Image.new("L", SHOWN, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, SHOWN[0] - 1, SHOWN[1] - 1), 10, fill=255)
    return shown, mask, label, dot


frames = []
t = events["start"]
while t <= events["finish"]:
    canvas = Image.new("RGB", (WIDTH, HEIGHT), (20, 20, 20))
    draw = ImageDraw.Draw(canvas)
    for index, (image, label, dot) in enumerate(((sharing_screen(t), "Sharing PC", RED), (helping_screen(t), "Helping PC", BLUE))):
        left_edge = 24 + index * (SHOWN[0] + GAP)
        shown, mask, label, dot = framed(image, label, dot)
        canvas.paste(shown, (left_edge, TOP), mask)
        draw.rounded_rectangle((left_edge - 2, TOP - 2, left_edge + SHOWN[0] + 1, TOP + SHOWN[1] + 1), 12, outline=(70, 70, 70), width=2)
        width = draw.textlength(label, font=label_font)
        chip = (left_edge, 18, left_edge + 34 + width + 16, 18 + 32)
        draw.rounded_rectangle(chip, 16, fill=(42, 42, 42))
        draw.ellipse((left_edge + 14, 29, left_edge + 24, 39), fill=dot)
        draw.text((left_edge + 34, 22), label, font=label_font, fill=(217, 217, 217))
    frames.append(canvas)
    t += 0.1

frames[0].save(output, save_all=True, append_images=frames[1:], duration=100, loop=0, quality=82, method=4)
print(len(frames), "frames", os.path.getsize(output) // 1024, "KB")
