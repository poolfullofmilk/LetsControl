# Grabs The Sharing PC's Screen About Ten Times A Second, With The Pointer's Place, Until A Stop File Appears
import ctypes
import json
import os
import sys
import time

ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
from PIL import ImageGrab  # noqa: E402


class Point(ctypes.Structure):
    _fields_ = [("x", ctypes.c_long), ("y", ctypes.c_long)]


folder = sys.argv[1]
os.makedirs(folder, exist_ok=True)
stop = os.path.join(folder, "stop")
log = open(os.path.join(folder, "frames.jsonl"), "w", encoding="utf-8")
index = 0
while not os.path.exists(stop):
    started = time.time()
    point = Point()
    ctypes.windll.user32.GetCursorPos(ctypes.byref(point))
    image = ImageGrab.grab()
    name = f"{index:05d}.jpg"
    image.convert("RGB").save(os.path.join(folder, name), quality=92)
    log.write(json.dumps({"t": started, "file": name, "x": point.x, "y": point.y}) + "\n")
    log.flush()
    index += 1
    time.sleep(max(0, 0.1 - (time.time() - started)))
