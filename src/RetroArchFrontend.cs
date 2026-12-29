using System.Text.Json;

namespace SwitchNro2NspPack;

/// <summary>单个 ROM 的 RetroArch 前端配置项。</summary>
internal sealed record RomFrontendEntry(
    string Title,
    string SdmcRomPath,
    string SdmcCorePath,
    string OutputStem);

/// <summary>
/// 全能模拟器（RetroArch）ROM 前端配置：解析 .lpl 合集清单 / ROM 文件 / ROM 目录，
/// 推断 TF 卡上的 ROM 与 libretro 核心路径，供 hbloader forwarder 拼出 nextArgv。
/// 本机 RetroArch 典型布局：/switch/retroarch_switch.nro、/retroarch/cores/*_libretro_libnx.nro、/ROM/...
/// </summary>
internal static class RetroArchFrontend
{
    public const string DefaultCoreDir = "/retroarch/cores";
    public const string DefaultRomDir = "/roms";

    private static readonly HashSet<string> RomExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".nes", ".fds", ".sfc", ".smc", ".gba", ".gb", ".gbc",
        ".nds", ".md", ".gen", ".smd", ".psx", ".cue", ".bin", ".chd", ".pbp",
        ".n64", ".z64", ".v64", ".pce", ".sgx", ".gg", ".sms", ".a26", ".a52",
        ".a78", ".col", ".int", ".vc", ".ws", ".wsc", ".ngp", ".ngc", ".vb",
        ".dsk", ".adf", ".cube", ".iso", ".cso", ".xex", ".rom",
    };

    /// <summary>按 ROM 扩展名推荐 libretro 核心；找不到时返回核心目录让 RetroArch 自动选择。</summary>
    private static readonly Dictionary<string, string> CoreByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".zip"] = "fbneo_libretro_libnx.nro",
        [".7z"] = "fbneo_libretro_libnx.nro",
        [".rar"] = "fbneo_libretro_libnx.nro",
        [".nes"] = "fceumm_libretro_libnx.nro",
        [".fds"] = "fceumm_libretro_libnx.nro",
        [".sfc"] = "snes9x_libretro_libnx.nro",
        [".smc"] = "snes9x_libretro_libnx.nro",
        [".gba"] = "gpsp_libretro_libnx.nro",
        [".gb"] = "gambatte_libretro_libnx.nro",
        [".gbc"] = "gambatte_libretro_libnx.nro",
        [".nds"] = "desmume_libretro_libnx.nro",
        [".md"] = "genesis_plus_gx_libretro_libnx.nro",
        [".gen"] = "genesis_plus_gx_libretro_libnx.nro",
        [".smd"] = "genesis_plus_gx_libretro_libnx.nro",
        [".psx"] = "pcsx_rearmed_libretro_libnx.nro",
        [".cue"] = "pcsx_rearmed_libretro_libnx.nro",
        [".bin"] = "pcsx_rearmed_libretro_libnx.nro",
        [".chd"] = "pcsx_rearmed_libretro_libnx.nro",
        [".pbp"] = "pcsx_rearmed_libretro_libnx.nro",
        [".n64"] = "mupen64plus_next_libretro_libnx.nro",
        [".z64"] = "mupen64plus_next_libretro_libnx.nro",
        [".v64"] = "mupen64plus_next_libretro_libnx.nro",
        [".pce"] = "beetle_pce_fast_libretro_libnx.nro",
        [".sgx"] = "beetle_pce_fast_libretro_libnx.nro",
        [".gg"] = "gearsystem_libretro_libnx.nro",
        [".sms"] = "gearsystem_libretro_libnx.nro",
        [".a26"] = "stella_libretro_libnx.nro",
        [".ngp"] = "beehive_libretro_libnx.nro",
        [".ngc"] = "beehive_libretro_libnx.nro",
        [".vb"] = "mednafen_vb_libretro_libnx.nro",
    };

    /// <summary>
    /// 与 nsp-forwarder.n8.io/retroarch 的 normalizePath 一致：去盘符、反斜杠转 /、补前导 /。
    /// 生成时再加 sdmc: 前缀（如 sdmc:/retroarch/cores/core.nro、sdmc:/roms/rom_name.ext）。
    /// </summary>
    public static string NormalizeSdmcPath(string input)
    {
        string v = input.Trim().Replace('\\', '/');
        if (v.StartsWith("sdmc:", StringComparison.OrdinalIgnoreCase))
            v = v[5..];
        if (v.Length > 1 && v[1] == ':')
            v = v[2..];
        return v.StartsWith('/') ? v : "/" + v;
    }

    /// <summary>把本地路径或 .lpl 的 TF 卡路径规范化为 /roms/...（对应网站「Rom Path」）。</summary>
    public static string InferSdmcRomPath(string path)
    {
        string p = path.Replace('\\', '/').Trim();
        if (p.StartsWith("sdmc:", StringComparison.OrdinalIgnoreCase))
            p = NormalizeSdmcPath(p);
        if (p.StartsWith("/ROM/", StringComparison.OrdinalIgnoreCase))
            return DefaultRomDir + p[4..];
        if (p.StartsWith("/roms/", StringComparison.OrdinalIgnoreCase))
            return p;
        if (!p.Contains(':'))
            return NormalizeSdmcPath(p.StartsWith('/') ? p : DefaultRomDir + "/" + p);

        string full = Path.GetFullPath(p).Replace('\\', '/');
        string[] markers = ["/rom/", "/roms/", "/retroarch/"];
        foreach (string marker in markers)
        {
            int idx = full.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                string tail = full[(idx + marker.Length)..];
                return marker.Equals("/retroarch/", StringComparison.OrdinalIgnoreCase)
                    ? "/retroarch/" + tail : DefaultRomDir + "/" + tail;
            }
        }
        string? parent = Path.GetFileName(Path.GetDirectoryName(full) ?? "");
        string file = Path.GetFileName(full);
        return DefaultRomDir + "/" + (string.IsNullOrEmpty(parent) ? "" : parent + "/") + file;
    }

    /// <summary>
    /// 按扩展名推断核心 NRO 路径（/retroarch/cores/xxx_libretro_libnx.nro），
    /// 对应网站「Core Path」；coreOverride 非空时优先使用。
    /// </summary>
    public static string ResolveCore(string? coreOverride, string romPath, string? localCoresDir = null)
    {
        if (!string.IsNullOrWhiteSpace(coreOverride))
            return NormalizeSdmcPath(coreOverride);
        string ext = Path.GetExtension(romPath);
        if (CoreByExtension.TryGetValue(ext, out string? core))
        {
            if (localCoresDir is not null && Directory.Exists(localCoresDir)
                && !File.Exists(Path.Combine(localCoresDir, core)))
                return DefaultCoreDir; // 找不到推荐核心时交由用户填写
            return DefaultCoreDir + "/" + core;
        }
        return DefaultCoreDir;
    }

    /// <summary>从 RetroArch .lpl 合集清单读取条目（path / label / core_path）。</summary>
    public static List<RomFrontendEntry> LoadPlaylist(string lplPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(lplPath));
        var root = doc.RootElement;
        if (!root.TryGetProperty("items", out var items))
            throw new ToolException($"合集清单缺少 items：{lplPath}");

        var list = new List<RomFrontendEntry>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String)
                continue;
            string rom = p.GetString() ?? "";
            if (rom.Length == 0)
                continue;
            string label = item.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String
                ? l.GetString() ?? "" : "";
            string core = item.TryGetProperty("core_path", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() ?? "" : "";
            core = NormalizeSdmcPath(core);
            string sdmcRom = InferSdmcRomPath(rom);
            string stem = SafeStem(string.IsNullOrWhiteSpace(label)
                ? Path.GetFileNameWithoutExtension(sdmcRom)
                : label);
            list.Add(new RomFrontendEntry(
                string.IsNullOrWhiteSpace(label) ? Path.GetFileNameWithoutExtension(sdmcRom) : label.Trim(),
                sdmcRom,
                string.IsNullOrWhiteSpace(core) ? "" : core.Replace('\\', '/'),
                stem));
        }
        if (list.Count == 0)
            throw new ToolException($"合集清单中没有 ROM 条目：{lplPath}");
        return list;
    }

    /// <summary>收集 ROM 条目：.lpl 合集清单 → 批量；单个 ROM → 1 个；目录 → 递归批量。</summary>
    public static List<RomFrontendEntry> Collect(string source, string? coreOverride, string? localCoresDir = null)
    {
        coreOverride = coreOverride?.Trim();
        if (File.Exists(source) && source.EndsWith(".lpl", StringComparison.OrdinalIgnoreCase))
        {
            var items = LoadPlaylist(source);
            return coreOverride is { Length: > 0 }
                ? items.Select(e => e with { SdmcCorePath = coreOverride }).ToList()
                : items;
        }
        if (File.Exists(source))
        {
            string sdmcRom = InferSdmcRomPath(source);
            string stem = SafeStem(Path.GetFileNameWithoutExtension(source));
            return [new RomFrontendEntry(stem, sdmcRom, ResolveCore(coreOverride, sdmcRom, localCoresDir), stem)];
        }
        if (Directory.Exists(source))
        {
            var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories)
                .Where(f => RomExtensions.Contains(Path.GetExtension(f)))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (files.Length == 0)
                throw new ToolException($"「{source}」中未找到常见格式的 ROM 文件（可单选 .lpl 合集清单）");
            return files.Select(f =>
            {
                string sdmcRom = InferSdmcRomPath(f);
                string stem = SafeStem(Path.GetFileNameWithoutExtension(f));
                return new RomFrontendEntry(stem, sdmcRom, ResolveCore(coreOverride, sdmcRom, localCoresDir), stem);
            }).ToList();
        }
        throw new ToolException($"找不到 ROM / 合集清单 / 目录：{source}");
    }

    /// <summary>根据 TF 卡路径推断本地 NRO（核心或模拟器，用于读取 ASET 图标与版本号），找不到返回 null。</summary>
    public static string? FindLocalNro(string sdmcNroPath, string source)
    {
        string rel = NormalizeSdmcPath(sdmcNroPath).TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
        if (rel.Length == 0)
            return null;

        var roots = new List<string>();
        if (File.Exists(source)) roots.Add(Path.GetDirectoryName(Path.GetFullPath(source)) ?? "");
        else if (Directory.Exists(source)) roots.Add(Path.GetFullPath(source));
        roots.Add(AppContext.BaseDirectory);
        string? cur = roots[0];
        while (!string.IsNullOrEmpty(cur))
        {
            roots.Add(cur);
            cur = Path.GetDirectoryName(cur);
        }
        foreach (string root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string candidate = Path.Combine(root, rel);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    /// <summary>nextNroPath：直接以 libretro 核心 NRO 作为启动目标（对齐 nsp-forwarder.n8.io/retroarch）。</summary>
    public static string NextNroPath(RomFrontendEntry entry) => "sdmc:" + NormalizeSdmcPath(entry.SdmcCorePath);

    /// <summary>nextArgv 中除 argv[0] 外的参数：ROM 路径 + 可选附加参数。</summary>
    public static string BuildArgs(RomFrontendEntry entry, string? extraArgs)
    {
        string args = ForwarderBuilder.QuoteArg("sdmc:" + NormalizeSdmcPath(entry.SdmcRomPath));
        if (!string.IsNullOrWhiteSpace(extraArgs))
            args += " " + extraArgs.Trim();
        return args;
    }

    public static string BuildArgv(RomFrontendEntry entry, string? extraArgs)
        => ForwarderBuilder.QuoteArg(NextNroPath(entry)) + " " + BuildArgs(entry, extraArgs);

    private static string SafeStem(string name)
    {
        char[] bad = Path.GetInvalidFileNameChars();
        var chars = name.Trim().Select(c => bad.Contains(c) || c is '[' or ']' ? '_' : c).ToArray();
        return new string(chars).Trim('_', '.');
    }
}
