# One Screenshot Of What Any Ordinary Capture Sees, In Screen Pixels
import ctypes, sys
ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
from PIL import ImageGrab
ImageGrab.grab().save(sys.argv[1])
