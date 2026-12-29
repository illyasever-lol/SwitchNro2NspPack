using System.Text.RegularExpressions;

namespace SwitchNro2NspPack;

internal enum AssetKind
{
    Icon,
    Logo,
    StartupMovie,
}

internal sealed record FolderInfo(
    ulong? TitleId,
    string? TitleName,
    string? Publisher,
    string? DisplayVersion,
    string? IconPath,
    string? LogoPath,
    string? StartupMoviePath);

/// <summary>读取解包目录的元数据与图标/Logo/启动动画，并提供替换写回。</summary>
internal static class AssetService
{
    private static readonly string[] IconLanguages =
    [
        "AmericanEnglish", "BritishEnglish", "CanadianFrench", "Dutch", "French",
        "German", "Italian", "Japanese", "Korean", "LatinAmericanSpanish",
        "Portuguese", "Russian", "SimplifiedChinese", "Spanish", "Taiwanese",
    ];

    private static readonly Regex TitleIdInName = new(@"(?<![0-9A-Fa-f])([01][0-9A-Fa-f]{15})(?![0-9A-Fa-f])", RegexOptions.Compiled);
    private static readonly Regex NumberedControl = new(@"^control[1-9][0-9]*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NumberedProgram = new(@"^program[1-9][0-9]*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Switch 图标上限 100 KB（官方规范）。</summary>
    public const int MaxIconBytes = 100 * 1024;

    /// <summary>如果用户直接选择了 control / controlN / programN/control 等子目录，向上回退到解包根目录。</summary>
    private static string NormalizeRoot(string path)
    {
        string root = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        for (int i = 0; i < 3; i++)
        {
            string leaf = Path.GetFileName(root);
            bool up = leaf.Equals("control", StringComparison.OrdinalIgnoreCase)
                || NumberedControl.IsMatch(leaf)
                || NumberedProgram.IsMatch(leaf)
                || leaf.Equals("logo", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("exefs", StringComparison.OrdinalIgnoreCase)
                || leaf.Equals("romfs", StringComparison.OrdinalIgnoreCase);
            if (!up)
                break;
            string? parent = Path.GetDirectoryName(root);
            if (string.IsNullOrEmpty(parent))
                break;
            root = parent;
        }
        return root;
    }

    /// <summary>收集根 control 与多 Program 目录的 controlN / programN/control，按编号自然序排列。</summary>
    private static List<string> ControlDirs(string root, bool createRoot)
    {
        var dirs = new List<string>();
        string main = Path.Combine(root, "control");
        if (createRoot || Directory.Exists(main))
        {
            Directory.CreateDirectory(main);
            dirs.Add(main);
        }
        if (!Directory.Exists(root))
            return dirs;
        var numbered = Directory.EnumerateDirectories(root)
            .Where(d => NumberedControl.IsMatch(Path.GetFileName(d)))
            .OrderBy(d => int.Parse(Path.GetFileName(d)[7..]))
            .ToList();
        dirs.AddRange(numbered);
        var nested = Directory.EnumerateDirectories(root)
            .Where(d => NumberedProgram.IsMatch(Path.GetFileName(d)))
            .OrderBy(d => int.Parse(Path.GetFileName(d)[7..]))
            .Select(d => Path.Combine(d, "control"))
            .Where(Directory.Exists);
        dirs.AddRange(nested);
        return dirs;
    }

    /// <summary>收集根 logo 与多 Program 目录的 programN/logo。</summary>
    private static List<string> LogoDirs(string root, bool createRoot)
    {
        var dirs = new List<string>();
        string main = Path.Combine(root, "logo");
        if (createRoot || Directory.Exists(main))
        {
            Directory.CreateDirectory(main);
            dirs.Add(main);
        }
        if (!Directory.Exists(root))
            return dirs;
        var nested = Directory.EnumerateDirectories(root)
            .Where(d => NumberedProgram.IsMatch(Path.GetFileName(d)))
            .OrderBy(d => int.Parse(Path.GetFileName(d)[7..]))
            .Select(d => Path.Combine(d, "logo"))
            .Where(Directory.Exists);
        dirs.AddRange(nested);
        return dirs;
    }

    /// <summary>从源目录（或文件名）读取本体 TitleID、标题、发行商以及素材路径。</summary>
    public static FolderInfo ReadFolderInfo(string path, PackMode mode)
    {
        if (mode is PackMode.Forwarder or PackMode.RomFrontend)
        {
            string? nro = File.Exists(path) && path.EndsWith(".nro", StringComparison.OrdinalIgnoreCase) ? path
                : Directory.Exists(path) ? Directory.GetFiles(path, "*.nro", SearchOption.AllDirectories).FirstOrDefault() : null;
            if (mode == PackMode.RomFrontend && nro is null)
            {
                string? cur = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) : Path.GetFullPath(path);
                while (!string.IsNullOrEmpty(cur) && nro is null)
                {
                    string cores = Path.Combine(cur, "retroarch", "cores");
                    if (Directory.Exists(cores))
                        nro = Directory.GetFiles(cores, "*_libretro_libnx.nro").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    cur = Path.GetDirectoryName(cur);
                }
            }
            if (nro is null)
                return new FolderInfo(null, null, null, null, null,
                    ExistingForwarderAsset(path, AssetKind.Logo),
                    ExistingForwarderAsset(path, AssetKind.StartupMovie));
            try
            {
                var assets = NroConverter.Read(nro);
                string? iconFile = null;
                if (assets.Icon is { Length: > 0 })
                {
                    string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(CacheIdentity(path))))[..12].ToLowerInvariant();
                    string asetIcon = Path.Combine(AppPaths.Root, $"fwd_aset_icon_{key}.jpg");
                    if (!File.Exists(asetIcon) || new FileInfo(asetIcon).Length != assets.Icon.Length)
                        File.WriteAllBytes(asetIcon, assets.Icon);
                    iconFile = ExistingForwarderAsset(path, AssetKind.Icon) ?? asetIcon;
                }
                return new FolderInfo(null, assets.TitleName, assets.Publisher, assets.Version, iconFile,
                    ExistingForwarderAsset(path, AssetKind.Logo),
                    ExistingForwarderAsset(path, AssetKind.StartupMovie));
            }
            catch
            {
                return new FolderInfo(null, null, null, null, null,
                    ExistingForwarderAsset(path, AssetKind.Logo),
                    ExistingForwarderAsset(path, AssetKind.StartupMovie));
            }
        }

        string? icon = null, logo = null, startup = null;
        string? title = null, publisher = null, displayVersion = null;
        ulong? tid = null;

        path = NormalizeRoot(path);
        if (Directory.Exists(path))
        {
            string control = Path.Combine(path, "control");
            string logoDir = Path.Combine(path, "logo");
            string nacpPath = Path.Combine(control, "control.nacp");
            if (File.Exists(nacpPath))
            {
                try
                {
                    byte[] nacp = File.ReadAllBytes(nacpPath);
                    var titles = Nacp.Titles(nacp);
                    title = titles.Select(t => t.Name).FirstOrDefault(n => n.Length > 0);
                    publisher = titles.Select(t => t.Publisher).FirstOrDefault(n => n.Length > 0);
                    displayVersion = Nacp.DisplayVersion(nacp);
                    // 本体 TID 也可从 NACP 的 AddOnContentBaseId - 0x1000 推出（0x3070）。
                    if (nacp.Length >= 0x3078)
                    {
                        ulong addonBase = BitConverter.ToUInt64(nacp, 0x3070);
                        if (addonBase >= 0x1000 && addonBase <= Npdm.MaxTitleId)
                            tid = PackService.BaseTitleIdOf(addonBase - 0x1000);
                    }
                }
                catch { }
            }
            string npdm = Path.Combine(path, "exefs", "main.npdm");
            if (File.Exists(npdm))
            {
                try
                {
                    ulong fromNpdm = Npdm.ReadTitleId(npdm);
                    if (fromNpdm >= Npdm.MinTitleId && fromNpdm <= Npdm.MaxTitleId)
                        tid = PackService.BaseTitleIdOf(fromNpdm);
                }
                catch { }
            }
            if (Directory.Exists(control))
            {
                icon = Directory.EnumerateFiles(control, "icon_*.dat")
                    .OrderByDescending(f => Path.GetFileName(f) == "icon_AmericanEnglish.dat")
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
            }
            if (Directory.Exists(logoDir))
            {
                logo = Directory.EnumerateFiles(logoDir, "*.png")
                    .OrderByDescending(f => Path.GetFileName(f).Equals("NintendoLogo.png", StringComparison.OrdinalIgnoreCase))
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                startup = Directory.EnumerateFiles(logoDir, "*.gif")
                    .OrderByDescending(f => Path.GetFileName(f).Equals("StartupMovie.gif", StringComparison.OrdinalIgnoreCase))
                    .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
            }
        }

        // 文件名 / 目录名里的 16 位 TID 作为回退（对 DLC 目录尤其重要）。
        if (tid is null)
        {
            string label = Directory.Exists(path) ? Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) : Path.GetFileNameWithoutExtension(path);
            foreach (string part in new[] { label, Directory.Exists(path) ? Path.GetFileName(Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? "") : "" })
            {
                var m = TitleIdInName.Match(part ?? "");
                if (m.Success && ulong.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out ulong found)
                    && found >= Npdm.MinTitleId && found <= Npdm.MaxTitleId)
                {
                    tid = PackService.BaseTitleIdOf(found);
                    break;
                }
            }
        }
        return new FolderInfo(tid, title, publisher, displayVersion, icon, logo, startup);
    }

    public static string? PathOf(FolderInfo info, AssetKind kind) => kind switch
    {
        AssetKind.Icon => info.IconPath,
        AssetKind.Logo => info.LogoPath,
        _ => info.StartupMoviePath,
    };

    /// <summary>把用户挑选的图片写入源目录对应位置，返回可用于日志的说明。</summary>
    public static string Replace(string sourceDir, AssetKind kind, string pickedFile)
    {
        sourceDir = NormalizeRoot(sourceDir);
        if (!Directory.Exists(sourceDir))
            throw new ToolException("请先选择源目录");
        if (!File.Exists(pickedFile))
            throw new ToolException("文件不存在：" + pickedFile);
        byte[] data = File.ReadAllBytes(pickedFile);
        if (!ImageCodec.Info(data, out int w, out int h, out string format))
            throw new ToolException($"无法识别图片（格式 {format}，{w}×{h}，{data.Length} 字节），请选择 JPG / PNG / GIF 文件");

        switch (kind)
        {
            case AssetKind.Icon:
            {
                // 多 Program NSP（如 ACA NEOGEO 精选集）每个 Program 都有独立 controlN，
                // 必须把全部 control 目录里的图标原位替换，否则安装后部分程序仍显示旧图标。
                var dirs = ControlDirs(sourceDir, createRoot: true);
                var perDir = new List<(string Dir, List<string> Files)>();
                foreach (string d in dirs)
                {
                    var files = Directory.EnumerateFiles(d, "icon_*.dat")
                        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
                    if (files.Count > 0)
                        perDir.Add((d, files));
                }
                string names;
                if (perDir.Count == 0)
                {
                    string control = Path.Combine(sourceDir, "control");
                    var files = IconLanguages.Select(l => Path.Combine(control, $"icon_{l}.dat")).ToList();
                    perDir.Add((control, files));
                    names = "（无，将按标准语言列表创建）";
                }
                else
                {
                    names = perDir.Count == 1
                        ? string.Join(", ", perDir[0].Files.Select(Path.GetFileName))
                        : string.Join("；", perDir.Select(p => $"{Path.GetRelativePath(sourceDir, p.Dir).Replace('\\', '/')}: {p.Files.Count} 个"));
                }

                byte[] bytes = BuildIcon(data, format, w, h, out int outSize, out int quality);
                int total = 0;
                foreach (var (_, files) in perDir)
                {
                    foreach (string t in files)
                    {
                        File.WriteAllBytes(t, bytes);
                        total++;
                    }
                }
                string sizeNote = outSize == 256 ? "256×256" : $"{outSize}×{outSize}（自动降分辨率以符合 100 KB 上限）";
                return $"已替换游戏图标：{sizeNote} JPEG q{quality}，{ProgressReporter.Format(bytes.Length)} ≤ 100 KB；" +
                       $"覆盖 {perDir.Count} 个 control 目录、共 {total} 个图标文件：{names}";
            }
            case AssetKind.Logo:
            {
                var dirs = LogoDirs(sourceDir, createRoot: true);
                byte[] bytes = format == "png" && w == 160 && h == 40
                    ? data : ImageCodec.Convert(data, "image/png", 160, 40);
                foreach (string d in dirs)
                    File.WriteAllBytes(Path.Combine(d, "NintendoLogo.png"), bytes);
                return $"已替换 Nintendo Logo（160×40 PNG → {dirs.Count} 个 logo/NintendoLogo.png）";
            }
            default:
            {
                var dirs = LogoDirs(sourceDir, createRoot: true);
                // GIF 直接复制以保留动画帧；其他格式取首帧并规范化为 256×80 GIF。
                byte[] bytes = format == "gif" && w == 256 && h == 80
                    ? data : ImageCodec.Convert(data, "image/gif", 256, 80);
                foreach (string d in dirs)
                    File.WriteAllBytes(Path.Combine(d, "StartupMovie.gif"), bytes);
                return $"已替换启动动画（256×80 GIF → {dirs.Count} 个 logo/StartupMovie.gif）";
            }
        }
    }

    /// <summary>前端模式的素材缓存身份：统一本地路径与 MTP 虚拟路径，避免 Path.GetFullPath 破坏 URI。</summary>
    public static string CacheIdentity(string sourcePath)
    {
        string s = sourcePath.Trim();
        if (!s.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase))
        {
            try { s = Path.GetFullPath(s); } catch { /* 保留原始输入 */ }
        }
        return s.Replace('\\', '/');
    }

    /// <summary>前端（NRO / ROM / MTP 源）图标、LOGO、启动动画的缓存文件路径。</summary>
    public static string ForwarderAssetPath(string sourcePath, AssetKind kind)
    {
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(CacheIdentity(sourcePath))))[..12].ToLowerInvariant();
        string name = kind switch
        {
            AssetKind.Icon => $"fwd_icon_{key}.jpg",
            AssetKind.Logo => $"fwd_logo_{key}.png",
            _ => $"fwd_movie_{key}.gif",
        };
        return Path.Combine(AppPaths.Root, name);
    }

    private static string? ExistingForwarderAsset(string sourcePath, AssetKind kind)
    {
        string path = ForwarderAssetPath(sourcePath, kind);
        return File.Exists(path) ? path : null;
    }

    /// <summary>前端图标：优先用户替换的缓存，其次 NRO ASET 内置图标。</summary>
    public static string? ForwarderIconPath(string sourcePath)
    {
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(CacheIdentity(sourcePath))))[..12].ToLowerInvariant();
        string custom = Path.Combine(AppPaths.Root, $"fwd_icon_{key}.jpg");
        if (File.Exists(custom))
            return custom;
        string aset = Path.Combine(AppPaths.Root, $"fwd_aset_icon_{key}.jpg");
        return File.Exists(aset) ? aset : null;
    }

    /// <summary>前端模式替换图标/LOGO/启动动画：写入程序目录缓存供预览与打包使用；目录源同时写回源目录。</summary>
    public static string ReplaceForwarderAsset(string sourcePath, AssetKind kind, string pickedFile)
    {
        if (!File.Exists(pickedFile))
            throw new ToolException("文件不存在：" + pickedFile);
        byte[] data = File.ReadAllBytes(pickedFile);
        if (!ImageCodec.Info(data, out int w, out int h, out string format))
            throw new ToolException($"无法识别图片（格式 {format}，{w}×{h}，{data.Length} 字节），请选择 JPG / PNG / GIF 文件");

        byte[] bytes;
        string label;
        if (kind == AssetKind.Icon)
        {
            bytes = BuildIcon(data, format, w, h, out int outSize, out int quality);
            label = $"已替换前端图标：{outSize}×{outSize} JPEG q{quality}，{ProgressReporter.Format(bytes.Length)} ≤ 100 KB";
        }
        else if (kind == AssetKind.Logo)
        {
            bytes = format == "png" && w == 160 && h == 40 ? data : ImageCodec.Convert(data, "image/png", 160, 40);
            label = "已替换载入 LOGO（160×40 PNG）";
        }
        else
        {
            bytes = format == "gif" && w == 256 && h == 80 ? data : ImageCodec.Convert(data, "image/gif", 256, 80);
            label = "已替换启动动画（256×80 GIF）";
        }

        File.WriteAllBytes(ForwarderAssetPath(sourcePath, kind), bytes);
        string dir = sourcePath.Trim();
        if (Directory.Exists(dir))
        {
            if (kind == AssetKind.Icon)
            {
                string control = Path.Combine(dir, "control");
                Directory.CreateDirectory(control);
                foreach (string lang in IconLanguages)
                    File.WriteAllBytes(Path.Combine(control, $"icon_{lang}.dat"), bytes);
            }
            else
            {
                string logoDir = Path.Combine(dir, "logo");
                Directory.CreateDirectory(logoDir);
                File.WriteAllBytes(Path.Combine(logoDir,
                    kind == AssetKind.Logo ? "NintendoLogo.png" : "StartupMovie.gif"), bytes);
            }
        }
        return label + "；已更新预览，打包前端时生效。";
    }

    /// <summary>生成 ≤100 KB 的 JPEG 图标：优先保 256×256 降质量，仍超限再逐级降分辨率。</summary>
    private static byte[] BuildIcon(byte[] data, string format, int w, int h, out int size, out int quality)
    {
        if (format == "jpeg" && w == 256 && h == 256 && data.Length <= MaxIconBytes)
        {
            size = 256;
            quality = 90;
            return data;
        }

        foreach (int q in new[] { 90, 80, 70, 60, 45, 30 })
        {
            byte[] candidate = ImageCodec.Convert(data, "image/jpeg", 256, 256, q);
            if (candidate.Length <= MaxIconBytes)
            {
                size = 256;
                quality = q;
                return candidate;
            }
        }
        foreach (int s in new[] { 224, 192, 160, 128, 96, 64 })
        {
            foreach (int q in new[] { 80, 60, 40 })
            {
                byte[] candidate = ImageCodec.Convert(data, "image/jpeg", s, s, q);
                if (candidate.Length <= MaxIconBytes)
                {
                    size = s;
                    quality = q;
                    return candidate;
                }
            }
        }
        byte[] last = ImageCodec.Convert(data, "image/jpeg", 64, 64, 20);
        if (last.Length > MaxIconBytes)
            throw new ToolException("无法把图标压到 100 KB 以内，请换一张更简单的图片");
        size = 64;
        quality = 20;
        return last;
    }
}
