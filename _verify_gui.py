import ctypes, subprocess, time
from ctypes import wintypes
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).parent))
from _capture import capture, find_window

u = ctypes.windll.user32
u.SetProcessDPIAware()
ROOT = Path(__file__).parent
GUI = ROOT / "publish" / "SwitchNro2NspPack.exe"
OUT = ROOT / "screenshots"
OUT.mkdir(exist_ok=True)


def find_by_text(keyword):
    res = []

    @ctypes.WINFUNCTYPE(wintypes.BOOL, wintypes.HWND, wintypes.LPARAM)
    def cb(h, l):
        if u.IsWindowVisible(h):
            n = u.GetWindowTextLengthW(h)
            if n:
                b = ctypes.create_unicode_buffer(n + 1)
                u.GetWindowTextW(h, b, n + 1)
                if keyword in b.value:
                    r = wintypes.RECT()
                    u.GetWindowRect(h, ctypes.byref(r))
                    res.append((h, b.value, r))
        return True

    u.EnumWindows(cb, 0)
    return res


def click(hwnd, rel_x, rel_y):
    lp = (rel_y << 16) | rel_x
    u.PostMessageW(hwnd, 0x0201, 1, lp)
    u.PostMessageW(hwnd, 0x0202, 0, lp)


def main():
    p = subprocess.Popen([str(GUI)])
    try:
        hwnd = None
        for _ in range(40):
            time.sleep(0.4)
            ws = find_by_text("SwitchNro2NspPack")
            if ws:
                hwnd = ws[0][0]
                break
        assert hwnd, "未找到主窗口"
        time.sleep(1.0)
        print("main window rect:", capture(hwnd, OUT / "main-window.png"))

        # 尝试缩放到明显小于最小尺寸，验证 WM_GETMINMAXINFO 是否生效
        u.SetWindowPos(hwnd, 0, 100, 100, 600, 400, 0x0004)
        time.sleep(0.6)
        r = wintypes.RECT()
        u.GetWindowRect(hwnd, ctypes.byref(r))
        print("after shrink attempt:", r.right - r.left, "x", r.bottom - r.top)
        u.SetWindowPos(hwnd, 0, 100, 100, 1096, 859, 0x0004)
        time.sleep(0.6)

        # 点击「打包 UPD」模式按钮（客户区 x≈114, y≈135）
        click(hwnd, 114, 135)
        time.sleep(0.5)
        print("UPD mode:", capture(hwnd, OUT / "mode-update.png"))

        # 点击右上角「说明」按钮（客户区 x≈1080-52=1028, y≈27）
        click(hwnd, 1028, 27)
        time.sleep(1.0)
        about = find_by_text("关于")
        print("about windows:", [(hex(h), t) for h, t, _ in about])
        if about:
            print("about:", capture(about[0][0], OUT / "about.png"))
            u.PostMessageW(about[0][0], 0x0010, 0, 0)
    finally:
        p.terminate()
        try:
            p.wait(timeout=8)
        except subprocess.TimeoutExpired:
            p.kill()


if __name__ == "__main__":
    main()
