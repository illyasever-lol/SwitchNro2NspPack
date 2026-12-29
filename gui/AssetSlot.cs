namespace SwitchNro2NspPack;

/// <summary>右侧素材预览卡：显示 icon / logo / startupmovie，点击可挑选图片替换并写回源目录。</summary>
internal sealed class AssetSlot(string title, AssetKind kind, Action<AssetKind> replace) : Widget
{
    private Picture? _picture;
    private string _fileName = "";

    public override bool CanFocus => true;

    public void SetImage(string? path, int maxW, int maxH)
    {
        _picture?.Dispose();
        _picture = null;
        _fileName = path is null ? "" : Path.GetFileName(path);
        if (path is not null && File.Exists(path))
        {
            try
            {
                _picture = Picture.DecodeFitted(File.ReadAllBytes(path), maxW, maxH, out _, out _);
            }
            catch { }
        }
        Window.Invalidate();
    }

    public override void Destroyed()
    {
        _picture?.Dispose();
        _picture = null;
    }

    private Rect ImageBox => new(Bounds.X + S(10), Bounds.Y + S(30), Bounds.W - S(20), Bounds.H - S(62));
    private Rect ButtonBox => new(Bounds.X + S(10), Bounds.Bottom - S(28), Bounds.W - S(20), S(22));

    public override void Paint(Gfx g)
    {
        var p = Theme.P;
        g.FillRound(Bounds, S(10), p.Surface);
        g.StrokeRound(Bounds, S(10), IsHovered ? p.Accent : p.Border, IsHovered ? S(2) : 1);

        g.Text(title, new Rect(Bounds.X + S(12), Bounds.Y + S(6), Bounds.W - S(24), S(22)), Fonts.Strong, p.Text, TextFlags.VCenter);

        var box = ImageBox;
        g.FillRound(box, S(6), p.Background);
        g.StrokeRound(box, S(6), p.Border);
        if (_picture is { } pic && pic.Width > 0 && pic.Height > 0)
        {
            int w = Math.Min(pic.Width, box.W - S(6));
            int h = Math.Min(pic.Height, box.H - S(6));
            int x = box.X + (box.W - w) / 2;
            int y = box.Y + (box.H - h) / 2;
            g.Image(pic, new Rect(x, y, w, h));
        }
        else
        {
            g.Text("未选择源目录", box.Inset(S(6)), Fonts.Small, p.Faint,
                TextFlags.SingleLine | TextFlags.Center | TextFlags.VCenter | TextFlags.NoPrefix);
        }

        var btn = ButtonBox;
        g.FillRound(btn, S(5), IsPressed ? p.Pressed : IsHovered ? p.Hover : p.Background);
        g.StrokeRound(btn, S(5), p.Border);
        string label = _fileName.Length > 0 ? "替换素材" : "载入并替换";
        g.Text(label, btn, Fonts.Small, p.Accent, TextFlags.SingleLine | TextFlags.Center | TextFlags.VCenter | TextFlags.NoPrefix);
    }

    public override void MouseUp(int x, int y)
    {
        if (Bounds.Contains(x, y))
            replace(kind);
    }

    public override bool KeyDown(int key)
    {
        if (key is not (Win32.VK_RETURN or Win32.VK_SPACE))
            return false;
        replace(kind);
        return true;
    }
}
