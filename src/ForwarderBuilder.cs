using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace SwitchNro2NspPack;

/// <summary>单个插件前端（hbloader forwarder）的生成参数。</summary>
internal sealed record ForwarderJob(
    string NroPath,
    string SdmcPath,
    string? Args,
    string? TitleName,
    string? Publisher,
    string? DisplayVersion,
    ulong TitleId,
    int CpuCores,
    int AddressSpaceBits,
    bool Screenshot,
    bool VideoCapture,
    bool ProfileSelection,
    string OutputPath,
    bool Compress = false,
    string? AssetSourcePath = null);

/// <summary>
/// 基于 nx-hbloader 生成插件前端 NSP：不改动 NRO 代码，只把 TF 卡上的 NRO 路径写进
/// Program RomFS 的 nextNroPath / nextArgv，由 hbloader 注入 Homebrew ABI 并加载原 NRO。
/// 结构与 sphaira / Vita3K-nx 的 forwarder 一致，体积极小（约 350 KB），且兼容所有
/// 依赖 Homebrew ABI（含 hbloader 自身进程句柄）的自制游戏、全能模拟器与插件。
/// </summary>
internal static class ForwarderBuilder
{
    private const string HblNsoResource = "SwitchNro2NspPack.hbl_main.nso";
    private const string HblNpdmResource = "SwitchNro2NspPack.hbl_main.npdm";

    public static readonly string[] IconLanguages =
    [
        "AmericanEnglish", "BritishEnglish", "CanadianFrench", "Dutch", "French",
        "German", "Italian", "Japanese", "Korean", "LatinAmericanSpanish",
        "Portuguese", "Russian", "SimplifiedChinese", "Spanish", "Taiwanese",
    ];

    /// <summary>sphaira 的 forwarder_id：SHA256(nextNroPath + nextArgv) 低 48 位对齐 0x1000，前缀 0x05。</summary>
    public static ulong ForwarderId(string nextNroPath, string nextArgv)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(nextNroPath + nextArgv));
        ulong v = BinaryPrimitives.ReadUInt64LittleEndian(hash.AsSpan(0, 8));
        return 0x0500000000000000UL | (v & 0x00FFFFFFFFFFF000UL);
    }

    /// <summary>生成常用应用段 0100XXXXXXXX0000（低 13 位为 0）的随机 forwarder TID。</summary>
    public static ulong RandomForwarderId()
    {
        Span<byte> b = stackalloc byte[8];
        RandomNumberGenerator.Fill(b);
        ulong v = BinaryPrimitives.ReadUInt64LittleEndian(b);
        return 0x0100000000000000UL | ((v >> 13) & 0x0000FFFFFFFFE000UL);
    }

    /// <summary>根据源路径推断 TF 卡上的 NRO 路径：优先取路径中的 switch/ 之后部分；兼容 MTP 虚拟路径。</summary>
    public static string InferSdmcPath(string nroPath)
    {
        string full = nroPath.StartsWith("mtp://", StringComparison.OrdinalIgnoreCase)
            ? nroPath.Replace('\\', '/')
            : Path.GetFullPath(nroPath).Replace('\\', '/');
        int idx = full.LastIndexOf("/switch/", StringComparison.OrdinalIgnoreCase);
        string rel = idx >= 0
            ? full[(idx + "/switch/".Length)..]
            : Path.GetFileName(Path.GetDirectoryName(full) ?? "") + "/" + Path.GetFileName(full);
        rel = rel.Replace(' ', '_');
        if (!rel.EndsWith(".nro", StringComparison.OrdinalIgnoreCase))
            rel += ".nro";
        return "sdmc:/switch/" + rel;
    }

    public static string QuoteArg(string value) => value.Contains(' ') ? "\"" + value + "\"" : value;

    public static byte[] LoadHblNso()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(HblNsoResource)
            ?? throw new ToolException("内嵌 hbloader NSO 资源缺失");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static byte[] LoadHblNpdm()
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(HblNpdmResource)
            ?? throw new ToolException("内嵌 hbloader NPDM 资源缺失");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>按 sphaira patch_npdm 调整 address space / CPU 核数 / 标题名 / TID 范围。</summary>
    public static byte[] PatchNpdm(byte[] template, ulong tid, string titleName, int cpuCores, int addressSpaceBits, byte[]? acidModulus)
    {
        byte[] npdm = (byte[])template.Clone();
        if (npdm.Length < 0x80 || !npdm.AsSpan(0, 4).SequenceEqual("META"u8))
            throw new ToolException("内嵌 hbloader NPDM 无效");
        int aci0 = BinaryPrimitives.ReadInt32LittleEndian(npdm.AsSpan(0x70));
        int acid = BinaryPrimitives.ReadInt32LittleEndian(npdm.AsSpan(0x78));
        if (aci0 < 0 || aci0 + 0xB8 > npdm.Length || !npdm.AsSpan(aci0, 4).SequenceEqual("ACI0"u8))
            throw new ToolException("内嵌 hbloader NPDM 缺少 ACI0");
        if (acid < 0 || acid + 0x2B8 > npdm.Length || !npdm.AsSpan(acid + 0x200, 4).SequenceEqual("ACID"u8))
            throw new ToolException("内嵌 hbloader NPDM 缺少 ACID");

        // 0x0C flags bits[1..3] = AddressSpaceType（1=36-bit，3=39-bit）
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(npdm.AsSpan(0x0C));
        uint addrSpace = addressSpaceBits == 39 ? 3u : 1u;
        BinaryPrimitives.WriteUInt32LittleEndian(npdm.AsSpan(0x0C), (flags & ~(7u << 1)) | (addrSpace << 1));

        var name = new byte[0x10];
        byte[] nameBytes = Encoding.ASCII.GetBytes(titleName.Length > 0 ? titleName : "hbl");
        nameBytes.AsSpan(0, Math.Min(nameBytes.Length, name.Length)).CopyTo(name);
        name.CopyTo(npdm, 0x20);

        // ACID 的 ProgramId 区间在 ACID 魔数之后 0x10/0x18；ACI0 的 ProgramId 在 ACI0+0x10。
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(acid + 0x210), tid);
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(acid + 0x218), tid);
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(aci0 + 0x10), tid);

        // KAC 核心/优先级描述符：3 核 0x020073B7，4 核 0x030073F7。
        uint kac = cpuCores >= 4 ? 0x030073F7u : 0x020073B7u;
        foreach (int p in new[] { aci0 + 0x80, acid + 0x280 })
        {
            uint old = BinaryPrimitives.ReadUInt32LittleEndian(npdm.AsSpan(p));
            if (old is 0x020073B7u or 0x030073F7u)
                BinaryPrimitives.WriteUInt32LittleEndian(npdm.AsSpan(p), kac);
        }
        acidModulus?.CopyTo(npdm, acid + 0x100);
        return npdm;
    }

    public static string Build(ForwarderJob job, Keyset keyset)
    {
        var assets = !string.IsNullOrWhiteSpace(job.NroPath) && File.Exists(job.NroPath)
            ? NroConverter.Read(job.NroPath)
            : new NroAssets(null, null, 0, 0, null, null, null);
        string nextArgv = QuoteArg(job.SdmcPath);
        if (!string.IsNullOrWhiteSpace(job.Args))
            nextArgv += " " + job.Args.Trim();
        string nextNroPath = QuoteArg(job.SdmcPath);
        ulong tid = job.TitleId != 0 ? job.TitleId : ForwarderId(nextNroPath, nextArgv);
        if (tid < Npdm.MinTitleId || tid > Npdm.MaxTitleId)
            throw new ToolException("生成的 forwarder TitleID 无效");

        string titleName = !string.IsNullOrWhiteSpace(job.TitleName) ? job.TitleName.Trim()
            : !string.IsNullOrWhiteSpace(assets.TitleName) ? assets.TitleName : Path.GetFileNameWithoutExtension(job.NroPath);
        string publisher = !string.IsNullOrWhiteSpace(job.Publisher) ? job.Publisher.Trim()
            : !string.IsNullOrWhiteSpace(assets.Publisher) ? assets.Publisher : "Homebrew";
        string displayVersion = !string.IsNullOrWhiteSpace(job.DisplayVersion) ? job.DisplayVersion.Trim()
            : !string.IsNullOrWhiteSpace(assets.Version) ? assets.Version.Trim()
            : "1.0.0";

        if (!string.IsNullOrWhiteSpace(job.NroPath))
            Ui.Detail($"目标 NRO：{job.NroPath}");
        Ui.Detail($"TF 卡路径：{job.SdmcPath}");
        Ui.Detail($"Forwarder TitleID：{tid:x16}（{job.CpuCores} 核 / {job.AddressSpaceBits}-bit）");

        string assetSrc = job.AssetSourcePath ?? job.NroPath;
        string customIcon = AssetService.ForwarderIconPath(assetSrc) ?? "";
        byte[] icon = customIcon.Length > 0 && File.Exists(customIcon)
            ? File.ReadAllBytes(customIcon)
            : assets.Icon is { Length: > 0 } ? assets.Icon : ImageCodec.DefaultIcon();
        string customLogo = AssetService.ForwarderAssetPath(assetSrc, AssetKind.Logo);
        string customMovie = AssetService.ForwarderAssetPath(assetSrc, AssetKind.StartupMovie);
        bool hasLogo = File.Exists(customLogo) || File.Exists(customMovie);

        string temp = AppPaths.NewTemp("switchpkg_fwd_");
        try
        {
            string exefs = Path.Combine(temp, "exefs");
            string romfs = Path.Combine(temp, "romfs");
            string control = Path.Combine(temp, "control");
            string logo = Path.Combine(temp, "logo");
            Directory.CreateDirectory(exefs);
            Directory.CreateDirectory(romfs);
            Directory.CreateDirectory(control);

            File.WriteAllBytes(Path.Combine(exefs, "main"), LoadHblNso());
            // Builder 会用 RSA 签名器的 modulus 再补一次 ACID 公钥，这里先写入基础补丁。
            File.WriteAllBytes(Path.Combine(exefs, "main.npdm"),
                PatchNpdm(LoadHblNpdm(), tid, "hbl", job.CpuCores, job.AddressSpaceBits, null));
            File.WriteAllText(Path.Combine(romfs, "nextNroPath"), nextNroPath, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(romfs, "nextArgv"), nextArgv, new UTF8Encoding(false));

            byte[] nacp = assets.Nacp is { Length: >= Nacp.Size }
                ? assets.Nacp.AsSpan(0, Nacp.Size).ToArray()
                : new byte[Nacp.Size];
            nacp = Nacp.LoadFromBytes(nacp, tid, titleName, publisher, true, displayVersion);
            // 参照 sphaira patch_nacp：关闭存档/数据丢失提示与联网许可，设置截图/录像、选用户策略。
            nacp[0x3000] = job.ProfileSelection ? (byte)0x01 : (byte)0x00; // startup_user_account
            nacp[0x3001] = 0x00; // allow account switch
            nacp[0x30F1] = hasLogo ? (byte)0x01 : (byte)0x00; // 1=使用自定义 Logo，0=auto
            nacp[0x30FA] = job.Screenshot ? (byte)0x00 : (byte)0x01;
            nacp[0x30FB] = job.VideoCapture ? (byte)0x02 : (byte)0x00;
            nacp[0x30FC] = 0x00; // data_loss_confirmation = off
            Array.Clear(nacp, 0x3080, 0x30); // 不创建用户/设备存档
            File.WriteAllBytes(Path.Combine(control, "control.nacp"), nacp);

            foreach (string lang in IconLanguages)
                File.WriteAllBytes(Path.Combine(control, $"icon_{lang}.dat"), icon);

            if (hasLogo)
            {
                Directory.CreateDirectory(logo);
                if (File.Exists(customLogo))
                    File.Copy(customLogo, Path.Combine(logo, "NintendoLogo.png"), true);
                if (File.Exists(customMovie))
                    File.Copy(customMovie, Path.Combine(logo, "StartupMovie.gif"), true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(job.OutputPath))!);
            var options = new Options
            {
                KeysetPath = null,
                TitleId = tid,
                TitleVersion = 0,
                TitleName = titleName,
                TitlePublisher = publisher,
                DisplayVersion = displayVersion,
                ExefsDir = exefs,
                RomfsDir = romfs,
                ControlDir = control,
                LogoDir = hasLogo ? logo : "",
                NoLogo = !hasLogo,
                NoRomfs = false,
                NoPatchNacpLogo = true,
                Compress = job.Compress,
                OutputPath = job.OutputPath,
                KeyGeneration = 1,
            };
            new Builder(options, keyset).Run();
            Ui.Detail($"已生成插件前端 NSP：{job.OutputPath}（{ProgressReporter.Format(new FileInfo(job.OutputPath).Length)}）");
            return job.OutputPath;
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch { }
        }
    }
}
