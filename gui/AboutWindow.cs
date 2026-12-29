namespace SwitchNro2NspPack;

/// <summary>卡片式关于/说明页，排版参考 hacBrewPackLZ 汉化版的「关于」页面。</summary>
internal sealed class AboutWindow : AppWindow
{
    private readonly Button _close;

    private static readonly (string Title, string Detail)[] Modes =
    [
        ("1  打包本体 BASE", "将解包好的游戏文件夹打包成游戏本体，支持由启动器链接的多program游戏解包文件一键打包。"),
        ("2  打包 UPD", "只打包改动文件，生成可叠加在本体上的升级补丁。"),
        ("3  生成 DLC", "按填写的 DLC TID 把 data 文件夹打包成可安装的扩展内容。"),
        ("4  生成 DLC 解锁器", "按规则批量生成占位 DLC 解锁器。"),
        ("5  插件前端生成", "用 hbloader 生成小巧 NSP，直接启动 TF 卡原版 NRO；兼容自制游戏、模拟器与插件。"),
        ("6  全能模拟器 ROM 前端", "以 libretro 核心 NRO 直接启动 ROM：填核心路径 / rom路径，支持 .lpl 合集清单批量。"),
    ];

    private const string Notices = "• prod.keys 放在 exe 同目录或 %USERPROFILE%\\.switch\\，也可点「选择密钥」。\n" +
        "• 自制 NSP 在真机运行需要 sigpatches 与匹配的 prod.keys。\n" +
        "• UPD 不能独立启动，必须与对应本体 BASE 同时安装。\n" +
        "• 系统版本与密钥世代相互独立，各自下拉选择或输入自定义值，可自由组合（如 11.0.0 配 0x9）。\n" +
        "• 本体 TID 末三位须为 000；UPD 为 …800；DLC 模式直接填写完整 DLC TID（…1000 起）。\n" +
        "• 选择源目录后自动读取 TID/标题/发行商；右侧可预览并替换图标、LOGO、启动动画。\n" +
        "• 缓存目录在程序同目录 cache\\，不占用 C 盘临时空间。\n" +
        "• 插件前端自动继承 NRO 的 ASET 图标与标题，每次选择 NRO 随机生成常用 0100 段 TID；可设 3/4 核与 36/39 位地址空间。\n" +
        "• 插件前端可设截图/录像权限；全能 ROM 前端还可开启全屏启动。\n" +
        "• 前端仅保存启动路径，需把原版 NRO / ROM / 核心保留在 TF 卡对应目录下。\n" +
        "• UPD 可仅含 romfs（无 exefs），此时须手动填写本体 TitleID；显示版本号写入所有 Program。";

    private const string Credits = "软件作者主页：https://space.bilibili.com/36010\n" +
        "基于 GNU GPL-2.0 发布\n" +
        "核心与界面源自 hacBrewPackLZ：\n" +
        "gitlab.com/ismaellozanoperezserrano/hacbrewpacklz\n" +
        "格式参考：Switchbrew Wiki / Atmosphère / LZ4 / sphaira。\n" +
        "内嵌 nx-hbloader (ISC License)：\n" +
        "Copyright 2017-2018 nx-hbloader Authors。";

    public AboutWindow(AppWindow owner)
    {
        CreateTopLevel($"{AppInfo.Name} — 关于", 820, 800, owner);
        _close = Add(new Button("知道了", ButtonStyle.Primary, Close));
        Layout(ClientWidth, ClientHeight);
    }

    protected override (int width, int height) MinimumSize => (820, 800);

    protected override void Layout(int width, int height)
    {
        if (_close is null)
            return;
        int pad = S(16);
        _close.Bounds = new Rect(width - pad - S(28) - S(124), height - pad - S(12) - S(44), S(124), S(44));
    }

    protected override void PaintWindow(Gfx g)
    {
        var p = Theme.P;
        g.Fill(new Rect(0, 0, ClientWidth, ClientHeight), p.Background);
        int pad = S(16);
        var card = new Rect(pad, pad, ClientWidth - 2 * pad, ClientHeight - 2 * pad);
        g.FillRound(card, S(12), p.Surface);
        g.StrokeRound(card, S(12), p.Border);

        int x = card.X + S(28);
        int w = card.W - S(56);
        int y = card.Y + S(24);

        g.Text($"{AppInfo.Name}  v{AppInfo.Version}", new Rect(x, y, w, S(36)), Fonts.Hero, p.Text, TextFlags.VCenter);
        y += S(40);
        g.Text("Switch 自制包工作台 · BASE / UPD / DLC / 解锁器 / 插件前端 / ROM 前端",
            new Rect(x, y, w, S(24)), Fonts.Small, p.SubText, TextFlags.VCenter);
        y += S(30);
        g.Fill(new Rect(x, y, w, 1), p.Border);
        y += S(18);

        int colW = (w - S(34)) / 2;
        int left = x;
        int right = x + colW + S(34);
        int bodyBottom = (_close?.Bounds.Y ?? ClientHeight - S(60)) - S(14);

        g.Text("六种打包模式", new Rect(left, y, colW, S(26)), Fonts.Strong, p.Accent, TextFlags.VCenter);
        int ly = y + S(30);
        foreach (var (title, detail) in Modes)
        {
            g.Text(title, new Rect(left, ly, colW, S(22)), Fonts.Body, p.Text, TextFlags.VCenter);
            ly += S(22);
            g.Text(detail, new Rect(left + S(14), ly, colW - S(14), S(40)), Fonts.Small, p.SubText,
                TextFlags.WordBreak | TextFlags.NoPrefix);
            ly += S(44);
        }

        g.Text("使用须知", new Rect(right, y, colW, S(26)), Fonts.Strong, p.Accent, TextFlags.VCenter);
        int ry = y + S(30);
        int noticeH = Math.Min(S(320), bodyBottom - ry);
        g.Text(Notices, new Rect(right, ry, colW, noticeH), Fonts.Small, p.Text,
            TextFlags.WordBreak | TextFlags.NoPrefix);
        ry += noticeH + S(10);
        g.Fill(new Rect(right, ry, colW, 1), p.Border);
        ry += S(12);
        g.Text("开源致谢与许可", new Rect(right, ry, colW, S(26)), Fonts.Strong, p.Accent, TextFlags.VCenter);
        ry += S(30);
        g.Text(Credits, new Rect(right, ry, colW, Math.Max(S(80), bodyBottom - ry)), Fonts.Small, p.SubText,
            TextFlags.WordBreak | TextFlags.NoPrefix);
    }
}
