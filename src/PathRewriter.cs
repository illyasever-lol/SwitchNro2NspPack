using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace SwitchNro2NspPack;

/// <summary>
/// NRO / 配置文件里的路径检查与改写。
/// 自制移植（Xbox360 / Wine）常在 NRO 里写死 TF 卡路径或打包时的本机绝对路径：
/// 装成 NSP 后游戏数据实际在 romfs:/，解包到 TF 卡后目录名又会变，必须按目标改写或按内部路径命名。
/// 二进制补丁优先「等长或更短 + NUL 补齐」；若目标路径更长，则把字符串重定位到 .ro/.data 的空 NUL 区，
/// 并修正 .text 中引用它的 AArch64 ADRP+ADD 指令，绝不移动任何段或破坏指针布局。
/// </summary>
internal static class PathRewriter
{
    internal enum Target { Nsp, SdCard }

    internal sealed record Hit(int Offset, int Length, string Text);

    internal sealed record Result(byte[] Data, List<string> Changes, string? ExpectedFolder, string? ExpectedNroName)
    {
        public List<Hit> Hits { get; init; } = [];
    }

    /// <summary>NRO 由 hbloader 加载时的固定基址，ADRP+ADD 计算绝对地址用。</summary>
    private const long NroBaseVa = 0x7100000000L;

    private readonly record struct RefSite(int Adrp, int Add, int AdrpRd, int AddRd);

    private static readonly Regex WinAbs =
        new(@"^[A-Za-z]:[\\/][A-Za-z0-9_ .()+\-,@#]{2,}", RegexOptions.Compiled);

    private static readonly Regex SwitchNro =
        new(@"^/?(sdmc:/)?switch/([A-Za-z0-9_.\-]+)/([A-Za-z0-9_.\-]+\.nro)$", RegexOptions.Compiled);

    private static readonly Regex SdmcSwitch =
        new(@"^sdmc:/switch/?([A-Za-z0-9_.\-]*)$", RegexOptions.Compiled);

    private static readonly Regex SdmcSwitchSub =
        new(@"^sdmc:/switch/([A-Za-z0-9_.\-]+)/[A-Za-z0-9_./\-]+$", RegexOptions.Compiled);

    private static readonly Regex RomfsPath =
        new(@"^romfs:/[A-Za-z0-9_./\-]*$", RegexOptions.Compiled);

    private static readonly Regex BareRomfs =
        new(@"^romfs:$", RegexOptions.Compiled);

    /// <summary>扫描 NRO 里所有 NUL 结尾的候选路径字符串。limit 用于排除 ASET 及其内嵌 RomFS，避免误改资源文件。</summary>
    public static List<Hit> Scan(byte[] data, int? limit = null)
    {
        int endLimit = limit is { } l ? Math.Min(l, data.Length) : data.Length;
        var hits = new List<Hit>();
        for (int i = 0; i < endLimit; i++)
        {
            if (data[i] != 0)
                continue;
            int start = i + 1;
            int end = start;
            while (end < endLimit && data[end] != 0)
            {
                byte b = data[end];
                if (b < 0x20 || b > 0x7E)
                    break;
                end++;
            }
            int len = end - start;
            if (len < 6 || len > 260 || end >= endLimit)
                continue;
            string s = Encoding.ASCII.GetString(data, start, len);
            if (LooksLikePath(s))
                hits.Add(new Hit(start, len, s));
            i = end - 1; // for 循环的 i++ 会落到 end（NUL），下一轮从 end+1 开始，避免漏掉紧邻的下一串
        }
        return hits;
    }

    private static readonly Regex SourceFile =
        new(@"\.(cpp|cxx|cc|c|h|hpp|hh|rs|py|sh|asm|s)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool LooksLikePath(string s)
    {
        // 编译期 __FILE__ 源码路径只是日志标签，不参与运行时文件访问，不改写以免污染调试信息。
        if (SourceFile.IsMatch(s))
            return false;
        if (WinAbs.IsMatch(s) && s.IndexOfAny(['\\', '/'], 3) >= 0)
            return true;
        if (SwitchNro.IsMatch(s) || SdmcSwitch.IsMatch(s) || SdmcSwitchSub.IsMatch(s)
            || RomfsPath.IsMatch(s) || BareRomfs.IsMatch(s))
            return true;
        return false;
    }

    /// <summary>按目标改写 NRO 内部路径，并返回发现/修改清单。</summary>
    public static Result RewriteNro(byte[] data, Target target, string? stem, string? stripRomPrefix = null)
    {
        byte[] copy = (byte[])data.Clone();
        int bodyLimit = BodyLimit(copy);
        var hits = Scan(copy, bodyLimit);
        var changes = new List<string>();
        var (expectedFolder, expectedNro) = DetectExpected(copy, bodyLimit);
        string safeStem = stem is { Length: > 0 } ? stem : "Game";

        var (textSize, roOff, roSize, dataOff, dataSize) = Segments(copy);
        var refs = CollectRefs(copy, textSize);
        var reserved = new List<(int Start, int End)>();

        // 第一遍只决定每条命中要改成什么，并预留其原始字符串+NUL 填充区，避免重定位时踩到别人的填充区。
        var plan = new List<(Hit Hit, string Replacement)>();
        foreach (var hit in hits)
        {
            int avail = Available(copy, hit);
            string? replacement = Decide(hit, target, safeStem, stripRomPrefix);
            if (replacement is null)
                continue;
            reserved.Add((hit.Offset, hit.Offset + avail));
            plan.Add((hit, replacement));
        }

        foreach (var (hit, replacement) in plan)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(replacement);
            int avail = Available(copy, hit);
            // 必须保留结尾 NUL 终止符，否则会与后一个字符串粘连。
            if (bytes.Length + 1 <= avail)
            {
                Array.Clear(copy, hit.Offset, avail);
                bytes.CopyTo(copy, hit.Offset);
                changes.Add($"{hit.Text}  →  {replacement}");
                continue;
            }

            // 原地放不下：只有当 .text 中存在指向该字符串的 ADRP+ADD 引用时，才能安全重定位并修正代码。
            long va = NroBaseVa + hit.Offset;
            if (target == Target.SdCard && refs.TryGetValue(va, out var sites) && sites.Count > 0)
            {
                int pocket = FindPocket(copy, bytes.Length + 1, roOff, roSize, dataOff, dataSize, reserved, refs.Keys);
                if (pocket >= 0)
                {
                    reserved.Add((pocket, pocket + bytes.Length + 2));
                    Array.Clear(copy, pocket, bytes.Length + 2);
                    bytes.CopyTo(copy, pocket);
                    foreach (var site in sites)
                        PatchRef(copy, site, NroBaseVa + pocket);
                    // 原字符串已无代码引用，清空它，避免 NRO 里残留 romfs:/ 字样误导后续检查。
                    Array.Clear(copy, hit.Offset, hit.Length);
                    changes.Add($"{hit.Text}  →  {replacement}（重定位至 0x{pocket:X}，修正 {sites.Count} 处代码引用）");
                    continue;
                }
            }

            // 裸 "romfs:" 等无代码引用的遗留字符串，等长改成 "sdmc:/" 避免卡上出现 romfs 语义。
            if (hit.Text == "romfs:" && "sdmc:/".Length <= avail)
            {
                Array.Clear(copy, hit.Offset, avail);
                "sdmc:/"u8.CopyTo(copy.AsSpan(hit.Offset));
                changes.Add("romfs:  →  sdmc:/（无代码引用，等长替换）");
            }
        }

        return new Result(copy, changes, expectedFolder, expectedNro) { Hits = hits };
    }

    /// <summary>NRO 主体大小（0x18 = ASET 起始偏移），排除 ASET 与内嵌 RomFS。</summary>
    private static int BodyLimit(byte[] data)
    {
        if (data.Length < 0x80 || !data.AsSpan(0x10, 4).SequenceEqual("NRO0"u8))
            return data.Length;
        uint size = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(0x18));
        return size is > 0 && size <= data.Length ? (int)size : data.Length;
    }

    /// <summary>读取 NRO 自身写死的 /switch/&lt;目录&gt;/&lt;名称&gt;.nro 路径要求。</summary>
    public static (string? Folder, string? NroName) DetectExpected(byte[] data, int? limit = null)
    {
        foreach (var hit in Scan(data, limit ?? BodyLimit(data)))
            if (SwitchNro.Match(hit.Text) is { Success: true } m)
                return (m.Groups[2].Value, m.Groups[3].Value);
        return (null, null);
    }

    private static string? Decide(Hit hit, Target target, string safeStem, string? stripRomPrefix)
    {
        string s = hit.Text;
        if (WinAbs.IsMatch(s))
        {
            // 打包机本机绝对路径（如 G:\新建文件夹\…、D:\PortGame\…）在 Switch 上不存在。
            return target == Target.Nsp ? "romfs:/" : $"sdmc:/switch/{safeStem}/";
        }
        if (SwitchNro.IsMatch(s))
        {
            if (target == Target.Nsp)
                return "romfs:/main"; // 安装为 NSP 后主程序是 romfs 内的 main
            // 原地放不下时交给重定位流程（若 .text 有代码引用则安全重定向）
            return $"sdmc:/switch/{safeStem}/{safeStem}.nro";
        }
        if (SdmcSwitch.IsMatch(s) && s == "sdmc:/switch/")
            return target == Target.Nsp ? "romfs:/" : null;
        if (SdmcSwitchSub.IsMatch(s) && target == Target.Nsp)
        {
            // 从 TF 卡平铺目录重打包：sdmc:/switch/<目录>/data → romfs:/<目录>/data，
            // 与 PackService 把同级资源收进 romfs/<目录>/ 的布局一致。
            return "romfs:/" + s["sdmc:/switch/".Length..];
        }
        if (RomfsPath.IsMatch(s) && target == Target.SdCard)
        {
            // 裸 "romfs:/" 是移植版拼目录名的根路径，还原为 "sdmc:/switch/"；
            // 带子路径的 "romfs:/xxx" 补上输出目录名，使其与 TF 卡同级资源对齐。
            // 若解包时剥掉了 RomFS 的单一顶层目录（本工具重打包时加的 <目录>/ 层），路径也要同步剥掉，避免多一层目录。
            if (stripRomPrefix is { Length: > 0 }
                && s.StartsWith("romfs:/" + stripRomPrefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                return "sdmc:/switch/" + safeStem + "/" + s[("romfs:/" + stripRomPrefix + "/").Length..];
            }
            return s == "romfs:/"
                ? "sdmc:/switch/"
                : "sdmc:/switch/" + safeStem + "/" + s["romfs:/".Length..];
        }
        if (BareRomfs.IsMatch(s) && target == Target.SdCard)
            return "sdmc:/switch/" + safeStem;
        return null;
    }

    private static int Available(byte[] copy, Hit hit)
    {
        int avail = hit.Length;
        while (hit.Offset + avail < copy.Length && copy[hit.Offset + avail] == 0)
            avail++;
        return avail;
    }

    private static (int TextSize, int RoOff, int RoSize, int DataOff, int DataSize) Segments(byte[] d)
    {
        if (d.Length < 0x80 || !d.AsSpan(0x10, 4).SequenceEqual("NRO0"u8))
            return (d.Length, 0, d.Length, 0, 0);
        uint tSize = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x24));
        uint roOff = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x28));
        uint roSize = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x2C));
        uint dataOff = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x30));
        uint dataSize = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x34));
        return ((int)Math.Min(tSize, d.Length), (int)Math.Min(roOff, d.Length),
            (int)Math.Min(roSize, Math.Max(0, d.Length - roOff)),
            (int)Math.Min(dataOff, d.Length), (int)Math.Min(dataSize, Math.Max(0, d.Length - dataOff)));
    }

    /// <summary>枚举 .text 中 ADRP + ADD(imm) 指令对计算出的目标 VA，定位每个字符串的代码引用。</summary>
    private static Dictionary<long, List<RefSite>> CollectRefs(byte[] d, int textSize)
    {
        var map = new Dictionary<long, List<RefSite>>();
        for (int o = 0; o + 8 <= textSize; o += 4)
        {
            uint w = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o));
            if ((w & 0x9F000000u) != 0x90000000u) // ADRP
                continue;
            int adrpRd = (int)(w & 31);
            long imm = SignExtend((((w >> 5) & 0x7FFFF) << 2) | ((w >> 29) & 3), 21);
            long page = NroBaseVa + (o & ~0xFFF) + (imm << 12);
            // ADRP 与 ADD 通常相邻，少数编译器会插入 1 条无关指令。
            for (int k = 1; k <= 2 && o + 4 * k + 4 <= textSize; k++)
            {
                int p = o + 4 * k;
                uint w2 = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p));
                if ((w2 & 0xFF000000u) != 0x91000000u) // ADD Xd, Xn, #imm
                    continue;
                if ((int)((w2 >> 5) & 31) != adrpRd)
                    continue;
                int addRd = (int)(w2 & 31);
                long add = ((w2 >> 10) & 0xFFF) << (((w2 >> 22) & 1) != 0 ? 12 : 0);
                long target = page + add;
                if (target < NroBaseVa || target > NroBaseVa + d.Length)
                    continue;
                if (!map.TryGetValue(target, out var list))
                    map[target] = list = [];
                list.Add(new RefSite(o, p, adrpRd, addRd));
            }
        }
        return map;
    }

    private static void PatchRef(byte[] d, RefSite site, long targetVa)
    {
        long pcPage = NroBaseVa + (site.Adrp & ~0xFFF);
        long targetPage = targetVa & ~0xFFF;
        long imm = (targetPage - pcPage) >> 12;
        if (imm < -(1 << 20) || imm >= (1 << 20))
            throw new ToolException("路径重定位超出 ADRP 可寻址范围");
        uint adrp = 0x90000000u | ((uint)(imm & 3) << 29) | ((uint)((imm >> 2) & 0x7FFFF) << 5) | (uint)site.AdrpRd;
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(site.Adrp), adrp);
        uint delta = (uint)(targetVa - targetPage); // 恒 < 0x1000，用 shift=0 的 ADD 即可表示
        uint add = 0x91000000u | (delta << 10) | ((uint)site.AdrpRd << 5) | (uint)site.AddRd;
        BinaryPrimitives.WriteUInt32LittleEndian(d.AsSpan(site.Add), add);
    }

    private static int FindPocket(byte[] d, int need, int roOff, int roSize, int dataOff, int dataSize,
        List<(int Start, int End)> reserved, Dictionary<long, List<RefSite>>.KeyCollection refTargets)
    {
        foreach (var (start, size) in new[] { (roOff, roSize), (dataOff, dataSize) })
        {
            int end = Math.Min(d.Length, start + size);
            int runStart = -1;
            for (int i = start; i <= end; i++)
            {
                if (i < end && d[i] == 0)
                {
                    if (runStart < 0) runStart = i;
                    continue;
                }
                int len = i - runStart;
                // 从 NUL 段的第二个字节起放字符串，保证前面一定有一个前导 NUL，
                // 这样后续重新扫描（如把 TF 卡目录再打包成 NSP）也能命中这些路径。
                if (runStart >= 0 && len >= need + 2 && Free(runStart, len, reserved, refTargets))
                    return runStart + 1;
                runStart = -1;
            }
        }
        return -1;
    }

    private static bool Free(int start, int len, List<(int Start, int End)> reserved,
        Dictionary<long, List<RefSite>>.KeyCollection refTargets)
    {
        int end = start + len;
        foreach (var (rs, re) in reserved)
            if (start < re && rs < end)
                return false;
        long va = NroBaseVa + start;
        foreach (long target in refTargets)
            if (target >= va - 8 && target <= va + len)
                return false;
        return true;
    }

    private static long SignExtend(long v, int bits) =>
        (v & (1L << (bits - 1))) != 0 ? v - (1L << bits) : v;

    /// <summary>改写配置文本里的绝对路径（toml / json / ini / txt 等）。</summary>
    public static string RewriteText(string text, Target target, string? stem)
    {
        string safeStem = stem is { Length: > 0 } ? stem : "Game";
        string replacement = target == Target.Nsp ? "romfs:/" : $"sdmc:/switch/{safeStem}/";
        // 负向回顾避免把 https://github.com 里的 "s://..." 误判为 Windows 盘符绝对路径。
        return Regex.Replace(text, @"(?<![A-Za-z0-9])[A-Za-z]:[\\/][A-Za-z0-9_ .()+\-,@#][^\r\n""'\s]*", m =>
            m.Value.Contains("romfs:") || m.Value.Contains("sdmc:") ? m.Value : replacement);
    }

    public static bool IsTextConfig(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".toml", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ini", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".xml", StringComparison.OrdinalIgnoreCase);
    }
}
