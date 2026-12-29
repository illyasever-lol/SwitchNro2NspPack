using System.Security.Cryptography;

namespace SwitchNro2NspPack;

/// <summary>Builds an NSP from folders.</summary>
internal sealed class Builder
{
    private readonly Options _options;
    private readonly Keyset _keyset;
    private readonly NcaWriter _writer;

    private NspWriter _nsp = null!;

    public string? OutputPath { get; private set; }

    public Builder(Options options, Keyset keyset)
    {
        _options = options;
        _keyset = keyset;
        int generationIndex = options.KeyGeneration - 1;
        var keyAreaKey = keyset.TryKeyAreaKeyApplication(generationIndex)
            ?? throw new ToolException($"key_area_key_application_{generationIndex:x2} (for keygeneration {options.KeyGeneration}) is not present in the keyset file");
        _writer = new NcaWriter(keyset.HeaderKey, keyAreaKey, options.KeyAreaKey, options.KeyGeneration, options.SdkVersion);
    }

    /// <summary>一个 Program 内容（idOffset 0..N）及其配套的 Control / 文档目录。</summary>
    public sealed record ProgramSlot(
        int IdOffset,
        string ExefsDir,
        string? RomfsDir,
        string? LogoDir,
        string ControlDir,
        string? HtmlDocDir,
        string? LegalInfoDir,
        ulong TitleId);

    /// <summary>
    /// 按常见解包规范发现多 Program：
    /// idOffset 0 = exefs / romfs / logo / control / htmldoc / legalinfo，
    /// idOffset N = programN/{exefs,romfs,logo} + controlN / htmldocN / legalinfoN。
    /// </summary>
    public static List<ProgramSlot> DetectSlots(Options options)
    {
        string root = Path.GetDirectoryName(Path.GetFullPath(options.ExefsDir)) ?? ".";
        var slots = new List<ProgramSlot>
        {
            new(0, options.ExefsDir, options.RomfsDir, options.LogoDir, options.ControlDir,
                options.HtmlDocDir, options.LegalInfoDir, options.TitleId),
        };
        for (int n = 1; n < 64; n++)
        {
            string prefix = Path.Combine(root, "program" + n);
            string exefs = Path.Combine(prefix, "exefs");
            if (!Directory.Exists(exefs) || !File.Exists(Path.Combine(exefs, "main.npdm")))
                continue;
            string? romfs = Directory.Exists(Path.Combine(prefix, "romfs")) ? Path.Combine(prefix, "romfs") : null;
            string? logo = Directory.Exists(Path.Combine(prefix, "logo")) ? Path.Combine(prefix, "logo") : options.LogoDir;
            string control = Directory.Exists(Path.Combine(root, "control" + n)) ? Path.Combine(root, "control" + n) : options.ControlDir;
            string? html = HasFiles(Path.Combine(root, "htmldoc" + n)) ? Path.Combine(root, "htmldoc" + n) : null;
            string? legal = HasFiles(Path.Combine(root, "legalinfo" + n)) ? Path.Combine(root, "legalinfo" + n) : null;
            slots.Add(new ProgramSlot(n, exefs, romfs, logo, control, html, legal, options.TitleId + (ulong)n));
        }
        return slots;
    }

    private static bool HasFiles(string dir) =>
        Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any();

    public int Run()
    {
        using RSA? signer = _options.NoSignNcaSig2 ? null : RSA.Create(2048);
        byte[]? modulus = signer?.ExportParameters(false).Modulus;
        var slots = DetectSlots(_options);
        CheckDirectories(_options, slots.Count > 1);
        foreach (var slot in slots.Skip(1))
        {
            if (!File.Exists(Path.Combine(slot.ControlDir, "control.nacp")))
                throw new ToolException($"多 Program 缺少 control{slot.IdOffset}/control.nacp");
        }
        if (slots.Count > 1)
            Ui.Detail($"检测到多 Program 结构：共 {slots.Count} 个 Program（idOffset 0..{slots.Count - 1}）");

        string nspPath = _options.OutputPath ?? Path.Combine(_options.NspDir, $"{_options.TitleId:x16}.nsp");
        string nspDir = Path.GetDirectoryName(Path.GetFullPath(nspPath))!;
        Directory.CreateDirectory(nspDir);
        RoomCheck.ForBuild(_options, nspDir);

        int contentCount = slots.Sum(s => 2 + (s.HtmlDocDir is null ? 0 : 1) + (s.LegalInfoDir is null ? 0 : 1));

        Ui.Detail($"Title ID: {_options.TitleId:x16}");
        CompressionSummary? summary = null;
        var records = new List<ContentRecord>();
        using (_nsp = new NspWriter(nspPath, contentCount))
        {
            foreach (var slot in slots)
            {
                byte idOffset = (byte)slot.IdOffset;
                var npdm = Npdm.Load(Path.Combine(slot.ExefsDir, "main.npdm"), slot.TitleId, modulus, out ulong titleId);
                // 多 Program 的 controlN/control.nacp 与本体共用同一组归属 ID（PresenceGroup / SaveDataOwner / AOC Base），
                // 不能按 idOffset 平移，否则 Switch 会认作不同游戏。
                var nacp = Nacp.Load(Path.Combine(slot.ControlDir, "control.nacp"), _options.TitleId,
                    idOffset == 0 ? _options.TitleName : null,
                    idOffset == 0 ? _options.TitlePublisher : null, !_options.NoPatchNacpLogo,
                    idOffset == 0 ? _options.DisplayVersion : null);
                string tag = idOffset == 0 ? "Program" : $"Program {idOffset}";

                records.Add(new ContentRecord(WriteProgramNca(slot, titleId, npdm, signer, ref summary, tag), Cnmt.ContentTypeProgram, idOffset));
                records.Add(new ContentRecord(WriteRomFsNca(idOffset == 0 ? "Control" : $"Control {idOffset}",
                    NcaContentType.Control, slot.ControlDir, titleId, ControlFiles(nacp)), Cnmt.ContentTypeControl, idOffset));
                if (slot.HtmlDocDir is { } html)
                    records.Add(new ContentRecord(WriteRomFsNca("HtmlDoc", NcaContentType.Manual, html, titleId, null), Cnmt.ContentTypeHtmlDocument, idOffset));
                if (slot.LegalInfoDir is { } legal)
                    records.Add(new ContentRecord(WriteRomFsNca("LegalInfo", NcaContentType.Manual, legal, titleId, null), Cnmt.ContentTypeLegalInformation, idOffset));
            }

            uint requiredSystemVersion = _options.RequiredSystemVersion ?? (summary is null ? 0 : Options.CompressionMinSystemVersion);
            var cnmt = Cnmt.Build(_options.TitleId, _options.TitleVersion ?? 0, requiredSystemVersion, records);
            WriteMetaNca(_options.TitleId, cnmt);

            _nsp.Finish();
            if (_options.KeepNcaDir)
                _nsp.ExportNcas(_options.NcaDir);
        }

        OutputPath = nspPath;
        PrintSummary(_options.TitleId, nspPath, summary);
        return 0;
    }

    private ProgramSlot MainSlot(ulong titleId) => new(0, _options.ExefsDir, _options.RomfsDir,
        _options.LogoDir, _options.ControlDir, _options.HtmlDocDir, _options.LegalInfoDir, titleId);

    private NcaInfo WriteProgramNca(ProgramSlot slot, ulong titleId, byte[]? npdm, RSA? signer, ref CompressionSummary? summary, string tag = "Program",
        NcaSection? romfsOverride = null)
    {
        var sections = new NcaSection?[3];
        bool hasLogo = !_options.NoLogo && slot.LogoDir is { } && Directory.Exists(slot.LogoDir);

        if (romfsOverride is not null)
        {
            sections[1] = romfsOverride;
            if (!_options.NoExefs)
            {
                Ui.Detail($"正在计算 {tag} 的 ExeFS 哈希");
                sections[0] = NcaSections.Pfs0(BuildPfs0(slot.ExefsDir, new Dictionary<string, byte[]> { ["main.npdm"] = npdm! }),
                    NcaSections.ExefsHashBlockSize, !_options.Plaintext);
            }
            if (hasLogo)
                sections[2] = NcaSections.Pfs0(BuildPfs0(slot.LogoDir!, null), NcaSections.LogoHashBlockSize, encrypted: false);
            return _nsp.WriteNca(_writer, tag, NcaContentType.Program, titleId, sections, signer);
        }

        if (!_options.NoExefs)
        {
            Ui.Detail($"正在计算 {tag} 的 ExeFS 哈希");
            sections[0] = NcaSections.Pfs0(BuildPfs0(slot.ExefsDir, new Dictionary<string, byte[]> { ["main.npdm"] = npdm! }),
                NcaSections.ExefsHashBlockSize, !_options.Plaintext);
        }

        if (hasLogo)
            sections[2] = NcaSections.Pfs0(BuildPfs0(slot.LogoDir!, null), NcaSections.LogoHashBlockSize, encrypted: false);

        bool hasRomfs = slot.IdOffset == 0
            ? !_options.NoRomfs && (_options.RomFsImagePath is not null || slot.RomfsDir is not null)
            : slot.RomfsDir is not null;
        if (!hasRomfs)
            return _nsp.WriteNca(_writer, tag, NcaContentType.Program, titleId, sections, signer);

        DataSource image = slot.IdOffset == 0 && _options.RomFsImagePath is { } img
            ? new FileSource(img, _options.RomFsImageLength > 0 ? _options.RomFsImageLength : new FileInfo(img).Length)
            : RomFsBuilder.Build(slot.RomfsDir!);
        if (!_options.Compress)
        {
            var hashing = new ProgressReporter("正在计算 RomFS 哈希", image.Length);
            sections[1] = NcaSections.RomFs(image, !_options.Plaintext, hashing);
            hashing.Done();
            return _nsp.WriteNca(_writer, tag, NcaContentType.Program, titleId, sections, signer);
        }

        var builder = _nsp.BeginNca(_writer);
        if (sections[0] is { } exefs)
            builder.Add(0, exefs);
        var progress = new ProgressReporter("正在压缩 RomFS", image.Length, showOutputSize: true);
        var compressed = builder.AddCompressed(1, image, _options.BlockSize, _options.Level, _options.Threads, !_options.Plaintext, progress);
        progress.Done();
        if (sections[2] is { } logo)
            builder.Add(2, logo);

        summary = new CompressionSummary(compressed.VirtualSize, compressed.DataSize, compressed.Lz4Blocks, compressed.StoredBlocks, compressed.EntryCount, compressed.SharedBytes);
        return _nsp.EndNca(builder, NcaContentType.Program, titleId, signer);
    }

    /// <summary>What the control folder's files are built with: the name and icons patched in, and without the mark of a copy it was extracted
    /// from, which would say what that copy was made at. The Switch builds it the same way.</summary>
    public static Dictionary<string, byte[]?> ControlFiles(byte[] nacp) => new() { ["control.nacp"] = nacp, [CopyMark.FileName] = null };

    private NcaInfo WriteRomFsNca(string label, NcaContentType type, string directory, ulong titleId, IReadOnlyDictionary<string, byte[]?>? replacements)
    {
        var sections = new NcaSection?[] { NcaSections.RomFs(RomFsBuilder.Build(directory, replacements), !_options.Plaintext, null) };
        return _nsp.WriteNca(_writer, label, type, titleId, sections, null);
    }

    private void WriteMetaNca(ulong titleId, byte[] cnmt)
    {
        var pfs0 = Pfs0Builder.Build([(Cnmt.FileName(titleId), new BytesSource(cnmt))]);
        var sections = new NcaSection?[] { NcaSections.Pfs0(pfs0, NcaSections.MetaHashBlockSize, !_options.Plaintext) };
        _nsp.WriteNca(_writer, "Meta", NcaContentType.Meta, titleId, sections, null, ".cnmt.nca");
    }

    public static ConcatSource BuildPfs0(string directory, IReadOnlyDictionary<string, byte[]>? replacements)
    {
        var files = new DirectoryInfo(directory).EnumerateFiles()
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => (f.Name, replacements is not null && replacements.TryGetValue(f.Name, out var data)
                ? (DataSource)new BytesSource(data)
                : new FileSource(f.FullName, f.Length)));
        return Pfs0Builder.Build(files);
    }

    public static void CheckDirectories(Options options, bool multiProgram = false)
    {
        if (!multiProgram && !options.NoRomfs && options.RomFsImagePath is null && !Directory.Exists(options.RomfsDir))
            throw new ToolException($"RomFS directory '{options.RomfsDir}' not found (use --romfsdir or --noromfs)");
        if (!options.NoLogo && !Directory.Exists(options.LogoDir))
            throw new ToolException($"Logo directory '{options.LogoDir}' not found (use --logodir or --nologo)");
        foreach (var dir in new[] { options.HtmlDocDir, options.LegalInfoDir })
        {
            if (dir is not null && !Directory.Exists(dir))
                throw new ToolException($"Directory '{dir}' not found");
        }
    }

    /// <summary>v34：一个解包出的 DLC 文件夹，元数据靠文件夹名恢复。</summary>
    public readonly record struct DlcInput(string DataDir, ulong TitleId, ulong BaseId);

    /// <summary>v34：把本体文件夹与若干 DLC 文件夹打成一个 NSP（整合打包）。每个标题各写一份 CNMT，
    /// DLC 只写 Data NCA + AddOnContent CNMT，本体照常写 Program/Control + Application CNMT。</summary>
    public string RunWithDlcs(IReadOnlyList<DlcInput> dlcs, string outputPath)
    {
        using RSA? signer = _options.NoSignNcaSig2 ? null : RSA.Create(2048);
        var npdm = Npdm.Load(Path.Combine(_options.ExefsDir, "main.npdm"), _options.TitleId, signer?.ExportParameters(false).Modulus, out ulong titleId);
        var nacp = Nacp.Load(Path.Combine(_options.ControlDir, "control.nacp"), _options.TitleId, _options.TitleName,
            _options.TitlePublisher, !_options.NoPatchNacpLogo, _options.DisplayVersion);
        CheckDirectories(_options);
        string nspPath = outputPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(nspPath))!);
        // v34：本体固定 Program + Control，HtmlDoc/LegalInfo 按需，每个 DLC 各有 1 个 Data NCA。
        int contentCount = 2 + (_options.HtmlDocDir is null ? 0 : 1) + (_options.LegalInfoDir is null ? 0 : 1) + dlcs.Count;
        int titleCount = 1 + dlcs.Count;
        using (_nsp = new NspWriter(nspPath, contentCount, titleCount))
        {
            var records = new List<ContentRecord>();
            CompressionSummary? summary = null;
            records.Add(new ContentRecord(WriteProgramNca(MainSlot(titleId), titleId, npdm, signer, ref summary), Cnmt.ContentTypeProgram));
            records.Add(new ContentRecord(WriteRomFsNca("Control", NcaContentType.Control, _options.ControlDir, titleId, ControlFiles(nacp)), Cnmt.ContentTypeControl));
            if (_options.HtmlDocDir is { } html)
                records.Add(new ContentRecord(WriteRomFsNca("HtmlDoc", NcaContentType.Manual, html, titleId, null), Cnmt.ContentTypeHtmlDocument));
            if (_options.LegalInfoDir is { } legal)
                records.Add(new ContentRecord(WriteRomFsNca("LegalInfo", NcaContentType.Manual, legal, titleId, null), Cnmt.ContentTypeLegalInformation));
            uint required = _options.RequiredSystemVersion ?? (summary is null ? 0 : Options.CompressionMinSystemVersion);
            WriteMeta(titleId, Cnmt.Build(titleId, _options.TitleVersion ?? 0, required, records));
            // 每个 DLC：Data NCA + AddOnContent CNMT。
            foreach (var dlc in dlcs)
                WriteDlc(dlc);
            _nsp.Finish();
        }
        OutputPath = nspPath;
        PrintSummary(titleId, nspPath, null);
        return nspPath;
    }

    /// <summary>v34：把解包出的 DLC 文件夹单独打包成一个 DLC NSP。</summary>
    public string RunDlcOnly(DlcInput dlc, string outputPath)
    {
        using RSA? signer = _options.NoSignNcaSig2 ? null : RSA.Create(2048);
        string nspPath = outputPath;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(nspPath))!);
        using (_nsp = new NspWriter(nspPath, 1, 1))
        {
            WriteDlc(dlc);
            _nsp.Finish();
        }
        OutputPath = nspPath;
        Ui.Detail($"已创建 DLC NSP：{nspPath}（{ProgressReporter.Format(new FileInfo(nspPath).Length)}）");
        return nspPath;
    }

    /// <summary>
    /// 打包 UPD：对每个 Program（idOffset 0..N）写 Program / Control / HtmlDoc / LegalInfo NCA，
    /// 再写一份 Patch CNMT（0x81，ApplicationId 指向本体）。多 Program 的更新内容与 BASE 一样
    /// 按 idOffset 分流，不能只打包 Program 0 的 RomFS。
    /// </summary>
    public string RunPatch(ulong baseId, uint titleVersion, string outputPath, uint? requiredSystemVersion = null)
    {
        ulong titleId = baseId | 0x800UL;
        using RSA? signer = _options.NoSignNcaSig2 ? null : RSA.Create(2048);
        byte[]? modulus = signer?.ExportParameters(false).Modulus;

        var slots = DetectSlots(_options);
        if (_options.NoExefs && slots.Count > 1)
            slots.RemoveRange(1, slots.Count - 1);
        CheckDirectories(_options, slots.Count > 1);
        foreach (var slot in slots.Skip(1))
        {
            if (!File.Exists(Path.Combine(slot.ControlDir, "control.nacp")))
                throw new ToolException($"多 Program 缺少 control{slot.IdOffset}/control.nacp");
        }
        if (slots.Count > 1)
            Ui.Detail($"检测到多 Program 结构：共 {slots.Count} 个 Program（idOffset 0..{slots.Count - 1}）");

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        var offsets = slots.Select(s => (byte)s.IdOffset).ToArray();
        var baseNcas = _options.BaseProgramNca is not null ? LoadBasePrograms(baseId, offsets) : null;
        Ui.Detail($"正在打包 UPD：TitleID {titleId:x16}，版本 {titleVersion}，本体 {baseId:x16}"
            + (_options.NoExefs ? "（纯 RomFS 补丁，无 ExeFS）" : "")
            + (baseNcas is not null ? "（BKTR 增量补丁，引用本体 RomFS）" : ""));

        int contentCount = slots.Sum(s => 2 + (s.HtmlDocDir is null ? 0 : 1) + (s.LegalInfoDir is null ? 0 : 1));
        using (_nsp = new NspWriter(outputPath, contentCount))
        {
            var records = new List<ContentRecord>();
            CompressionSummary? summary = null;
            foreach (var slot in slots)
            {
                byte idOffset = (byte)slot.IdOffset;
                // 官方 UPD 的 Program/Control/HtmlDoc/LegalInfo NCA 与 NPDM ACI0 的 ProgramId
                // 必须与本体一致（baseId + idOffset）；只有 Meta NCA 与 Patch CNMT 用 Patch TitleID。
                // 写成 Patch ID 会导致主机安装后图标一直转圈、无法启动（对照 TF3 官方 [0100415608A40800] UPD）。
                ulong programId = baseId + idOffset;
                byte[]? npdm = _options.NoExefs ? null : Npdm.Load(Path.Combine(slot.ExefsDir, "main.npdm"), programId, modulus, out _);
                // 归属 ID（PresenceGroup / SaveDataOwner / AOC Base）必须指向本体 BASE，不能写成 Patch ID。
                var nacp = Nacp.Load(Path.Combine(slot.ControlDir, "control.nacp"), baseId,
                    idOffset == 0 ? _options.TitleName : null,
                    idOffset == 0 ? _options.TitlePublisher : null, !_options.NoPatchNacpLogo,
                    _options.DisplayVersion);
                string tag = idOffset == 0 ? "Program" : $"Program {idOffset}";
                NcaSection? bktr = null;
                if (baseNcas is not null && baseNcas.TryGetValue(idOffset, out var baseNca) && slot.RomfsDir is not null)
                {
                    var baseSection = baseNca.Sections[1];
                    if (baseSection is null)
                        throw new ToolException($"本体 Program NCA（idOffset {idOffset}）缺少 RomFS 段，无法生成 BKTR 增量补丁");
                    Ui.Detail($"正在生成 {tag} 的 BKTR 间接补丁段（引用本体 RomFS）");
                    bktr = BktrPatch.Build(baseNca, baseSection, slot.RomfsDir);
                }

                records.Add(new ContentRecord(WriteProgramNca(slot, programId, npdm, signer, ref summary, tag, bktr), Cnmt.ContentTypeProgram, idOffset));
                records.Add(new ContentRecord(WriteRomFsNca(idOffset == 0 ? "Control" : $"Control {idOffset}",
                    NcaContentType.Control, slot.ControlDir, programId, ControlFiles(nacp)), Cnmt.ContentTypeControl, idOffset));
                if (slot.HtmlDocDir is { } html)
                    records.Add(new ContentRecord(WriteRomFsNca("HtmlDoc", NcaContentType.Manual, html, programId, null), Cnmt.ContentTypeHtmlDocument, idOffset));
                if (slot.LegalInfoDir is { } legal)
                    records.Add(new ContentRecord(WriteRomFsNca("LegalInfo", NcaContentType.Manual, legal, programId, null), Cnmt.ContentTypeLegalInformation, idOffset));
            }
            uint required = requiredSystemVersion ?? _options.RequiredSystemVersion ?? 0x04000000;
            WriteMeta(titleId, Cnmt.BuildPatch(titleId, baseId, titleVersion, required, records));
            _nsp.Finish();
        }

        OutputPath = outputPath;
        Ui.Detail($"已创建 UPD NSP：{outputPath}（{ProgressReporter.Format(new FileInfo(outputPath).Length)}）");
        return outputPath;
    }

    /// <summary>打开本体 Program NCA（NSP/XCI 或散装 NCA），按 idOffset 返回各 Program 的本体 NCA，供 BKTR 间接补丁引用。</summary>
    private Dictionary<byte, NcaFile> LoadBasePrograms(ulong baseId, IReadOnlyList<byte> idOffsets)
    {
        string path = _options.BaseProgramNca!;
        if (!File.Exists(path))
            throw new ToolException($"找不到本体文件：{path}");
        var tickets = new TicketStore(_keyset);
        var result = new Dictionary<byte, NcaFile>();
        if (path.EndsWith(".nca", StringComparison.OrdinalIgnoreCase))
        {
            var nca = new NcaFile(new FileSource(path, new FileInfo(path).Length), Path.GetFileName(path), _keyset, tickets);
            if (nca.ContentType != NcaContentType.Program)
                throw new ToolException($"指定的本体文件不是 Program NCA：{path}");
            foreach (byte off in idOffsets)
                result[off] = nca;
            return result;
        }
        using (var archive = new GameArchive(path))
        {
            tickets.AddFrom(archive);
            var wanted = new HashSet<ulong>(idOffsets.Select(off => baseId + off));
            var found = new Dictionary<ulong, GameArchive.Entry>();
            foreach (var e in archive.Entries)
            {
                if (!e.Name.EndsWith(".nca", StringComparison.OrdinalIgnoreCase)) continue;
                var candidate = new NcaFile(archive.Open(e), e.Name, _keyset, tickets);
                if (candidate.ContentType == NcaContentType.Program && wanted.Contains(candidate.ProgramId))
                    found.TryAdd(candidate.ProgramId, e);
                if (found.Count == wanted.Count)
                    break;
            }
            foreach (byte off in idOffsets)
            {
                ulong pid = baseId + off;
                if (!found.TryGetValue(pid, out var e))
                    throw new ToolException($"在 '{path}' 中找不到 ProgramId={pid:x16} 的本体 Program NCA（idOffset {off}）");
                result[off] = new NcaFile(new FileSource(path, e.Size, e.Offset, archive.Length), e.Name, _keyset, tickets);
            }
            return result;
        }
    }

    /// <summary>官方 AddOnContent NCA 头惯例：0x205=5(Data)、0x21C=10.4.0；Meta NCA 为 13.2.0。
    /// 之前写成枚举 Data(4) 实为 LegalInformation，且 SDK 用 0x000B0000(0.11.0)，
    /// 经 hacBrewPackLZ 合并后 HOS 安装报 2005-0003 filesystem corrupted。</summary>
    private const uint DlcDataSdkVersion = 0x0A040000;
    private const uint DlcMetaSdkVersion = 0x0D020000;

    /// <summary>v34：写一个 DLC 的 Data NCA 与 AddOnContent CNMT。</summary>
    private void WriteDlc(DlcInput dlc)
    {
        var sections = new NcaSection?[] { NcaSections.RomFs(RomFsBuilder.Build(dlc.DataDir), !_options.Plaintext, null) };
        var data = _nsp.WriteNca(_writer, "Data", NcaContentType.PublicData, dlc.TitleId, sections, null,
            sdkVersion: DlcDataSdkVersion);
        var records = new List<ContentRecord> { new(data, Cnmt.ContentTypeData) };
        WriteMeta(dlc.TitleId, Cnmt.BuildAddOn(dlc.TitleId, dlc.BaseId, records), DlcMetaSdkVersion);
    }

    private void WriteMeta(ulong titleId, byte[] cnmt, uint? sdkVersion = null)
    {
        var pfs0 = Pfs0Builder.Build([(Cnmt.FileName(titleId, cnmt[0x0C]), new BytesSource(cnmt))]);
        var sections = new NcaSection?[] { NcaSections.Pfs0(pfs0, NcaSections.MetaHashBlockSize, !_options.Plaintext) };
        _nsp.WriteNca(_writer, "Meta", NcaContentType.Meta, titleId, sections, null, ".cnmt.nca",
            sdkVersion: sdkVersion);
    }

    private void PrintSummary(ulong titleId, string nspPath, CompressionSummary? summary)
    {
        Ui.Detail($"Title ID: {titleId:x16}");
        uint sdk = _options.SdkVersion;
        Ui.Detail($"SDK 版本：{(sdk >> 24) & 0xFF}.{(sdk >> 16) & 0xFF}.{(sdk >> 8) & 0xFF}.{sdk & 0xFF}");
        Ui.Detail($"区段加密方式：{(_options.Plaintext ? "不加密" : "常规加密")}");
        Ui.Detail($"密钥世代：{_options.KeyGeneration}");
        Ui.Detail($"密钥区密钥 2：{Convert.ToHexString(_options.KeyAreaKey)}");
        Ui.Detail($"Program NCA 的 RomFS 区段：{(_options.NoRomfs ? "无" : summary is null ? "有（未压缩）" : "有（LZ4 压缩）")}");
        Ui.Detail($"Program NCA 的 Logo 区段：{(_options.NoLogo ? "无" : "有")}");
        Ui.Detail($"HtmlDoc NCA：{(_options.HtmlDocDir is null ? "无" : "有")}");
        Ui.Detail($"LegalInfo NCA：{(_options.LegalInfoDir is null ? "无" : "有")}");
        if (summary is { } s)
        {
            Ui.Detail($"RomFS 大小：{ProgressReporter.Format(s.VirtualSize)}");
            Ui.Detail($"RomFS 压缩为：{ProgressReporter.Format(s.DataSize)}（{s.DataSize * 100.0 / s.VirtualSize:0.0}%，节省 {ProgressReporter.Format(Math.Max(s.VirtualSize - s.DataSize, 0))}）");
            Ui.Detail($"RomFS 块：{s.Lz4Blocks} 个 LZ4，{s.StoredBlocks} 个原样存储（{s.EntryCount} 个表项，块大小 {ProgressReporter.Format(_options.BlockSize)}，级别 {_options.Level}）");
            if (s.SharedBytes > 0)
                Ui.Detail($"RomFS 中的重复数据：{ProgressReporter.Format(s.SharedBytes)}，只存一份");
        }
        Ui.Detail($"已创建 NSP：{nspPath}（{ProgressReporter.Format(new FileInfo(nspPath).Length)}）");
    }

    private sealed record CompressionSummary(long VirtualSize, long DataSize, long Lz4Blocks, long StoredBlocks, int EntryCount, long SharedBytes);
}
