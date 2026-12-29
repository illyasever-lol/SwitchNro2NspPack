using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SwitchNro2NspPack;

internal enum PackMode
{
    Base,
    Update,
    Dlc,
    DlcUnlocker,
    Forwarder,
    RomFrontend,
}

internal enum UnlockerNaming
{
    /// <summary>与社区 DLC 文件名一致：{前缀} [DLC][TID][v0].nsp</summary>
    StandardDlc,
    /// <summary>旧式社区解锁器：[DLC UNLOCK]{TID}.nsp</summary>
    LegacyUnlock,
    /// <summary>带 DLC 序号：{前缀} [TID][v0][DLC 序号].nsp</summary>
    IndexedDlc,
}

internal enum TitleKind
{
    Base,
    Update,
    Dlc,
}

internal enum UnlockerTidMode
{
    /// <summary>连续槽位：起始编号 + 1, +2, ...</summary>
    Sequential,
    /// <summary>等差槽位：起始编号 + 步长 × n（如太鼓达人 004, 007, 00A...）</summary>
    Stride,
    /// <summary>自定义十六进制槽位列表/范围（如 1C,4F,B5,B8 或 A,B,C,D 或 1001-100C）</summary>
    Custom,
    /// <summary>从 DLC 目录扫描文件名中的 DLC TID，逐个生成对应解锁器</summary>
    Scan,
}

internal sealed record PackJob(
    PackMode Mode,
    string KeysetPath,
    string? SourceFolder,
    string OutputDir,
    string GameName,
    ulong BaseTitleId,
    uint TitleVersion,
    int DlcIndex,
    int DlcCount,
    int KeyGeneration,
    uint RequiredSystemVersion,
    bool Compress,
    string? TitleName,
    string? Publisher,
    UnlockerNaming UnlockerNameStyle = UnlockerNaming.StandardDlc,
    UnlockerTidMode TidMode = UnlockerTidMode.Sequential,
    int DlcStride = 1,
    string? TidSlots = null,
    string? ScanFolder = null,
    string? DisplayVersion = null,
    string? SdmcPath = null,
    string? ForwarderArgs = null,
    int CpuCores = 3,
    int AddressSpaceBits = 36,
    bool Screenshot = true,
    bool VideoCapture = true,
    bool ProfileSelection = false,
    string? RetroArchNroPath = null,
    string? RetroArchCorePath = null,
    string? BaseProgramNca = null);

internal static class PackService
{

    public static string[] DetectKeys()
    {
        var candidates = new List<string>();
        string exeDir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? "";
        if (exeDir.Length > 0)
        {
            candidates.Add(Path.Combine(exeDir, "prod.keys"));
            candidates.Add(Path.Combine(exeDir, "keys.txt"));
        }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        candidates.Add(Path.Combine(home, ".switch", "prod.keys"));
        return candidates.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static ulong ParseTitleId(string text)
    {
        string s = text.Trim().Replace("0x", "", StringComparison.OrdinalIgnoreCase).Replace(" ", "");
        if (s.Length != 16 || !ulong.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong id)
            || id < Npdm.MinTitleId || id > Npdm.MaxTitleId)
            throw new ToolException("TitleID 必须是 16 位十六进制，例如 0100000000010000");
        return id;
    }

    /// <summary>
    /// NS TitleID 低 13 位规则：0x0000 = 本体，0x0800 = UPD，0x1000..0x1FFF = DLC（本体 + 0x1000 + 编号）。
    /// 例如 0100XXXXXXXX0000 / ...08000 / ...10001。
    /// </summary>
    public static TitleKind ClassifyTitleId(ulong id) => (id & 0x1FFFUL) switch
    {
        0x0000 => TitleKind.Base,
        0x0800 => TitleKind.Update,
        _ => TitleKind.Dlc,
    };

    /// <summary>去掉低 13 位的类型/编号标记，得到对应本体 TitleID。</summary>
    public static ulong BaseTitleIdOf(ulong id) => id & ~0x1FFFUL;

    /// <summary>校验用户填写的 TitleID 是否符合当前模式；返回 null 表示通过。
    /// DLC 模式直接填写完整 DLC TID（低 13 位 1000..1FFF），其余模式填写本体 TitleID（低 13 位 000）。</summary>
    public static string? ValidateTitleIdForMode(PackMode mode, ulong titleId)
    {
        if (titleId < Npdm.MinTitleId || titleId > Npdm.MaxTitleId)
            return "TitleID 超出有效范围（0100000000000000 - 0FFFFFFFFFFFFFFF）";
        if (mode == PackMode.Dlc)
        {
            if (ClassifyTitleId(titleId) != TitleKind.Dlc)
                return $"DLC 模式需填写完整 DLC TID（低 13 位 1000..1FFF），不能填本体/UPD TID；例如 {BaseTitleIdOf(titleId) | 0x1000UL:x16}";
            return null;
        }
        if ((titleId & 0x1FFFUL) != 0)
        {
            var kind = ClassifyTitleId(titleId);
            string label = kind == TitleKind.Update ? "UPD 更新" : "DLC";
            return $"当前填写的是 {label} 格式的 TID（{titleId:x16}），不能作为本体 TitleID；本体应填 {BaseTitleIdOf(titleId):x16}";
        }
        return null;
    }

    public static string? TitleIdAdvisory(ulong baseId) =>
        baseId >> 48 == 0x0100 ? null : $"提示：本体 TID 通常以 0100 开头，当前为 {baseId:x16}（部分自制包使用其他段，可继续使用）";

    public static uint ParseFirmware(string text)
    {
        string s = text.Trim();
        int cut = s.IndexOf(' ');
        if (cut > 0)
            s = s[..cut];
        string[] parts = s.Split('.');
        if (parts.Length is < 2 or > 3)
            throw new ToolException("系统版本格式应为 主版本.次版本.修订，例如 18.1.0");
        if (!byte.TryParse(parts[0], out byte major) || !byte.TryParse(parts[1], out byte minor))
            throw new ToolException("系统版本号无效，例如 18.1.0");
        byte micro = 0;
        if (parts.Length == 3 && !byte.TryParse(parts[2], out micro))
            throw new ToolException("系统版本号无效，例如 18.1.0");
        if (major > 63 || minor > 63 || micro > 15)
            throw new ToolException("系统版本超出 CNMT 位域范围（主/次 ≤ 63，修订 ≤ 15），例如 18.1.0");
        return ((uint)major << 26) | ((uint)minor << 20) | ((uint)micro << 16);
    }

    public static string FormatReq(uint required) => required == 0
        ? "1.0.0"
        : $"{required >> 26}.{(required >> 20) & 0x3F}.{(required >> 16) & 0xF}";

    /// <summary>把 CNMT 的 RequiredSystemVersion（主&lt;&lt;26 | 次&lt;&lt;20 | 修订&lt;&lt;16）换算为 NCA 头部 SDK 版本（主&lt;&lt;16 | 次&lt;&lt;8 | 修订）。</summary>
    public static uint SdkOfRequiredSystemVersion(uint required)
    {
        if (required == 0)
            return Options.SdkVersionDefault;
        uint major = required >> 26;
        uint minor = (required >> 20) & 0x3F;
        uint micro = (required >> 16) & 0xF;
        return Math.Max((major << 16) | (minor << 8) | micro, FirmwareVersions.MinSdkVersion);
    }

    /// <summary>解析下拉项（如 0xD (14.0.0-14.1.2)）、十六进制（0xD）或 1-32 的十进制自定义世代。
    /// 返回写入 NCA 头部的 1 起值；0xN 表示外部工具显示的主密钥版本（0 起），因此 +1。</summary>
    public static int ParseKeyGeneration(string text)
    {
        string s = text.Trim();
        if (s.Length == 0)
            return 1;
        if (FirmwareVersions.TryFromChoice(s, out int gen, out _))
            return gen;
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            && byte.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte rev)
            && rev < 32)
            return rev + 1;
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 32)
            return value;
        throw new ToolException("密钥世代无效，可下拉选择或输入 1-32 / 0x0-0x1F，例如 0xD");
    }

    public static ulong DlcTitleId(ulong baseId, int index) => baseId + 0x1000UL + (uint)index;

    /// <summary>
    /// 按编排规则生成批量解锁器所需的 DLC TitleID 列表。
    /// DLC TID = (本体 &amp; ~0x1FFF) | 0x1000 + 槽位（槽位 0x001..0xFFF），
    /// 实际发行可能是连续、等差或稀疏跳号（机战 30 / 怪物猎人崛起 / 七龙珠超宇宙2 等）。
    /// </summary>
    public static ulong[] BuildUnlockerTitleIds(PackJob job)
    {
        ulong aocBase = (job.BaseTitleId & ~0x1FFFUL) | 0x1000UL;
        var result = new List<ulong>();

        switch (job.TidMode)
        {
            case UnlockerTidMode.Custom:
            {
                string spec = job.TidSlots ?? "";
                foreach (string token in spec.Split((char[]?)[' ', ',', ';', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (token.Length == 16 && ulong.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong fullTid))
                    {
                        if (BaseTitleIdOf(fullTid) != job.BaseTitleId)
                            throw new ToolException($"完整 TID {token} 不属于本体 {job.BaseTitleId:x16}");
                        result.Add(fullTid);
                        continue;
                    }
                    int dash = token.IndexOf('-');
                    if (dash > 0)
                    {
                        int lo = ParseSlot(token[..dash]), hi = ParseSlot(token[(dash + 1)..]);
                        if (hi < lo)
                            throw new ToolException($"槽位范围起点大于终点：{token}");
                        for (int s = lo; s <= hi; s++)
                            result.Add(aocBase + (uint)s);
                    }
                    else
                    {
                        result.Add(aocBase + (uint)ParseSlot(token));
                    }
                }
                break;
            }
            case UnlockerTidMode.Scan:
            {
                string dir = job.ScanFolder ?? "";
                if (!Directory.Exists(dir))
                    throw new ToolException("扫描目录不存在：" + dir);
                result.AddRange(ScanDlcTitleIds(dir, job.BaseTitleId));
                if (result.Count == 0)
                    throw new ToolException($"在「{dir}」中没有找到属于本体 {job.BaseTitleId:x16} 的 DLC TID（需文件名含 [16位TID]）");
                break;
            }
            default:
            {
                int count = Math.Max(1, job.DlcCount);
                int stride = job.TidMode == UnlockerTidMode.Stride ? Math.Max(1, job.DlcStride) : 1;
                for (int i = 0; i < count; i++)
                {
                    long slot = (long)job.DlcIndex + (long)i * stride;
                    if (slot is < 1 or > 0xFFF)
                        throw new ToolException($"DLC 槽位 {slot:X} 超出范围 1-FFF，请调整起始编号、步长或数量");
                    result.Add(aocBase + (uint)slot);
                }
                break;
            }
        }

        ulong[] ids = result.Distinct().OrderBy(x => x).ToArray();
        if (ids.Length == 0)
            throw new ToolException("未解析出任何 DLC TID，请填写起始编号或槽位列表");
        if (ids.Length > 4096)
            throw new ToolException("单次最多生成 4096 个解锁器，请缩小范围");
        return ids;
    }

    /// <summary>递归扫描目录中 NSP/NSZ/XCI/XCZ 文件名方括号内的 16 位 TID，筛出归属该本体的 DLC TID。</summary>
    public static ulong[] ScanDlcTitleIds(string dir, ulong baseId)
    {
        if (!Directory.Exists(dir))
            return [];
        ulong aocBase = (baseId & ~0x1FFFUL) | 0x1000UL;
        var found = new SortedSet<ulong>();
        var rx = new Regex(@"\[([0-9A-Fa-f]{16})\]", RegexOptions.Compiled);
        foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is not (".nsp" or ".nsz" or ".xci" or ".xcz"))
                continue;
            foreach (Match m in rx.Matches(Path.GetFileName(file)))
            {
                ulong tid = ulong.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (ClassifyTitleId(tid) == TitleKind.Dlc
                    && BaseTitleIdOf(tid) == baseId
                    && tid >= aocBase && tid <= aocBase + 0xFFFUL)
                    found.Add(tid);
            }
        }
        return found.ToArray();
    }

    private static int ParseSlot(string token)
    {
        string s = token.Trim();
        string hex = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? s[2..] : s;
        if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int slot))
        {
            // 兼容直接写含类型位的低四位后缀，如 1001-100C / 101C。
            if (slot is >= 0x1000 and <= 0x1FFF)
                slot -= 0x1000;
            if (slot is >= 1 and <= 0xFFF)
                return slot;
        }
        throw new ToolException($"DLC 槽位无效：{token}（可填 1C、4F、B5、B8、A,B,C,D 或 1001-100C）");
    }

    public static string SafeName(string name)
    {
        var sb = new StringBuilder(name.Trim());
        foreach (char c in Path.GetInvalidFileNameChars())
            sb.Replace(c, '_');
        return sb.ToString().Length == 0 ? "SwitchPkg" : sb.ToString();
    }

    public static List<string> InspectNsp(string path, string keysPath)
    {
        if (!File.Exists(path))
            throw new ToolException($"文件不存在：{path}");
        var keyset = Keyset.Load(keysPath);
        using var set = TitleSet.Load([path], keyset);
        var lines = new List<string>();
        foreach (var s in set.Summarize())
        {
            string kind = s.Type switch
            {
                Cnmt.MetaApplication => "本体 BASE",
                Cnmt.MetaPatch => "更新 UPD",
                Cnmt.MetaAddOnContent => "DLC",
                _ => $"类型 0x{s.Type:x2}",
            };
            string ver = s.Type == Cnmt.MetaPatch ? $"v{s.Version} (65536 = 1.0.1)" : $"v{s.Version}";
            lines.Add($"{kind}  TitleID {s.TitleId:x16}  {ver}  {ProgressReporter.Format(s.Bytes)}");
            if (s.LinkedId != 0 && s.LinkedId != s.TitleId)
                lines.Add(s.Type == Cnmt.MetaApplication
                    ? $"  关联更新 PatchID：{s.LinkedId:x16}"
                    : $"  关联本体：{s.LinkedId:x16}");
            if (s.Name is { Length: > 0 })
                lines.Add($"  名称：{s.Name}");
        }
        foreach (var p in set.Problems)
            lines.Add($"提示：{p.Message}");
        return lines;
    }

    public static List<string> Run(PackJob job)
    {
        if (job.Mode is not (PackMode.Forwarder or PackMode.RomFrontend))
        {
            string? tidError = ValidateTitleIdForMode(job.Mode, job.BaseTitleId);
            if (tidError is not null)
            {
                if (job.Mode == PackMode.Update && job.SourceFolder is { } src
                    && Directory.Exists(src) && !File.Exists(Path.Combine(src, "exefs", "main.npdm")))
                    throw new ToolException("源目录无 exefs/main.npdm（纯 RomFS 补丁），请在「本体 TitleID」栏手动填写本体 TID（末三位 000）");
                throw new ToolException(tidError);
            }
        }
        if (!File.Exists(job.KeysetPath))
            throw new ToolException($"找不到密钥文件：{job.KeysetPath}");
        var keyset = Keyset.Load(job.KeysetPath);
        Directory.CreateDirectory(job.OutputDir);
        string name = SafeName(job.GameName.Length > 0 ? job.GameName : "SwitchPkg");
        var outputs = new List<string>();

        switch (job.Mode)
        {
            case PackMode.Base:
            case PackMode.Update:
            {
                var options = MakeOptions(job, keyset);
                string baseFolder = job.SourceFolder ?? throw new ToolException("请先选择解包目录（含 exefs / romfs / control）");
                string outPath = job.Mode == PackMode.Base
                    ? Path.Combine(job.OutputDir, $"{name} [{job.BaseTitleId:x16}][v0].nsp")
                    : Path.Combine(job.OutputDir, $"{name} [{(job.BaseTitleId | 0x800UL):x16}][v{job.TitleVersion}][Update].nsp");
                options.OutputPath = outPath;
                var builder = new Builder(options, keyset);
                if (job.Mode == PackMode.Base)
                    builder.Run();
                else
                {
                    if (job.TitleVersion < 0x10000)
                        throw new ToolException("UPD 的 TitleVersion 应至少为 65536 (0x10000)，高于本体版本");
                    builder.RunPatch(job.BaseTitleId, job.TitleVersion, outPath, job.RequiredSystemVersion);
                }
                outputs.Add(outPath);
                break;
            }
            case PackMode.Dlc:
            {
                var options = MakeOptions(job, keyset);
                string dataDir = ResolveDataDir(job);
                // DLC 模式由用户直接填写完整 DLC TID，不再按起始编号推导；关联本体 ID 由低 13 位剥离得到。
                ulong dlcId = job.BaseTitleId;
                ulong baseId = BaseTitleIdOf(dlcId);
                Ui.Detail($"正在打包 DLC：TID {dlcId:x16}，关联本体 {baseId:x16}，所需本体版本 1.0.0，密钥 {FirmwareVersions.Describe(job.KeyGeneration)}");
                string outPath = Path.Combine(job.OutputDir, $"{name} [{dlcId:x16}][v0][DLC].nsp");
                options.OutputPath = outPath;
                new Builder(options, keyset).RunDlcOnly(new Builder.DlcInput(dataDir, dlcId, baseId), outPath);
                outputs.Add(outPath);
                break;
            }
            case PackMode.DlcUnlocker:
            {
                var options = MakeOptions(job, keyset);
                string temp = AppPaths.NewTemp("switchpkg_unlock_");
                string dataDir = Path.Combine(temp, "data");
                Directory.CreateDirectory(dataDir);
                try
                {
                    File.WriteAllText(Path.Combine(dataDir, "dlc.txt"), "DLC UNLOCK\r\n", new UTF8Encoding(false));
                    ulong[] ids = BuildUnlockerTitleIds(job);
                    Ui.Detail($"正在打包 DLC 解锁器：本体 {job.BaseTitleId:x16}，共 {ids.Length} 个，所需本体版本 1.0.0，密钥 {FirmwareVersions.Describe(job.KeyGeneration)}");
                    foreach (ulong dlcId in ids)
                    {
                        int index = (int)(dlcId & 0xFFF);
                        string fileName = job.UnlockerNameStyle switch
                        {
                            UnlockerNaming.LegacyUnlock => $"[DLC UNLOCK]{dlcId:x16}.nsp",
                            UnlockerNaming.IndexedDlc => $"{name} [{dlcId:x16}][v0][DLC {index}].nsp",
                            _ => $"{name} [DLC][{dlcId:x16}][v0].nsp",
                        };
                        string outPath = Path.Combine(job.OutputDir, fileName);
                        new Builder(options, keyset).RunDlcOnly(new Builder.DlcInput(dataDir, dlcId, job.BaseTitleId), outPath);
                        outputs.Add(outPath);
                    }
                }
                finally
                {
                    try { Directory.Delete(temp, true); } catch { }
                }
                break;
            }
            case PackMode.Forwarder:
            {
                string src = job.SourceFolder ?? throw new ToolException("请先选择 .nro 文件或含 .nro 的文件夹");
                string nro;
                if (File.Exists(src) && src.EndsWith(".nro", StringComparison.OrdinalIgnoreCase))
                    nro = src;
                else if (src.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase)
                    && src.EndsWith(".nro", StringComparison.OrdinalIgnoreCase))
                {
                    // MTP 设备上的文件不是本地文件系统路径，无法读取 NRO 内 ASET；
                    // 但生成 forwarder 只需要路径，标题/图标可用界面手填项兜底。
                    nro = src;
                    Ui.Detail("检测到 MTP 设备路径：无法读取 NRO 内 ASET 图标/标题，仅按路径生成前端。");
                }
                else if (Directory.Exists(src))
                {
                    string[] nros = Directory.GetFiles(src, "*.nro", SearchOption.AllDirectories);
                    if (nros.Length == 0)
                        throw new ToolException($"「{src}」中没有 .nro 文件");
                    if (nros.Length > 1)
                        throw new ToolException($"「{src}」中有多个 .nro（{string.Join("、", nros.Select(Path.GetFileName))}），请只保留要生成快捷方式的一个");
                    nro = nros[0];
                }
                else
                    throw new ToolException($"找不到 NRO 或文件夹：{src}");

                string sdmcPath = !string.IsNullOrWhiteSpace(job.SdmcPath)
                    ? job.SdmcPath.Trim().Replace('\\', '/')
                    : ForwarderBuilder.InferSdmcPath(nro);
                if (!sdmcPath.StartsWith("sdmc:/", StringComparison.OrdinalIgnoreCase))
                {
                    sdmcPath = sdmcPath.TrimStart('/');
                    sdmcPath = "sdmc:/" + (sdmcPath.StartsWith("switch/", StringComparison.OrdinalIgnoreCase)
                        ? sdmcPath : "switch/" + sdmcPath);
                }
                string nextNroPath = ForwarderBuilder.QuoteArg(sdmcPath);
                string nextArgv = nextNroPath + (string.IsNullOrWhiteSpace(job.ForwarderArgs) ? "" : " " + job.ForwarderArgs.Trim());
                ulong tid = job.BaseTitleId != 0 ? job.BaseTitleId : ForwarderBuilder.RandomForwarderId();
                string outPath = Path.Combine(job.OutputDir, $"{SafeName(name)} [{tid:x16}][v0][Application].nsp");
                var fwd = new ForwarderJob(
                    nro, sdmcPath, job.ForwarderArgs, job.TitleName, job.Publisher, job.DisplayVersion,
                    tid, job.CpuCores, job.AddressSpaceBits,
                    job.Screenshot, job.VideoCapture, job.ProfileSelection, outPath, job.Compress, src);
                outputs.Add(ForwarderBuilder.Build(fwd, keyset));
                break;
            }
            case PackMode.RomFrontend:
            {
                string src = job.SourceFolder ?? throw new ToolException("请选择 .lpl 合集清单、ROM 文件或 ROM 目录");
                string? localCoresDir = FindLocalCoresDir(src);
                var entries = RetroArchFrontend.Collect(src, job.RetroArchCorePath, localCoresDir);
                if (!string.IsNullOrWhiteSpace(job.SdmcPath) && entries.Count == 1)
                    entries[0] = entries[0] with { SdmcRomPath = RetroArchFrontend.InferSdmcRomPath(job.SdmcPath) };
                Ui.Info($"全能模拟器 ROM 前端：共 {entries.Count} 个 ROM（以 libretro 核心 NRO 直接启动）");
                foreach (var entry in entries)
                {
                    string nextNroPath = RetroArchFrontend.NextNroPath(entry);
                    string quotedNro = ForwarderBuilder.QuoteArg(nextNroPath);
                    string args = RetroArchFrontend.BuildArgs(entry, job.ForwarderArgs);
                    string nextArgv = quotedNro + " " + args;
                    ulong tid = ForwarderBuilder.RandomForwarderId();
                    string? localCore = RetroArchFrontend.FindLocalNro(nextNroPath, src);
                    string stem = name.Length > 0 ? $"{name}_{entry.OutputStem}" : entry.OutputStem;
                    string outPath = Path.Combine(job.OutputDir, $"{SafeName(stem)} [{tid:x16}][v0][Application].nsp");
                    string title = entries.Count == 1 && !string.IsNullOrWhiteSpace(job.TitleName)
                        ? job.TitleName.Trim() : entry.Title;
                    var fwd = new ForwarderJob(
                        localCore ?? "", nextNroPath, args, title,
                        job.Publisher, job.DisplayVersion,
                        tid, job.CpuCores, job.AddressSpaceBits,
                        job.Screenshot, job.VideoCapture, job.ProfileSelection, outPath, job.Compress, src);
                    outputs.Add(ForwarderBuilder.Build(fwd, keyset));
                }
                break;
            }
        }
        return outputs;
    }

    private static string? FindLocalCoresDir(string source)
    {
        string? cur = File.Exists(source) ? Path.GetDirectoryName(Path.GetFullPath(source)) : Path.GetFullPath(source);
        while (!string.IsNullOrEmpty(cur))
        {
            string candidate = Path.Combine(cur, "retroarch", "cores");
            if (Directory.Exists(candidate))
                return candidate;
            cur = Path.GetDirectoryName(cur);
        }
        return null;
    }

    private static string ResolveDataDir(PackJob job)
    {
        string? dir = job.SourceFolder;
        if (dir is null || !Directory.Exists(dir))
            throw new ToolException("请先选择 DLC 的 data 目录");
        if (Directory.Exists(Path.Combine(dir, "data")))
            return Path.Combine(dir, "data");
        return dir;
    }

    private static Options MakeOptions(PackJob job, Keyset keyset)
    {
        // DLC / 解锁器按官方 AddOnContent 规范不设系统版本：CNMT 0x28 固定 0x00010000（本体 1.0.0 起），
        // 默认 SDK 取下限 11.0.0 避免所选 --fw 影响 DLC；但 Builder.WriteDlc 会按官方头覆盖
        // Data NCA=0x0A040000、Meta NCA=0x0D020000，且 ContentType 用 PublicData(5=Data)，
        // 否则经 hacBrewPackLZ 合并后 HOS 安装报 2005-0003 filesystem corrupted。
        bool isDlcMode = job.Mode is PackMode.Dlc or PackMode.DlcUnlocker;
        var o = new Options
        {
            KeysetPath = job.KeysetPath,
            ExefsDir = "",
            RomfsDir = "",
            ControlDir = "",
            LogoDir = "",
            KeyGeneration = Math.Clamp(job.KeyGeneration, 1, 21),
            RequiredSystemVersion = isDlcMode ? 0 : job.RequiredSystemVersion,
            SdkVersion = isDlcMode ? FirmwareVersions.MinSdkVersion : SdkOfRequiredSystemVersion(job.RequiredSystemVersion),
            Compress = job.Compress,
            TitleName = job.TitleName,
            TitlePublisher = job.Publisher,
            DisplayVersion = job.DisplayVersion,
            BaseProgramNca = job.BaseProgramNca,
            VerifyAfterBuild = false,
        };
        if (o.KeyGeneration > 1 && keyset.TryKeyAreaKeyApplication(o.KeyGeneration - 1) is null)
            throw new ToolException($"密钥文件缺少 key_area_key_application_{o.KeyGeneration - 1:x2}，请把密钥世代改为受支持的值");
        o.KeyAreaKey = keyset.TryKeyAreaKeyApplication(o.KeyGeneration - 1) ?? o.KeyAreaKey;

        if (job.Mode is PackMode.Base or PackMode.Update)
        {
            string root = job.SourceFolder ?? throw new ToolException("请先选择解包目录");
            string exefs = Path.Combine(root, "exefs");
            string control = Path.Combine(root, "control");
            string romfs = Path.Combine(root, "romfs");
            string logo = Path.Combine(root, "logo");
            string npdmPath = Path.Combine(exefs, "main.npdm");
            bool hasNpdm = File.Exists(npdmPath);
            if (job.Mode == PackMode.Base && !hasNpdm)
                throw new ToolException($"缺少 {npdmPath}，请先解包本体或更新 NSP");
            if (job.Mode == PackMode.Update && !hasNpdm)
            {
                o.NoExefs = true;
                Ui.Info("未检测到 exefs/main.npdm，将生成纯 RomFS 补丁（Program NCA 不含 ExeFS 段），本体 TID 使用填写值。");
            }
            if (!File.Exists(Path.Combine(control, "control.nacp")))
            {
                Directory.CreateDirectory(control);
                File.WriteAllBytes(Path.Combine(control, "control.nacp"), new byte[Nacp.Size]);
                o.TitleName ??= job.GameName;
                o.TitlePublisher ??= "Homebrew";
            }
            o.ExefsDir = exefs;
            o.ControlDir = control;
            o.RomfsDir = Directory.Exists(romfs) ? romfs : "";
            o.NoRomfs = !Directory.Exists(romfs);
            if (o.NoExefs && o.NoRomfs)
                throw new ToolException("纯 RomFS 补丁缺少 romfs 目录，请把改动文件放入源目录的 romfs 文件夹");
            o.LogoDir = Directory.Exists(logo) ? logo : "";
            o.NoLogo = !Directory.Exists(logo);
            string html = Path.Combine(root, "htmldoc");
            string legal = Path.Combine(root, "legalinfo");
            if (Directory.Exists(html) && Directory.EnumerateFiles(html, "*", SearchOption.AllDirectories).Any())
                o.HtmlDocDir = html;
            if (Directory.Exists(legal) && Directory.EnumerateFiles(legal, "*", SearchOption.AllDirectories).Any())
                o.LegalInfoDir = legal;
            o.TitleId = job.Mode == PackMode.Base ? job.BaseTitleId : job.BaseTitleId | 0x800UL;
            o.TitleVersion = job.Mode == PackMode.Base ? 0 : job.TitleVersion;
        }
        return o;
    }

}
