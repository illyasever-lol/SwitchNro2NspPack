"""启动 v7 免运行时 GUI，抓取主窗口截图（纯标准库：ctypes + zlib 手写 PNG）。"""
import ctypes
import pathlib
import struct
import subprocess
import time
import zlib
from ctypes import wintypes

BASE = pathlib.Path(__file__).resolve().parent
GUI = BASE / "publish/SwitchNro2NspPack.exe"
OUT = BASE / "screenshots"
OUT.mkdir(parents=True, exist_ok=True)

user32 = ctypes.WinDLL("user32", use_last_error=True)
gdi32 = ctypes.WinDLL("gdi32", use_last_error=True)


class BITMAPINFOHEADER(ctypes.Structure):
    _fields_ = [("biSize", wintypes.DWORD), ("biWidth", wintypes.LONG),
                ("biHeight", wintypes.LONG), ("biPlanes", wintypes.WORD),
                ("biBitCount", wintypes.WORD), ("biCompression", wintypes.DWORD),
                ("biSizeImage", wintypes.DWORD), ("biXPelsPerMeter", wintypes.LONG),
                ("biYPelsPerMeter", wintypes.LONG), ("biClrUsed", wintypes.DWORD),
                ("biClrImportant", wintypes.DWORD)]


class BITMAPINFO(ctypes.Structure):
    _fields_ = [("bmiHeader", BITMAPINFOHEADER), ("bmiColors", wintypes.DWORD * 3)]


class RECT(ctypes.Structure):
    _fields_ = [("left", wintypes.LONG), ("top", wintypes.LONG),
                ("right", wintypes.LONG), ("bottom", wintypes.LONG)]


def png_chunk(tag, data):
    return (struct.pack(">I", len(data)) + tag + data +
            struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF))


def write_png(path, width, height, bgra_rows):
    """bgra_rows: 自上而下的 BGRA 字节行。转成 RGB 后写 PNG。"""
    raw = bytearray()
    for row in bgra_rows:
        raw.append(0)  # filter None
        raw.extend(b"".join(row[i + 2:i + 3] + row[i + 1:i + 2] + row[i:i + 1]
                            for i in range(0, len(row), 4)))
    ihdr = struct.pack(">IIBBBBB", width, height, 8, 2, 0, 0, 0)
    data = (b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", ihdr) +
            png_chunk(b"IDAT", zlib.compress(bytes(raw), 6)) +
            png_chunk(b"IEND", b""))
    path.write_bytes(data)
    return len(data)


def find_window():
    cb_type = ctypes.WINFUNCTYPE(ctypes.c_bool, wintypes.HWND, wintypes.LPARAM)
    found = []

    @cb_type
    def cb(hwnd, _):
        if user32.IsWindowVisible(hwnd):
            n = user32.GetWindowTextLengthW(hwnd)
            if n:
                buf = ctypes.create_unicode_buffer(n + 1)
                user32.GetWindowTextW(hwnd, buf, n + 1)
                if "SwitchNro2NspPack" in buf.value:
                    found.append((hwnd, buf.value))
        return True

    user32.EnumWindows(cb, 0)
    return found[0][0] if found else None


def capture(hwnd, path):
    rect = RECT()
    user32.GetWindowRect(hwnd, ctypes.byref(rect))
    w, h = rect.right - rect.left, rect.bottom - rect.top
    assert 200 < w < 4000 and 150 < h < 3000, f"窗口尺寸异常 {w}x{h}"

    src_dc = user32.GetWindowDC(hwnd)
    mem_dc = gdi32.CreateCompatibleDC(src_dc)
    bmp = gdi32.CreateCompatibleBitmap(src_dc, w, h)
    gdi32.SelectObject(mem_dc, bmp)

    # 优先 PrintWindow（无需前台），失败回退到屏幕 BitBlt
    ok = user32.PrintWindow(hwnd, mem_dc, 2)
    method = "PrintWindow"
    if not ok:
        screen_dc = user32.GetDC(None)
        gdi32.BitBlt(mem_dc, 0, 0, w, h, screen_dc, rect.left, rect.top, 0x00CC0020)
        user32.ReleaseDC(None, screen_dc)
        method = "BitBlt(screen)"

    bi = BITMAPINFO()
    bi.bmiHeader.biSize = ctypes.sizeof(BITMAPINFOHEADER)
    bi.bmiHeader.biWidth = w
    bi.bmiHeader.biHeight = -h  # top-down
    bi.bmiHeader.biPlanes = 1
    bi.bmiHeader.biBitCount = 32
    bi.bmiHeader.biCompression = 0
    buf = (ctypes.c_ubyte * (w * h * 4))()
    got = gdi32.GetDIBits(mem_dc, bmp, 0, h, buf, ctypes.byref(bi), 0)
    assert got == h, f"GetDIBits 返回 {got}"

    rows = [bytes(buf[i * w * 4:(i + 1) * w * 4]) for i in range(h)]
    # 检查是否纯色（黑屏 / 抓取失败）
    distinct = len({rows[0][:4], rows[h // 2][w * 2:w * 2 + 4], rows[-1][-4:]})
    size = write_png(path, w, h, rows)

    gdi32.DeleteObject(bmp)
    gdi32.DeleteDC(mem_dc)
    user32.ReleaseDC(hwnd, src_dc)
    return w, h, size, distinct, method


def main():
    proc = subprocess.Popen([str(GUI)])
    try:
        hwnd = None
        for _ in range(30):
            time.sleep(0.5)
            hwnd = find_window()
            if hwnd:
                break
        assert hwnd, "未找到 GUI 主窗口"
        user32.ShowWindow(hwnd, 9)  # SW_RESTORE
        user32.SetForegroundWindow(hwnd)
        time.sleep(2.0)
        for name, flag in [("main-window.png", 2), ("main-window-print0.png", 0)]:
            # 第二张仅作对照，正式交付用第一张
            pass
        info = capture(hwnd, OUT / "main-window.png")
        print(f"截图完成: main-window.png  {info[0]}x{info[1]}, {info[2]} B, "
              f"采样色数={info[3]}, 方法={info[4]}")
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=8)
        except subprocess.TimeoutExpired:
            proc.kill()


if __name__ == "__main__":
    main()
