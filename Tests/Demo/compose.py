# Two Screens Side By Side, Ten Frames A Second
import bisect
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFilter, ImageFont, ImageStat

record, demo, output = sys.argv[1], sys.argv[2], sys.argv[3]
events = json.load(open(os.path.join(record, "events.json"), encoding="utf-8"))
left = [json.loads(line) for line in open(os.path.join(record, "left", "frames.jsonl"), encoding="utf-8")]
right = [json.loads(line) for line in open(os.path.join(record, "right.jsonl"), encoding="utf-8") if line.strip()]
live = Image.open(os.path.join(demo, "live.png")).convert("RGB")
place = json.load(open(os.path.join(demo, "bar.json"), encoding="utf-8"))

# The Bar Pass Filmed The Bar Ticking, Matched By Live
bar_events = json.load(open(os.path.join(demo, "events.json"), encoding="utf-8"))
bar_frames = [json.loads(line) for line in open(os.path.join(demo, "left", "frames.jsonl"), encoding="utf-8")]
bar_times = [frame["t"] for frame in bar_frames]

# The Sharing Screen's Size And Scale, Below Sizes Are 1080p
SCREEN = Image.open(os.path.join(record, "left", left[0]["file"])).size
SCALE = events.get("scale", 1.25)
GROW = SCREEN[0] / 1920

# The Stage Covers The Taskbar Strip, Inside The Red Frame
TASKBAR = SCREEN[1] - round(48 * SCALE) - 5
strip = live.crop((4, TASKBAR, SCREEN[0] - 4, SCREEN[1] - 4)).resize((SCREEN[0], SCREEN[1] - TASKBAR))
# DEMO_ZOOM Renders The Same Layout Bigger, 2560 / 768 Is Native
ZOOM = float(os.environ.get("DEMO_ZOOM", "1"))
fonts = "C:/Windows/Fonts/"
label_font = ImageFont.truetype(fonts + "seguisb.ttf", round(17 * ZOOM))
title_font = ImageFont.truetype(fonts + "segoeui.ttf", round(18 * GROW))

SHOWN = (round(768 * ZOOM), round(432 * ZOOM))
WIDTH, TOP, GAP = round(1600 * ZOOM), round(64 * ZOOM), round(16 * ZOOM)
HEIGHT = TOP + SHOWN[1] + round(24 * ZOOM)
RED = (246, 78, 98)
BLUE = (177, 209, 254)
CAPTION = round(40 * GROW)

# The Helper's Window Takes Its Page's Shape, Nothing Cut Off
PAGE = Image.open(os.path.join(record, "right", right[0]["file"])).size
WINDOW_WIDTH = round(1200 * GROW)
WINDOW_HEIGHT = CAPTION + round(WINDOW_WIDTH * PAGE[1] / PAGE[0])
WINDOW = ((SCREEN[0] - WINDOW_WIDTH) // 2, (SCREEN[1] - WINDOW_HEIGHT) // 2, WINDOW_WIDTH, WINDOW_HEIGHT)


def cursor(draw, x, y, size):
    # The Windows Arrow, White With A Dark Edge
    points = [(0, 0), (0, 26), (6, 20), (11, 31), (15, 29), (10, 19), (19, 19)]
    draw.polygon([(x + px * size, y + py * size) for px, py in points], fill=(255, 255, 255), outline=(0, 0, 0), width=2)


def wallpaper():
    # The Helping PC Gets A Calm Wallpaper Of Its Own
    image = Image.new("RGB", SCREEN, (18, 24, 28))
    glow = Image.new("RGB", SCREEN, (0, 0, 0))
    ImageDraw.Draw(glow).ellipse(tuple(round(value * GROW) for value in (900, 300, 1900, 1100)), fill=(28, 90, 84))
    ImageDraw.Draw(glow).ellipse(tuple(round(value * GROW) for value in (-200, 500, 700, 1300)), fill=(40, 52, 96))
    glow = glow.filter(ImageFilter.GaussianBlur(220 * GROW))
    return Image.blend(image, glow, 0.85)


helping_wall = wallpaper()
icon_size = round(22 * GROW)
icon = Image.open(sys.argv[4]).convert("RGBA").resize((icon_size, icon_size)) if len(sys.argv) > 4 else None
times_left = [frame["t"] for frame in left]
times_right = [frame["t"] for frame in right]
hand = events.get("hand", [])
times_hand = [each["t"] for each in hand]


def latest(times, t):
    return max(0, bisect.bisect_right(times, t) - 1)


def filmed_bar(index):
    return Image.open(os.path.join(demo, "left", bar_frames[index]["file"])).convert("RGB").crop((place["left"], place["top"], place["right"], place["bottom"]))


def sharing_screen(t):
    frame = left[latest(times_left, t)]
    image = Image.open(os.path.join(record, "left", frame["file"])).convert("RGB")
    image.paste(strip, (0, TASKBAR))
    draw = ImageDraw.Draw(image)
    if events["live"] <= t < events.get("stopped", events["end"]):
        # Out Of Captures, So Drawn Where The Sharer Sees Them
        index = latest(bar_times, bar_events["live"] + t - events["live"])
        bar = filmed_bar(index)

        # A Frame Caught Between A Click And The Bar Rising Is Skipped
        while index > 0 and ImageStat.Stat(bar).stddev[0] < 12:
            index -= 1
            bar = filmed_bar(index)
        image.paste(bar, (place["left"], place["top"]))
        frame_width = round(3 * SCALE)
        for inset in range(frame_width):
            draw.rectangle((inset, inset, SCREEN[0] - 1 - inset, SCREEN[1] - 1 - inset), outline=RED)
    cursor(draw, frame["x"], frame["y"], SCALE / 1.25)
    return image


def helping_screen(t):
    image = helping_wall.copy()
    x, y, w, h = WINDOW
    shadow = Image.new("L", SCREEN, 0)
    ImageDraw.Draw(shadow).rounded_rectangle((x - 6, y + 4, x + w + 6, y + h + 16), 12, fill=150)
    image.paste((0, 0, 0), (0, 0), shadow.filter(ImageFilter.GaussianBlur(18 * GROW)))
    window = Image.new("RGB", (w, h), (32, 32, 32))
    page = Image.open(os.path.join(record, "right", right[latest(times_right, t)]["file"])).convert("RGB")
    page = page.resize((w, round(page.height * w / page.width)))
    window.paste(page, (0, CAPTION))
    draw = ImageDraw.Draw(window)
    draw.rectangle((0, 0, w, CAPTION - 1), fill=(20, 20, 20))
    if icon:
        window.paste(icon, (round(12 * GROW), round(9 * GROW)), icon)
    draw.text((round(44 * GROW), round(8 * GROW)), "LetsControl", font=title_font, fill=(217, 217, 217))
    mask = Image.new("L", (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, w - 1, h - 1), round(10 * GROW), fill=255)
    image.paste(window, (x, y), mask)
    if hand and t >= times_hand[0]:
        spot = hand[latest(times_hand, t)]
        scale = w / events["viewport"]
        cursor(ImageDraw.Draw(image), round(x + spot["x"] * scale), round(y + CAPTION + spot["y"] * scale), SCALE / 1.25)
    return image


def framed(image):
    # A Screen Scaled Down With Rounded Corners
    shown = image if image.size == SHOWN else image.resize(SHOWN, Image.LANCZOS)
    mask = Image.new("L", SHOWN, 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, SHOWN[0] - 1, SHOWN[1] - 1), round(10 * ZOOM), fill=255)
    return shown, mask


frames = []
t = events["start"]
while t <= events["finish"]:
    canvas = Image.new("RGB", (WIDTH, HEIGHT), (20, 20, 20))
    draw = ImageDraw.Draw(canvas)
    for index, (image, label, dot) in enumerate(((sharing_screen(t), "Sharing PC", RED), (helping_screen(t), "Helping PC", BLUE))):
        left_edge = round(24 * ZOOM) + index * (SHOWN[0] + GAP)
        shown, mask = framed(image)
        canvas.paste(shown, (left_edge, TOP), mask)
        line = round(2 * ZOOM)
        draw.rounded_rectangle((left_edge - line, TOP - line, left_edge + SHOWN[0] + line - 1, TOP + SHOWN[1] + line - 1), round(12 * ZOOM), outline=(70, 70, 70), width=line)
        width = draw.textlength(label, font=label_font)
        chip = (left_edge, round(18 * ZOOM), left_edge + round(50 * ZOOM) + width, round(50 * ZOOM))
        draw.rounded_rectangle(chip, round(16 * ZOOM), fill=(42, 42, 42))
        draw.ellipse((left_edge + round(14 * ZOOM), round(29 * ZOOM), left_edge + round(24 * ZOOM), round(39 * ZOOM)), fill=dot)
        draw.text((left_edge + round(34 * ZOOM), round(22 * ZOOM)), label, font=label_font, fill=(217, 217, 217))
    frames.append(canvas)
    t += 0.1

frames[0].save(output, save_all=True, append_images=frames[1:], duration=100, loop=0, quality=82, method=4)
print(len(frames), "frames", os.path.getsize(output) // 1024, "KB")
