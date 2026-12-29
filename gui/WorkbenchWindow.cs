namespace SwitchNro2NspPack;

internal sealed class WorkbenchWindow : AppWindow, IUiSink
{
    private PackMode _mode = PackMode.Base;
    private bool _running;
    private readonly object _lock = new();
    private readonly List<LogLine> _lines = [];
    private double _fraction;
    private bool _sliding;
    private string _progressText = "";
    private string _progressDetail = "";
    private readonly List<(string Label, Rect Bounds)> _labels = [];
    private Rect _modeCard;
    private FolderInfo _currentInfo = new(null, null, null, null, null, null, null);
    private int _packSeq;

    private readonly Button _modeBase, _modeUpdate, _modeDlc, _modeUnlock, _modeNro, _modeRom;
    private readonly Button _keysBtn, _openOutBtn, _helpBtn;
    private readonly Button _browseSource, _browseOut, _browseKeys, _browseScan, _browseBaseProgram, _tidBtn, _runBtn;
    private readonly Button _firmwareDrop, _genDrop;
    private readonly TextField _source, _outDir, _keys, _baseId, _baseProgramNca, _gameName, _titleName, _publisher;
    private readonly TextField _sdmcPath, _raCore;
    private readonly TextField _firmware, _version, _displayVersion, _gen, _dlcIndex, _dlcCount, _dlcStride, _tidSlots, _scanDir;
    private readonly Button _versionDrop;
    private readonly ToggleSwitch _compress, _fwdFullscreen, _fwdScreenshot, _fwdVideo;
    private readonly Dropdown _forwarderPerf;
    private readonly Dropdown _nameStyle, _tidMode;
    private readonly AssetSlot _iconSlot, _logoSlot, _startupSlot;
    private readonly ProgressLine _progress;
    private readonly LogView _log;
    private readonly Button[] _modeButtons;

    private static readonly string[] NameStyles =
    [
        "[DLC][TID][v0]（标准）",
        "[DLC UNLOCK]TID（旧式）",
        "[TID][v0][DLC 序号]",
    ];

    private static readonly string[] TidModes =
    [
        "连续递增（1,2,3…）",
        "等差步长（004,007,00A…）",
        "自定义槽位（1C,4F,B5,B8）",
        "从 DLC 目录扫描 TID",
    ];

    private static readonly string[] ForwarderProfiles =
    [
        "默认（3 核 / 36 位）",
        "高性能（4 核 / 36 位）",
        "大内存（3 核 / 39 位）",
        "高性能力（4 核 / 39 位）",
    ];

    /// <summary>每档两行：第一行是 NPDM 实际写入的参数，第二行是适用场景。下拉与参数区摘要共用。</summary>
    private static readonly string[] ForwarderProfileDetails =
    [
        "3 核 / 36-bit（≤4 GiB）· --cores=3 --bits=36 · flags 0x2C0003 / KAC 0x020073B7\n" +
            "大多数自制 NRO、插件、轻量 libretro 核心；保留 1 核给系统，稳定性与兼容性最好",
        "4 核 / 36-bit（≤4 GiB）· --cores=4 --bits=36 · flags 0x2C0003 / KAC 0x030073F7\n" +
            "计算密集但内存需求正常的移植游戏 / 模拟器核心（如 DND 平铺布局）",
        "3 核 / 39-bit（≤512 GiB）· --cores=3 --bits=39 · flags 0x2C0007 / KAC 0x020073B7\n" +
            "需要大虚拟地址映射的核心 / NRO（大 ROM、纹理缓存），保留 1 核给系统",
        "4 核 / 39-bit（≤512 GiB）· --cores=4 --bits=39 · flags 0x2C0007 / KAC 0x030073F7\n" +
            "重负载 3D 移植 / 高要求 libretro 核心（如 MGR deko3d），占满 4 核并放开地址空间",
    ];

    private Rect _perfHintBounds;

    protected override bool IsMainWindow => true;

    public WorkbenchWindow()
    {
        CreateTopLevel(AppInfo.Name, 1080, 820, null);
        string keys = PackService.DetectKeys().FirstOrDefault() ?? "";
        string defaultOut = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        _modeBase = Add(new Button("打包本体 BASE", ButtonStyle.Primary, () => SetMode(PackMode.Base), Glyph.Folder) { AlignLeft = true, BackgroundFill = true });
        _modeUpdate = Add(new Button("打包 UPD", ButtonStyle.Secondary, () => SetMode(PackMode.Update), Glyph.Download) { AlignLeft = true, BackgroundFill = true });
        _modeDlc = Add(new Button("生成 DLC", ButtonStyle.Secondary, () => SetMode(PackMode.Dlc), Glyph.Add) { AlignLeft = true, BackgroundFill = true });
        _modeUnlock = Add(new Button("生成 DLC 解锁器", ButtonStyle.Secondary, () => SetMode(PackMode.DlcUnlocker), Glyph.Check) { AlignLeft = true, BackgroundFill = true });
        _modeNro = Add(new Button("插件前端生成", ButtonStyle.Secondary, () => SetMode(PackMode.Forwarder), Glyph.Send) { AlignLeft = true, BackgroundFill = true });
        _modeRom = Add(new Button("全能模拟器 ROM 前端", ButtonStyle.Secondary, () => SetMode(PackMode.RomFrontend), Glyph.Document) { AlignLeft = true, BackgroundFill = true });
        _modeButtons = [_modeBase, _modeUpdate, _modeDlc, _modeUnlock, _modeNro, _modeRom];

        _keysBtn = Add(new Button("选择密钥", ButtonStyle.Ghost, PickKeys, Glyph.Settings));
        _openOutBtn = Add(new Button("打开输出", ButtonStyle.Ghost, () => { try { Explorer.Show(_outDir?.Value ?? ""); } catch { } }, Glyph.FolderOpen));
        _helpBtn = Add(new Button("说明", ButtonStyle.Ghost, ShowHelp, Glyph.Info));

        _source = Add(new TextField("请选择含有 romfs\\exefs 的游戏资源文件夹"));
        _outDir = Add(new TextField("默认输出到桌面") { Value = defaultOut });
        _keys = Add(new TextField("prod.keys 路径") { Value = keys });
        _baseId = Add(new TextField("例如 01002460135A4000（本体 TID，末三位 000）"));
        _baseProgramNca = Add(new TextField("本体 NSP/XCI/NCA 路径（用于 BKTR 增量合并，留空则整段替换 RomFS）"));
        _gameName = Add(new TextField("输出文件名前缀，例如 Pokémon FireRed Version"));
        _titleName = Add(new TextField("自动读取 control.nacp，可修改"));
        _publisher = Add(new TextField("自动读取 control.nacp，可修改"));
        _firmware = Add(new TextField("例如 18.1.0，格式 主.次.修订，可自定义") { Value = "18.1.0" });
        _version = Add(new TextField("UPD 数字版本，至少 65536，可自定义") { Value = "65536" });
        _displayVersion = Add(new TextField("显示版本号，如 1.0，留空沿用原值"));
        _gen = Add(new TextField("例如 0xD 或 14，范围 1-32，可自定义")
        { Value = "0x11 (18.0.0-18.1.0)" });
        _dlcIndex = Add(new TextField("DLC 起始编号，可填 1 或 0x4") { Value = "1" });
        _dlcCount = Add(new TextField("生成数量") { Value = "1" });
        _dlcStride = Add(new TextField("步长，如 3（004,007,00A…）") { Value = "1" });
        _tidSlots = Add(new TextField("十六进制槽位，如 1C,4F,B5,B8 或 A,B,C,D 或 1001-100C"));
        _scanDir = Add(new TextField("选择含 DLC NSP/NSZ 的文件夹，自动识别 [TID]"));
        _sdmcPath = Add(new TextField("TF 卡路径，如 sdmc:/switch/游戏/游戏.nro，留空自动推断"));
        _raCore = Add(new TextField("核心路径，如 retroarch/cores/core.nro，留空按扩展名自动匹配"));

        _versionDrop = Add(new Button("", ButtonStyle.Secondary, OpenVersionMenu, Glyph.ChevronDown));
        _firmwareDrop = Add(new Button("", ButtonStyle.Secondary, OpenFirmwareMenu, Glyph.ChevronDown));
        _genDrop = Add(new Button("", ButtonStyle.Secondary, OpenKeyGenMenu, Glyph.ChevronDown));
        _browseSource = Add(new Button("浏览", ButtonStyle.Secondary, BrowseSource, Glyph.Folder));
        _browseOut = Add(new Button("浏览", ButtonStyle.Secondary, BrowseOut, Glyph.Folder));
        _browseKeys = Add(new Button("浏览", ButtonStyle.Secondary, PickKeys, Glyph.Folder));
        _browseScan = Add(new Button("浏览", ButtonStyle.Secondary, BrowseScan, Glyph.Folder));
        _browseBaseProgram = Add(new Button("浏览", ButtonStyle.Secondary, PickBaseProgram, Glyph.Folder));
        _tidBtn = Add(new Button("检测 TID", ButtonStyle.Secondary, DetectTitleId, Glyph.Search) { Menu = ShowTidMenu });
        _runBtn = Add(new Button("开始打包", ButtonStyle.Primary, StartPack, Glyph.Check));
        _compress = Add(new ToggleSwitch(_ => Invalidate()));
        _fwdFullscreen = Add(new ToggleSwitch(_ => Invalidate()));
        _fwdScreenshot = Add(new ToggleSwitch(_ => Invalidate()) { On = true });
        _fwdVideo = Add(new ToggleSwitch(_ => Invalidate()) { On = true });
        _forwarderPerf = Add(new Dropdown(ForwarderProfiles, _ => Invalidate(), ForwarderProfileDetails));
        _nameStyle = Add(new Dropdown(NameStyles, _ => Invalidate()));
        _tidMode = Add(new Dropdown(TidModes, _ =>
        {
            ApplyMode();
            Relayout();
        }));

        _iconSlot = Add(new AssetSlot("游戏图标 ICON", AssetKind.Icon, ReplaceAsset));
        _logoSlot = Add(new AssetSlot("载入 LOGO", AssetKind.Logo, ReplaceAsset));
        _startupSlot = Add(new AssetSlot("启动动画 MOVIE", AssetKind.StartupMovie, ReplaceAsset));

        _progress = Add(new ProgressLine());
        // 进度条与状态文字只在任务运行期间出现；结果由日志区的「全部完成 / 打包失败」给出。
        _progress.Visible = false;
        _log = Add(new LogView());

        _source.Committed = LoadFromSource;
        _baseId.Committed = ValidateTitleIdField;

        ApplyMode();
        Layout(ClientWidth, ClientHeight);
        Message(UiLevel.Info, $"工作台已启动 · 当前模式：{ModeTitle(_mode)}");
        if (keys.Length > 0)
            Message(UiLevel.Info, $"已自动探测到密钥：{keys}");
        else
            Message(UiLevel.Warning, "未自动找到 prod.keys，请点击右上角「选择密钥」。");
    }

    private void SetMode(PackMode mode)
    {
        if (_running)
            return;
        _mode = mode;
        foreach (var b in _modeButtons)
            b.Style = b == _modeButtons[(int)mode] ? ButtonStyle.Primary : ButtonStyle.Secondary;
        ApplyMode();
        Layout(ClientWidth, ClientHeight);
        Win32.InvalidateRect(Handle, IntPtr.Zero, true);
        Invalidate();
    }

    private void ApplyMode()
    {
        _source.SetPlaceholder(SourcePlaceholder(_mode));
        bool editableMeta = _mode is PackMode.Base or PackMode.Forwarder or PackMode.RomFrontend;
        _titleName.Enabled = _publisher.Enabled = editableMeta;
        _titleName.SetPlaceholder(_mode switch
        {
            PackMode.Update => "UPD 沿用 control.nacp 标题",
            PackMode.Dlc => "DLC 不含标题信息",
            _ => "自动读取 control.nacp，可修改",
        });
        _publisher.SetPlaceholder(_mode switch
        {
            PackMode.Update => "UPD 沿用 control.nacp 发行商",
            PackMode.Dlc => "DLC 不含发行商信息",
            _ => "自动读取 control.nacp，可修改",
        });
        if (!editableMeta)
        {
            _titleName.Value = "";
            _publisher.Value = "";
        }

        bool isUnlocker = _mode == PackMode.DlcUnlocker;
        UnlockerTidMode tidMode = CurrentTidMode();
        _tidMode.Visible = isUnlocker;
        _nameStyle.Visible = isUnlocker;
        _dlcIndex.Visible = isUnlocker && tidMode is UnlockerTidMode.Sequential or UnlockerTidMode.Stride;
        _dlcCount.Visible = isUnlocker && tidMode is UnlockerTidMode.Sequential or UnlockerTidMode.Stride;
        _dlcStride.Visible = isUnlocker && tidMode == UnlockerTidMode.Stride;
        _tidSlots.Visible = isUnlocker && tidMode == UnlockerTidMode.Custom;
        _scanDir.Visible = _browseScan.Visible = isUnlocker && tidMode == UnlockerTidMode.Scan;
        bool isFwd = _mode is PackMode.Forwarder or PackMode.RomFrontend;
        bool isRom = _mode == PackMode.RomFrontend;
        _runBtn.Text = "开始打包";
        _gameName.SetPlaceholder(isRom ? "输出文件名前缀，留空用 ROM 名称；批量时作为前缀"
            : isFwd ? "输出文件名前缀，留空用 NRO 名称" : "输出文件名前缀，例如 Pokémon FireRed Version");
        _baseId.Visible = !isRom;
        _baseId.SetPlaceholder(_mode switch
        {
            PackMode.Dlc => "例如 0100415608A41001（DLC TID，低 13 位 1000..1FFF）",
            PackMode.Forwarder => "留空随机生成常用 0100 段 TID，也可填 16 位自定义 TID",
            _ => "例如 01002460135A4000（本体 TID，末三位 000）",
        });
        _tidBtn.Visible = !isFwd;
        _titleName.Visible = _publisher.Visible = true;
        if (isFwd)
        {
            _titleName.SetPlaceholder(isRom ? "留空自动读取 ROM 名称（.lpl 用 label）" : "留空自动读取 NRO 内标题，可修改");
            _publisher.SetPlaceholder("留空自动读取 NRO 内发行商，可修改");
        }
        _version.Visible = _versionDrop.Visible = _mode == PackMode.Update;
        _baseProgramNca.Visible = _browseBaseProgram.Visible = _mode == PackMode.Update;
        _displayVersion.Visible = _mode == PackMode.Update || isFwd;
        _displayVersion.SetPlaceholder(isFwd ? "留空读 NRO 内置版本，可填如 1.0" : "显示版本号，如 1.0，留空沿用原值");
        _fwdScreenshot.Visible = _fwdVideo.Visible = isFwd;
        _fwdFullscreen.Visible = isRom;
        bool hasFirmware = !isFwd && _mode is not (PackMode.Dlc or PackMode.DlcUnlocker);
        _firmware.Visible = _firmwareDrop.Visible = hasFirmware;
        _gen.Visible = _genDrop.Visible = !isFwd;
        _compress.Visible = !isFwd;
        _sdmcPath.Visible = isFwd;
        _sdmcPath.SetPlaceholder(isRom
            ? "留空自动推断，如 roms/rom_name.ext（单 ROM 可手动覆盖）"
            : "TF 卡路径，如 sdmc:/switch/游戏/游戏.nro，留空自动推断");
        _forwarderPerf.Visible = isFwd;
        _raCore.Visible = isRom;
        _baseId.Enabled = _tidBtn.Enabled = true;
        _firmware.Enabled = _firmwareDrop.Enabled = hasFirmware;
        _gen.Enabled = _genDrop.Enabled = !isFwd;
        _compress.Enabled = !isFwd;
    }

    private UnlockerTidMode CurrentTidMode() => (UnlockerTidMode)Math.Clamp(
        Array.IndexOf(TidModes, _tidMode.Value), 0, TidModes.Length - 1);

    private static string SourcePlaceholder(PackMode mode) => mode switch
    {
        PackMode.Base => "请选择含有 romfs\\exefs 的游戏资源文件夹",
        PackMode.Update => "请选择含有 romfs\\exefs 的 UPD 更新资源文件夹（可仅含变更文件）",
        PackMode.Dlc => "请选择含有 data 文件夹的 DLC 资源目录",
        PackMode.DlcUnlocker => "无需选择源目录",
        PackMode.Forwarder => "请选择 .nro 文件或含 .nro 的文件夹（如 switch\\<游戏目录>\\)",
        PackMode.RomFrontend => "请选择 .lpl 合集清单、单个 ROM 或 ROM 目录（支持批量）",
        _ => "请选择源目录",
    };

    protected override (int width, int height) MinimumSize => (1080, 820);

    protected override void Layout(int width, int height)
    {
        if (_modeBase is null || _runBtn is null)
            return;
        int pad = S(16), top = S(64), leftW = S(196), gap = S(14);
        int leftX = pad, rightX = pad + leftW + gap;
        int panelW = S(168), panelGap = S(14);
        int formRight = width - pad - panelW - panelGap;
        int formW = Math.Max(S(280), formRight - rightX);

        // 顶部标题与操作按钮：按窗口宽度动态避让，缩小时也不会重叠。
        _helpBtn.Bounds = new Rect(width - S(90), S(10), S(74), S(34));
        _openOutBtn.Bounds = new Rect(width - S(176), S(10), S(80), S(34));
        _keysBtn.Bounds = new Rect(width - S(284), S(10), S(102), S(34));

        int y = top;
        foreach (var b in _modeButtons)
        {
            b.Bounds = new Rect(leftX, y, leftW, S(42));
            y += S(50);
        }

        _labels.Clear();
        int ry = top;
        void Row(string label, Widget field, Widget? button = null, int buttonW = 88)
        {
            int h = S(34), lw = S(96);
            int bw = button is null ? 0 : S(buttonW);
            _labels.Add((label, new Rect(rightX, ry, lw, h)));
            field.Bounds = new Rect(rightX + lw, ry, formW - lw - (bw > 0 ? bw + S(8) : 0), h);
            if (button is not null)
                button.Bounds = new Rect(rightX + formW - bw, ry, bw, h);
            ry += h + S(8);
        }
        void ToggleRow(int labelW, params (string Label, ToggleSwitch Toggle)[] items)
        {
            int switchW = S(110), gap = S(36);
            int cx = rightX;
            foreach (var (label, toggle) in items)
            {
                // 标签与开关共用同一行高，垂直居中对齐；整组从左侧标签列起始。
                _labels.Add((label, new Rect(cx, ry, labelW, S(34))));
                toggle.Bounds = new Rect(cx + labelW, ry, switchW, S(34));
                cx += labelW + switchW + gap;
            }
            ry += S(42);
        }

        bool isFwd = _mode is PackMode.Forwarder or PackMode.RomFrontend;
        bool isRom = _mode == PackMode.RomFrontend;
        _source.Visible = _browseSource.Visible = _mode != PackMode.DlcUnlocker;
        if (_mode != PackMode.DlcUnlocker)
        {
            string sourceLabel = _mode switch
            {
                PackMode.Forwarder => "NRO / 文件夹",
                PackMode.RomFrontend => "ROM / 列表",
                _ => "源目录",
            };
            _labels.Add((sourceLabel, new Rect(rightX, ry, S(96), S(34))));
            _source.Bounds = new Rect(rightX + S(96), ry, formW - S(96) - S(88) - S(8), S(34));
            _browseSource.Bounds = new Rect(rightX + formW - S(88), ry, S(88), S(34));
            ry += S(42);
        }
        Row("输出目录", _outDir, _browseOut);
        Row("密钥文件", _keys, _browseKeys);
        if (_baseId.Visible)
            Row(_mode == PackMode.Dlc ? "DLC TID" : isFwd ? "TID（可留空）" : "本体 TitleID", _baseId, _tidBtn, 132);
        Row("文件名前缀", _gameName);
        // 所有模式都要给这两个原生 EDIT 重新排位；否则从其他模式切到 ROM 前端时，
        // 残留的 EDIT 会浮在「性能预设」等自绘下拉框之上，遮住下拉箭头并拦截点击。
        Row("标题名称", _titleName);
        Row("发行商", _publisher);
        if (_mode == PackMode.Update)
        {
            Row("本体文件", _baseProgramNca, _browseBaseProgram, 88);
            int h = S(34), lw = S(96), vgap = S(8), dropW = S(40);
            int verW = (formW - lw - dropW - vgap * 2) * 45 / 100;
            int dispX = rightX + lw + verW + dropW + vgap * 2;
            _labels.Add(("UPD 版本", new Rect(rightX, ry, lw, h)));
            _version.Bounds = new Rect(rightX + lw, ry, verW, h);
            _versionDrop.Bounds = new Rect(rightX + lw + verW + vgap, ry, dropW, h);
            _displayVersion.Bounds = new Rect(dispX, ry, rightX + formW - dispX, h);
            ry += h + S(8);
        }
        if (_tidMode.Visible) Row("TID 编排", _tidMode);
        if (_dlcIndex.Visible) Row(_mode == PackMode.Dlc ? "DLC 起始编号" : "起始槽位", _dlcIndex);
        if (_dlcCount.Visible) Row("生成数量", _dlcCount);
        if (_dlcStride.Visible) Row("步长", _dlcStride);
        if (_tidSlots.Visible) Row("槽位列表", _tidSlots);
        if (_scanDir.Visible) Row("DLC 目录", _scanDir, _browseScan);
        if (_nameStyle.Visible) Row("命名格式", _nameStyle);
        if (isFwd)
        {
            if (isRom)
            {
                Row("核心路径", _raCore);
                Row("rom路径", _sdmcPath);
            }
            else
                Row("TF 卡路径", _sdmcPath);
            Row("性能预设", _forwarderPerf);
            Row("显示版本", _displayVersion);
            if (isRom)
                ToggleRow(S(40), ("全屏", _fwdFullscreen), ("截图", _fwdScreenshot), ("录像", _fwdVideo));
            else
                ToggleRow(S(40), ("截图", _fwdScreenshot), ("录像", _fwdVideo));
            // 复用参数行与日志区之间已有的空白显示当前档说明，不增加行高、不挤占开始按钮。
            _labels.Add(("预设说明", new Rect(rightX, ry, S(96), S(18))));
            _perfHintBounds = new Rect(rightX + S(96), ry, formW - S(96), S(44));
        }
        else
            _perfHintBounds = default;
        if (!isFwd)
        {
            if (_firmware.Visible) Row("系统版本", _firmware, _firmwareDrop, 40);
            Row("密钥世代", _gen, _genDrop, 40);
            ToggleRow(S(72), ("LZ4 压缩", _compress));
        }

        // 底部日志区与「开始打包」按钮排在所有参数行之后；窗口被缩小时自动下移，绝不覆盖输入框。
        // 左侧模式卡片、开始按钮与右侧 MOVIE 卡片共用同一底边，视觉齐平。
        int logH = S(150);
        int logY = Math.Max(y + S(20), Math.Max(height - S(190), ry + S(64)));
        int bottom = logY - S(10);
        _log.Bounds = new Rect(pad, logY, width - 2 * pad, logH);
        _progress.Bounds = new Rect(pad, logY + logH + S(10), width - 2 * pad, S(4));
        int runW = S(148);
        _runBtn.Bounds = new Rect(rightX + formW - runW, bottom - S(44), runW, S(44));

        int cardY = y + S(14);
        _modeCard = new Rect(leftX, cardY, leftW, Math.Max(S(150), bottom - cardY));

        int panelX = width - pad - panelW;
        int panelH = bottom - top;
        int cardGap = S(10);
        int cardH = Math.Max(S(120), (panelH - 2 * cardGap) / 3);
        _iconSlot.Bounds = new Rect(panelX, top, panelW, cardH);
        _logoSlot.Bounds = new Rect(panelX, top + cardH + cardGap, panelW, cardH);
        _startupSlot.Bounds = new Rect(panelX, top + 2 * (cardH + cardGap), panelW, cardH);
    }

    protected override void PaintWindow(Gfx g)
    {
        var p = Theme.P;
        g.Fill(new Rect(0, 0, ClientWidth, ClientHeight), p.Background);
        g.Text("SwitchNro2NspPack", new Rect(S(16), S(10), ClientWidth - S(300), S(40)), Fonts.Title, p.Text, TextFlags.VCenter);
        g.Fill(new Rect(0, S(54), ClientWidth, 1), p.Border);

        int pad = S(16), leftW = S(196);
        int leftX = pad;

        foreach (var (label, bounds) in _labels)
            g.Text(label, bounds, Fonts.Body, p.SubText, TextFlags.SingleLine | TextFlags.VCenter | TextFlags.NoPrefix);

        if (_perfHintBounds.W > 0)
            g.Text(ForwarderProfileDetails[ForwarderProfileIndex()], _perfHintBounds,
                Fonts.Small, p.SubText, TextFlags.WordBreak | TextFlags.NoPrefix);

        // 左侧模式说明卡片：位置与高度由 Layout 统一计算，只随模式切换更新文案。
        var card = _modeCard;
        g.FillRound(card, S(10), p.Surface);
        g.StrokeRound(card, S(10), p.Border);
        g.Text("当前模式", new Rect(card.X + S(14), card.Y + S(10), card.W - S(28), S(24)), Fonts.Strong, p.Text, TextFlags.VCenter);
        g.Fill(new Rect(card.X + S(14), card.Y + S(40), card.W - S(28), 1), p.Border);
        g.Text(ModeTitle(_mode), new Rect(card.X + S(14), card.Y + S(48), card.W - S(28), S(24)), Fonts.Body, p.Accent, TextFlags.VCenter);
        g.Text(ModeHint(_mode), new Rect(card.X + S(14), card.Y + S(78), card.W - S(28), card.H - S(90)), Fonts.Small, p.SubText, TextFlags.WordBreak | TextFlags.NoPrefix);

        // 进度条下方显示实时进度、速度与完成状态。
        if (_progressText.Length > 0)
            g.Text(_progressText, new Rect(pad, _progress.Bounds.Bottom + S(3), ClientWidth - 2 * pad, S(18)), Fonts.Small, p.SubText, TextFlags.VCenter | TextFlags.NoPrefix);
    }

    private static string ModeTitle(PackMode mode) => mode switch
    {
        PackMode.Base => "打包本体 BASE",
        PackMode.Update => "打包 UPD",
        PackMode.Dlc => "生成 DLC",
        PackMode.DlcUnlocker => "生成 DLC 解锁器",
        PackMode.RomFrontend => "全能模拟器 ROM 前端",
        _ => "插件前端生成",
    };

    private static string ModeHint(PackMode mode) => mode switch
    {
        PackMode.Base => "把解包好的游戏文件夹打包成游戏本体。",
        PackMode.Update => "只打包改动文件，生成可叠加在本体上的升级补丁。",
        PackMode.Dlc => "把 DLC 的 data 文件夹打包成可安装的扩展内容。",
        PackMode.Forwarder => "生成 hbloader 插件前端 NSP，直接启动 TF 卡上的原版 NRO；兼容自制游戏、模拟器与插件。",
        PackMode.RomFrontend => "为全能模拟器 ROM 生成前端 NSP：以 libretro 核心 NRO 直接启动，自动填核心路径 / rom路径，支持 .lpl 合集清单批量。",
        _ => "一键生成占位 DLC，解锁游戏内已包含的内容。",
    };

    private void OpenVersionMenu()
    {
        string[] choices =
        [
            "65536（1.0.1，首个更新）",
            "65792（1.0.2）",
            "66048（1.0.3）",
            "131072（1.1.0）",
            "196608（1.2.0）",
            "262144（1.3.0）",
            "327680（1.4.0）",
            "自定义（直接输入 ≥65536 的整数，如 65536）",
        ];
        var items = choices.Select(c => (c, '\0', (Action)(() =>
        {
            if (c.StartsWith("自定义", StringComparison.Ordinal)) return;
            string digits = new string(c.TakeWhile(char.IsDigit).ToArray());
            if (digits.Length > 0)
            {
                _version.Value = digits;
                string hint = c[c.IndexOf('（')..].Trim('（', '）');
                string ver = hint.Split('，')[0];
                if (_displayVersion.Value.Trim().Length == 0)
                    _displayVersion.Value = ver;
            }
        }))).ToArray();
        _ = new PopupList(this, _versionDrop.Bounds, items, -1);
    }

    private void OpenFirmwareMenu()
    {
        string[] choices =
        [
            "1.0.0", "4.0.0", "6.0.0", "9.1.0", "11.0.0", "12.0.0", "14.0.0",
            "16.0.0", "17.0.0", "18.1.0", "20.0.0", "23.5.0",
            "自定义（直接输入，如 19.0.0）",
        ];
        var items = choices.Select(c => (c, '\0', (Action)(() =>
        {
            if (!c.StartsWith("自定义", StringComparison.Ordinal))
                _firmware.Value = c;
        }))).ToArray();
        _ = new PopupList(this, _firmwareDrop.Bounds, items, Array.IndexOf(choices, _firmware.Value.Trim()));
    }

    private void OpenKeyGenMenu()
    {
        string[] choices =
        [
            "0x0 (1.0.0-2.3.0)", "0x1 (3.0.0)", "0x3 (4.0.0-4.1.0)",
            "0x7 (7.0.0-8.0.1)", "0x9 (9.0.0-9.0.1)", "0xA (9.1.0-12.0.3)",
            "0xC (13.0.0-13.2.1)", "0xD (14.0.0-14.1.2)", "0x10 (16.1.0-17.0.1)",
            "0x11 (18.0.0-18.1.0)", "自定义（输入 1-32 或 0xN，如 0xE）",
        ];
        var items = choices.Select(c => (c, '\0', (Action)(() =>
        {
            if (!c.StartsWith("自定义", StringComparison.Ordinal))
                _gen.Value = c;
        }))).ToArray();
        _ = new PopupList(this, _genDrop.Bounds, items, Array.IndexOf(choices, _gen.Value.Trim()));
    }

    private void ShowTidMenu(Rect anchor)
    {
        var items = new (string, char, Action)[]
        {
            ("从已选源目录读取 TID", '\0', LoadFromSource),
            ("读取 NSP 元数据…", '\0', InspectNsp),
        };
        _ = new PopupList(this, anchor, items);
    }

    public TimeSpan ProgressInterval => TimeSpan.FromMilliseconds(150);

    public void Message(UiLevel level, string text)
    {
        // GUI 日志只呈现关键结果：NCA 哈希、阶段细节等 Detail 级信息仅在 CLI 输出。
        if (level == UiLevel.Detail)
            return;
        string line = text.Trim();
        if (line.Length == 0)
            return;
        lock (_lock)
            _lines.Add(new LogLine(level, line));
        PostFromWorker();
    }

    public void Progress(ProgressSnapshot s)
    {
        string speed = s.BytesPerSecond >= 1048576
            ? $"{s.BytesPerSecond / 1048576:0.0} MB/s"
            : $"{s.BytesPerSecond / 1024:0.0} KB/s";
        string text = s.Total > 0
            ? $"{ProgressReporter.Plain(s.Label)}  {ProgressReporter.Format(s.Done)} / {ProgressReporter.Format(s.Total)}  ({s.Done * 100.0 / s.Total:0.0}%)  {speed}"
            : $"{ProgressReporter.Plain(s.Label)}  {ProgressReporter.Format(s.Done)}  {speed}";
        lock (_lock)
        {
            _fraction = s.Total > 0 ? Math.Clamp((double)s.Done / s.Total, 0, 1) : 0;
            _sliding = false;
            _progressDetail = text;
            _progressText = text;
        }
        PostFromWorker();
    }

    public void ProgressDone(string label, TimeSpan elapsed)
    {
        lock (_lock)
        {
            _fraction = 1;
            _sliding = false;
            string prefix = _progressDetail.Length > 0 ? _progressDetail + "  ·  " : "";
            _progressText = prefix + $"完成，用时 {ProgressReporter.FormatElapsed(elapsed)}";
        }
        PostFromWorker();
    }

    protected override void OnMessageFromWorker()
    {
        LogLine[] all;
        double fraction;
        bool sliding;
        string progressText;
        lock (_lock)
        {
            all = _lines.ToArray();
            fraction = _fraction;
            sliding = _sliding;
            progressText = _progressText;
        }
        _log.SetLines(all);
        _fraction = fraction;
        _sliding = sliding;
        _progressText = progressText;
        _progress.Fraction = fraction;
        _progress.Sliding = sliding;
        _progress.Visible = _running;
        _runBtn.Enabled = !_running;
        foreach (var b in _modeButtons)
            b.Enabled = !_running;
        Invalidate();
    }

    private void BrowseSource()
    {
        string cur = _source.Value.Trim();
        string? initialDir = File.Exists(cur) ? Path.GetDirectoryName(cur)
            : Directory.Exists(cur) ? cur : null;

        void PickFile(string title, string filter)
        {
            string? f = Pickers.File(Handle, title, filter, initialDir);
            if (f is not null)
            {
                _source.Value = f;
                LoadFromSource();
            }
        }
        void PickDir(string title)
        {
            string? d = Pickers.Folder(Handle, title, initialDir);
            if (d is not null)
            {
                _source.Value = d;
                LoadFromSource();
            }
        }

        if (_mode == PackMode.Forwarder)
        {
            _ = new PopupList(this, _browseSource.Bounds, new (string, char, Action)[]
            {
                ("选择 .nro 文件", '\0', () => PickFile("选择 .nro 文件", "Switch Homebrew NRO|*.nro|所有文件|*.*")),
                ("选择含 .nro 的文件夹", '\0', () => PickDir("选择含 .nro 的文件夹")),
            });
            return;
        }
        if (_mode == PackMode.RomFrontend)
        {
            var items = new (string, char, Action)[]
            {
                ("选择 .lpl 合集清单（推荐，自动带核心）", '\0', () => PickFile("选择 RetroArch .lpl 合集清单", "RetroArch 合集清单|*.lpl|所有文件|*.*")),
                ("选择单个 ROM 文件", '\0', () => PickFile("选择单个 ROM 文件", "ROM / 压缩包|*.zip;*.7z;*.nes;*.sfc;*.smc;*.gba;*.nds;*.md;*.gen;*.bin;*.cue;*.iso;*.chd;*.n64;*.z64|所有文件|*.*")),
                ("选择 ROM 文件夹（批量）", '\0', () => PickDir("选择 ROM 文件夹（批量生成）")),
            };
            _ = new PopupList(this, _browseSource.Bounds, items);
            return;
        }
        string title = _mode switch
        {
            PackMode.Dlc => "选择 DLC 的 data 目录（或包含 data 的父目录）",
            PackMode.Update => "选择含有 romfs\\exefs 的 UPD 更新资源文件夹",
            _ => "选择含有 romfs\\exefs 的游戏资源文件夹",
        };
        PickDir(title);
    }

    private void LoadFromSource()
    {
        string src = _source.Value.Trim();
        bool isMtpNro = src.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase)
            && src.EndsWith(".nro", StringComparison.OrdinalIgnoreCase);
        if (src.Length == 0 || (!Directory.Exists(src) && !File.Exists(src) && !isMtpNro))
        {
            _currentInfo = new FolderInfo(null, null, null, null, null, null, null);
            RefreshPreviews();
            return;
        }
        var info = AssetService.ReadFolderInfo(src, _mode);
        _currentInfo = info;
        if (_mode == PackMode.Forwarder)
        {
            bool isMtp = src.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase);
            string? nro = File.Exists(src) && src.EndsWith(".nro", StringComparison.OrdinalIgnoreCase)
                ? src : isMtp && src.EndsWith(".nro", StringComparison.OrdinalIgnoreCase)
                    ? src : Directory.Exists(src)
                        ? Directory.GetFiles(src, "*.nro", SearchOption.AllDirectories).FirstOrDefault() : null;
            if (nro is null)
                Message(UiLevel.Warning, "检查失败：未找到 .nro 文件。");
            else
            {
                Message(UiLevel.Success, "检查通过：发现 NRO " + Path.GetFileName(nro));
                _gameName.Value = Path.GetFileNameWithoutExtension(nro);
                _sdmcPath.Value = ForwarderBuilder.InferSdmcPath(nro);
                _baseId.Value = $"{ForwarderBuilder.RandomForwarderId():X16}";
                Message(UiLevel.Info, "已随机生成常用段 TID：" + _baseId.Value);
                if (isMtp)
                    Message(UiLevel.Info, "MTP 设备路径无法读取 NRO 内 ASET 图标/标题，可手动填写标题、发行商或替换图标。");
            }
        }
        if (_mode == PackMode.RomFrontend)
        {
            try
            {
                var entries = RetroArchFrontend.Collect(src, _raCore.Value.Trim(), null);
                var first = entries[0];
                Message(UiLevel.Success, $"检查通过：发现 {entries.Count} 个 ROM，首项 {first.Title} → {first.SdmcRomPath}（核心 {first.SdmcCorePath}）");
                if (entries.Count == 1)
                {
                    _gameName.Value = first.OutputStem;
                    _titleName.Value = first.Title;
                    _sdmcPath.Value = first.SdmcRomPath;
                    _raCore.Value = first.SdmcCorePath;
                }
                else
                {
                    _gameName.Value = (Path.GetFileName(src.TrimEnd('\\', '/')) + "_").Replace(' ', '_');
                    if (_raCore.Value.Trim().Length == 0)
                        _raCore.Value = first.SdmcCorePath;
                }
            }
            catch (Exception e)
            {
                Message(UiLevel.Warning, "检查失败：" + e.Message);
            }
        }
        if (info.TitleId is { } tid && _mode is not (PackMode.Forwarder or PackMode.RomFrontend or PackMode.Dlc))
        {
            _baseId.Value = $"{tid:X16}";
            _baseId.HasError = false;
            Message(UiLevel.Info, $"已从源目录读取本体 TitleID：{tid:x16}");
        }
        if (_mode == PackMode.Update && Directory.Exists(src))
        {
            bool noExefs = !File.Exists(Path.Combine(src, "exefs", "main.npdm"));
            _baseId.SetPlaceholder(noExefs
                ? "无 exefs：请手动填写本体 TitleID（末三位 000）"
                : "例如 01002460135A4000（本体 TID，末三位 000）");
            if (noExefs)
                Message(UiLevel.Info, "未检测到 exefs/main.npdm，将生成纯 RomFS 补丁；请在「本体 TitleID」栏手动填写本体 TID（末三位 000）。");
        }
        if (_mode is PackMode.Base or PackMode.Update or PackMode.Forwarder)
        {
            if (info.TitleName is { Length: > 0 } name)
            {
                _gameName.Value = name;
                _titleName.Value = name;
                Message(UiLevel.Info, $"已从 control.nacp 读取标题：{name}");
            }
            if (info.Publisher is { Length: > 0 } pub)
            {
                _publisher.Value = pub;
                Message(UiLevel.Info, $"已从 control.nacp 读取发行商：{pub}");
            }
            if (info.DisplayVersion is { Length: > 0 } ver)
                Message(UiLevel.Info, $"control.nacp 显示版本：{ver}");
        }
        else if (_mode == PackMode.Dlc)
        {
            _titleName.Value = "";
            _publisher.Value = "";
            Message(UiLevel.Info, "已选择 DLC data 目录；请在「DLC TID」栏填写完整 DLC TitleID。");
        }
        RefreshPreviews();
    }

    private void RefreshPreviews()
    {
        float w = S(140), h = Math.Max(S(60), _startupSlot.Bounds.H - S(68));
        _iconSlot.SetImage(_currentInfo.IconPath, (int)w, (int)h);
        _logoSlot.SetImage(_currentInfo.LogoPath, (int)w, (int)h);
        _startupSlot.SetImage(_currentInfo.StartupMoviePath, (int)w, (int)h);
    }

    private void ReplaceAsset(AssetKind kind)
    {
        string src = _source.Value.Trim();
        bool isForwarder = _mode is PackMode.Forwarder or PackMode.RomFrontend;
        if (!isForwarder && !Directory.Exists(src))
        {
            Message(UiLevel.Warning, "请先选择源目录，再替换图标 / LOGO / 启动动画。");
            return;
        }
        string title = kind switch
        {
            AssetKind.Icon => "选择游戏图标（JPG / PNG，将写入 control\\icon_*.dat）",
            AssetKind.Logo => "选择载入 LOGO（PNG / JPG，将写入 logo\\NintendoLogo.png）",
            _ => "选择启动动画（GIF，将写入 logo\\StartupMovie.gif）",
        };
        string filter = kind switch
        {
            AssetKind.Icon => "图片|*.jpg;*.jpeg;*.png;*.dat|所有文件|*.*",
            AssetKind.Logo => "图片|*.png;*.jpg;*.jpeg;*.gif|所有文件|*.*",
            _ => "GIF 动画|*.gif|图片|*.png;*.jpg;*.jpeg|所有文件|*.*",
        };
        string? initialDir = File.Exists(src) ? Path.GetDirectoryName(src)
            : Directory.Exists(src) ? src : null;
        string? file = Pickers.File(Handle, title, filter, initialDir);
        if (file is null)
            return;
        try
        {
            string msg = isForwarder
                ? AssetService.ReplaceForwarderAsset(src, kind, file)
                : AssetService.Replace(src, kind, file);
            Message(UiLevel.Success, msg);
            LoadFromSource();
        }
        catch (Exception e)
        {
            Message(UiLevel.Error, "替换失败：" + e.Message);
        }
    }

    /// <summary>填写完 TID 后即时提示是否符合 NS 规则，不改动用户输入。</summary>
    private void ValidateTitleIdField()
    {
        string text = _baseId.Value.Trim();
        if (text.Length == 0)
        {
            _baseId.HasError = false;
            return;
        }
        try
        {
            ulong id = PackService.ParseTitleId(text);
            if (PackService.ValidateTitleIdForMode(_mode, id) is { } error)
            {
                _baseId.HasError = true;
                Message(UiLevel.Warning, error);
            }
            else
            {
                _baseId.HasError = false;
                if (PackService.TitleIdAdvisory(id) is { } adv)
                    Message(UiLevel.Detail, adv);
            }
        }
        catch (Exception e)
        {
            // 输入未填完时只标红输入框，不往日志刷「TitleID 必须是 16 位…」。
            _baseId.HasError = true;
            Message(UiLevel.Detail, e.Message);
        }
    }

    private void DetectTitleId()
    {
        string src = _source.Value.Trim();
        FolderInfo? info = Directory.Exists(src) ? AssetService.ReadFolderInfo(src, _mode) : null;
        string text = _baseId.Value.Trim();
        ulong id;
        try
        {
            id = PackService.ParseTitleId(text.Length > 0 ? text : (info?.TitleId is { } t ? $"{t:x16}" : ""));
        }
        catch (Exception e)
        {
            _baseId.HasError = true;
            Message(UiLevel.Error, "TID 检测：" + e.Message);
            return;
        }
        var kind = PackService.ClassifyTitleId(id);
        if (_mode == PackMode.Dlc)
        {
            if (kind == TitleKind.Dlc)
                Message(UiLevel.Success, $"TID 检测通过：{id:x16}（DLC TID，关联本体 {PackService.BaseTitleIdOf(id):x16}）");
            else
            {
                _baseId.HasError = true;
                Message(UiLevel.Warning, $"检测到 {(kind == TitleKind.Update ? "UPD" : "本体")} 格式 TID，DLC 模式请填写完整 DLC TID，例如 {PackService.BaseTitleIdOf(id) | 0x1000UL:x16}");
                return;
            }
        }
        else if (kind != TitleKind.Base)
        {
            ulong corrected = PackService.BaseTitleIdOf(id);
            _baseId.Value = $"{corrected:X16}";
            id = corrected;
            Message(UiLevel.Warning, $"检测到 {(kind == TitleKind.Update ? "UPD" : "DLC")} 格式 TID，已自动修正为本体 TID：{id:x16}");
        }
        else
        {
            Message(UiLevel.Success, $"TID 检测通过：{id:x16}（本体 BASE 格式）");
        }
        _baseId.HasError = false;
        if (PackService.TitleIdAdvisory(id) is { } adv)
            Message(UiLevel.Info, adv);
        if (info?.TitleId is { } srcId && srcId != id)
            Message(UiLevel.Warning, $"注意：源目录内读取到的本体 TID 为 {srcId:x16}，与当前填写不一致");
    }

    private void BrowseOut()
    {
        string? dir = Pickers.Folder(Handle, "选择输出目录", _outDir.Value);
        if (dir is not null)
            _outDir.Value = dir;
    }

    private void BrowseScan()
    {
        string? dir = Pickers.Folder(Handle, "选择包含 DLC NSP/NSZ 的文件夹", _scanDir.Value);
        if (dir is null)
            return;
        _scanDir.Value = dir;
        try
        {
            ulong baseId = PackService.ParseTitleId(_baseId.Value);
            ulong[] ids = PackService.ScanDlcTitleIds(dir, baseId);
            Message(UiLevel.Info, $"已选择 DLC 扫描目录：{dir}（识别到 {ids.Length} 个本体 {baseId:x16} 的 DLC TID）");
            if (ids.Length > 0)
                Message(UiLevel.Info, "TID 预览：" + string.Join(", ", ids.Take(24).Select(x => $"{x:x16}")) + (ids.Length > 24 ? " …" : ""));
        }
        catch (Exception e)
        {
            Message(UiLevel.Warning, "已选择目录，TID 预览：" + e.Message);
        }
    }

    private void PickBaseProgram()
    {
        string? file = Pickers.File(Handle, "选择本体 Program NCA 或本体 NSP/XCI（用于 BKTR 增量合并）",
            "Switch 游戏|*.nsp;*.nsz;*.xci;*.xcz;*.nca|所有文件|*.*", Path.GetDirectoryName(_baseProgramNca.Value));
        if (file is not null)
        {
            _baseProgramNca.Value = file;
            Message(UiLevel.Info, "已选择本体文件，打包 UPD 时将只写入源目录中的变更文件，其余从本体引用（BKTR 间接补丁）。");
        }
    }

    private void PickKeys()
    {
        string? file = Pickers.File(Handle, "选择 prod.keys", "密钥文件|*.keys;*.txt;*.dat|所有文件|*.*", Path.GetDirectoryName(_keys.Value));
        if (file is not null)
            _keys.Value = file;
    }

    private void InspectNsp()
    {
        string? file = Pickers.File(Handle, "选择要读取的 NSP", "Switch 包|*.nsp;*.nsz;*.xci;*.xcz|所有文件|*.*");
        if (file is null)
            return;
        try
        {
            var lines = PackService.InspectNsp(file, _keys.Value);
            foreach (var line in lines)
                Message(UiLevel.Info, line);
            var baseLine = lines.FirstOrDefault(l => l.Contains("本体 BASE"));
            if (baseLine is not null)
            {
                int i = baseLine.IndexOf("TitleID ", StringComparison.Ordinal);
                if (i >= 0)
                {
                    string id = baseLine[(i + 8)..].Split(' ')[0].Trim();
                    if (id.Length == 16)
                    {
                        _baseId.Value = id.ToUpperInvariant();
                        _baseId.HasError = false;
                    }
                }
            }
            string stem = Path.GetFileNameWithoutExtension(file);
            int bracket = stem.IndexOf(" [", StringComparison.Ordinal);
            if (bracket > 0 && _mode is PackMode.Base or PackMode.Update)
                _gameName.Value = stem[..bracket];
        }
        catch (Exception e)
        {
            Message(UiLevel.Error, "读取失败：" + e.Message);
        }
    }

    private int ForwarderProfileIndex() => Math.Clamp(Array.IndexOf(ForwarderProfiles, _forwarderPerf.Value), 0, ForwarderProfiles.Length - 1);
    private int ForwarderProfileCores() => ForwarderProfileIndex() is 1 or 3 ? 4 : 3;
    private int ForwarderProfileBits() => ForwarderProfileIndex() >= 2 ? 39 : 36;
    private bool ForwarderProfileScreenshot() => true;
    private bool ForwarderProfileVideo() => true;

    private void ShowHelp() => new AboutWindow(this).ShowModalOver(this);

    private static string FirmwareText(uint v) => v == 0 ? "默认" : $"{v >> 26}.{(v >> 20) & 0x3F}.{(v >> 16) & 0xF}";

    private static string DescribeJob(PackJob job)
    {
        var parts = new List<string>();
        if (job.Mode == PackMode.Dlc)
            parts.Add($"DLC TID {job.BaseTitleId:x16} · 关联本体 {PackService.BaseTitleIdOf(job.BaseTitleId):x16}");
        else if (job.Mode is PackMode.Base or PackMode.Update or PackMode.DlcUnlocker)
            parts.Add($"本体 {job.BaseTitleId:x16}");
        if (job.Mode is PackMode.Base or PackMode.Update or PackMode.Dlc or PackMode.DlcUnlocker)
        {
            if (job.Mode is PackMode.Base or PackMode.Update)
                parts.Add($"系统 {FirmwareText(job.RequiredSystemVersion)}");
            parts.Add($"密钥 {FirmwareVersions.Describe(job.KeyGeneration)}");
        }
        if (job.Mode == PackMode.Update)
            parts.Add($"版本 v{job.TitleVersion}");
        if (job.Mode == PackMode.DlcUnlocker && (int)job.TidMode < TidModes.Length)
            parts.Add(TidModes[(int)job.TidMode]);
        return string.Join(" · ", parts);
    }

    private void StartPack()
    {
        if (_running)
            return;
        PackJob job;
        try
        {
            ulong baseId = 0;
            if (_mode == PackMode.RomFrontend)
                baseId = 0; // ROM 前端 TID 固定由 nextNroPath + nextArgv 哈希生成
            else if (_mode == PackMode.Forwarder)
                baseId = _baseId.Value.Trim().Length > 0 ? PackService.ParseTitleId(_baseId.Value) : 0;
            else
            {
                if (_mode == PackMode.Update
                    && _source.Value.Trim() is { Length: > 0 } src && Directory.Exists(src)
                    && !File.Exists(Path.Combine(src, "exefs", "main.npdm"))
                    && _baseId.Value.Trim().Length == 0)
                {
                    _baseId.HasError = true;
                    throw new ToolException("源目录无 exefs/main.npdm（纯 RomFS 补丁），请手动填写本体 TitleID（末三位 000）");
                }
                baseId = PackService.ParseTitleId(_baseId.Value);
                string? tidError = PackService.ValidateTitleIdForMode(_mode, baseId);
                if (tidError is not null)
                {
                    _baseId.HasError = true;
                    throw new ToolException(tidError);
                }
                _baseId.HasError = false;
            }
            bool editableMeta = _mode is PackMode.Base or PackMode.Forwarder or PackMode.RomFrontend;
            job = new PackJob(
                _mode,
                _keys.Value.Trim(),
                _source.Value.Trim(),
                _outDir.Value.Trim(),
                _gameName.Value.Trim(),
                baseId,
                uint.TryParse(_version.Value.Trim(), out uint v) ? v : 65536u,
                int.TryParse(_dlcIndex.Value.Trim(), out int di) ? di : 1,
                int.TryParse(_dlcCount.Value.Trim(), out int dc) ? dc : 1,
                PackService.ParseKeyGeneration(_gen.Value),
                PackService.ParseFirmware(_firmware.Value),
                _compress.On,
                editableMeta && _titleName.Value.Length > 0 ? _titleName.Value.Trim() : null,
                editableMeta && _publisher.Value.Length > 0 ? _publisher.Value.Trim() : null,
                (UnlockerNaming)Math.Clamp(Array.IndexOf(NameStyles, _nameStyle.Value), 0, NameStyles.Length - 1),
                CurrentTidMode(),
                int.TryParse(_dlcStride.Value.Trim(), out int st) ? st : 1,
                _tidSlots.Value.Trim(),
                _scanDir.Value.Trim(),
                _displayVersion.Value.Trim().Length > 0 ? _displayVersion.Value.Trim() : null,
                _sdmcPath.Value.Trim().Length > 0 ? _sdmcPath.Value.Trim() : null,
                _mode == PackMode.RomFrontend && _fwdFullscreen.On ? "--fullscreen" : null,
                ForwarderProfileCores(), ForwarderProfileBits(),
                _fwdScreenshot.On, _fwdVideo.On, false,
                null,
                _raCore.Value.Trim().Length > 0 ? _raCore.Value.Trim() : null,
                _mode == PackMode.Update && _baseProgramNca.Value.Trim().Length > 0 ? _baseProgramNca.Value.Trim() : null);
            if (job.OutputDir.Length == 0)
                throw new ToolException("请选择输出目录");
        }
        catch (Exception e)
        {
            Message(UiLevel.Error, "参数错误：" + e.Message);
            return;
        }

        Message(UiLevel.Heading, $"【开始 #{++_packSeq}】{ModeTitle(job.Mode)} · {DescribeJob(job)}");
        _running = true;
        _fraction = 0;
        _sliding = true;
        _progressDetail = "";
        _progressText = "正在准备…";
        _progress.Visible = true;
        _runBtn.Enabled = false;
        foreach (var b in _modeButtons)
            b.Enabled = false;
        Invalidate();

        _ = Task.Run(() =>
        {
            try
            {
                var outputs = PackService.Run(job);
                foreach (var path in outputs)
                    Message(UiLevel.Success, $"已生成：{path}");
                Message(UiLevel.Success, $"全部完成，共 {outputs.Count} 个文件。");
            }
            catch (Exception e)
            {
                Message(UiLevel.Error, $"打包失败（第 {_packSeq} 次任务，本次未生成文件）：" + e.Message);
            }
            finally
            {
                lock (_lock)
                {
                    _running = false;
                    _sliding = false;
                    _fraction = 0;
                    // 任务结束后隐藏进度条并清空状态：日志区已给出「全部完成，共 N 个文件」
                    // 或「打包失败」，底部再留一条满格进度条和「完成，用时 0 秒」属于误导性残留。
                    _progressDetail = "";
                    _progressText = "";
                }
                PostFromWorker();
            }
        });
    }
}
