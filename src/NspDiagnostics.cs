using System.Buffers.Binary;

namespace SwitchNro2NspPack;

/// <summary>快速诊断：只列出 NSP 的 Program / CNMT 内容，并导出各 Program 的 ExeFS（main 与 main.npdm），不展开巨大的 RomFS。</summary>
internal static class NspDiagnostics
{
    /// <summary>逐 NCA 输出原始头与 CNMT 明文，不需要同目录本体，用于对照两个 NSP 的打包差异。</summary>
    public static List<string> DumpRaw(string nspPath, string keysPath)
    {
        var keyset = Keyset.Load(keysPath);
        var lines = new List<string>();
        using var archive = new GameArchive(nspPath);
        var tickets = new TicketStore(keyset);
        tickets.AddFrom(archive);
        lines.Add($"FILE {Path.GetFileName(nspPath)} bytes={new FileInfo(nspPath).Length} entries={archive.Entries.Count}");
        foreach (var entry in archive.Entries)
        {
            lines.Add($"  PFS0 {entry.Name} size={entry.Size}");
            if (!entry.Name.EndsWith(".nca", StringComparison.OrdinalIgnoreCase)) continue;
            var nca = new NcaFile(archive.Open(entry), entry.Name, keyset, tickets);
            lines.Add($"    NCA type={nca.ContentType} progId={nca.ProgramId:x16} idx={nca.ContentIndex} gen={nca.Header[0x206]}/{nca.Header[0x220]} sdk=0x{nca.SdkVersion:x8} rights={nca.HasRightsId}");
            for (int i = 0; i < nca.Sections.Length; i++)
            {
                var s = nca.Sections[i];
                if (s is null) continue;
                lines.Add($"    sec{i} fs={s.FsType} hash={s.HashType} enc={s.Encryption} size={s.Size} comp={s.HasCompression} indirect={s.HasIndirect} sparse={s.HasSparse}");
                if (nca.ContentType == NcaContentType.Control && s.FsType == NcaFsSection.FsRomFs)
                {
                    try
                    {
                        var img = nca.OpenRomFsImage(s, null, verify: false);
                        try
                        {
                            var rom = RomFsArchive.Open(img, nca.Name);
                            foreach (var f in rom.Files)
                            {
                                if (!f.Path.EndsWith("control.nacp", StringComparison.OrdinalIgnoreCase)) continue;
                                var nacp = new byte[f.Size];
                                img.Read(f.Offset, nacp, 0, nacp.Length);
                                var titles = Nacp.Titles(nacp);
                                lines.Add($"      NACP size={nacp.Length} fmt={(nacp.Length > 0x3215 ? nacp[0x3215] : 0)} displayVer={Nacp.DisplayVersion(nacp)} logoHandling=0x{(nacp.Length > 0x30F1 ? nacp[0x30F1] : 0):x2} presence={BinaryPrimitives.ReadUInt64LittleEndian(nacp.AsSpan(0x3038)):x16} saveOwner={BinaryPrimitives.ReadUInt64LittleEndian(nacp.AsSpan(0x3078)):x16} aocBase={BinaryPrimitives.ReadUInt64LittleEndian(nacp.AsSpan(0x3070)):x16}");
                                for (int ti = 0; ti < Math.Min(3, titles.Count); ti++)
                                    lines.Add($"      NACP TITLE[{ti}] name='{titles[ti].Name}' publisher='{titles[ti].Publisher}'");
                                break;
                            }
                        }
                        finally { img.Release(); }
                    }
                    catch (Exception e) { lines.Add($"      NACP ERROR {e.Message}"); }
                }
                if (nca.ContentType == NcaContentType.Program && s.FsType == NcaFsSection.FsRomFs && s.Size > 0 && s.Size < 4 * 1024 * 1024)
                {
                    try
                    {
                        var img = nca.OpenRomFsImage(s, null, verify: false);
                        try
                        {
                            var rom = RomFsArchive.Open(img, nca.Name);
                            foreach (var f in rom.Files)
                            {
                                if (f.Size > 4096) continue;
                                var data = new byte[f.Size];
                                img.Read(f.Offset, data, 0, data.Length);
                                lines.Add($"      ROMFS {f.Path} = {System.Text.Encoding.UTF8.GetString(data).Replace("\0", "")}");
                            }
                        }
                        finally { img.Release(); }
                    }
                    catch (Exception e) { lines.Add($"      ROMFS ERROR {e.Message}"); }
                }
                if (s.FsType != NcaFsSection.FsPartition) continue;
                var pfs0 = nca.OpenPfs0(s, null, verify: false);
                foreach (var f in pfs0.Files)
                {
                    lines.Add($"      EXEFS {f.Name} size={f.Size}");
                    if (!f.Name.EndsWith(".cnmt", StringComparison.OrdinalIgnoreCase)) continue;
                    byte[] raw = pfs0.ReadAll(f);
                    int ext = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x0E));
                    int count = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x10));
                    int metas = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x12));
                    uint reqDl = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x18));
                    // Application / Patch 的 0x28 是 RequiredSystemVersion；AddOnContent 的 0x28 是 RequiredApplicationVersion。
                    uint reqSystem = raw[0xC] switch
                    {
                        0x80 or 0x81 when ext >= 0xC => BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x28)),
                        0x82 => reqDl,
                        _ => 0,
                    };
                    uint reqAppVer = raw[0xC] == 0x82 && ext >= 0xC
                        ? BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(0x28)) : 0;
                    lines.Add($"      CNMT id={BinaryPrimitives.ReadUInt64LittleEndian(raw):x16} ver={BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(8))} type=0x{raw[0xC]:x2} ext={ext} contentCount={count} metaCount={metas} attr=0x{raw[0x14]:x2} reqDl=0x{reqDl:x8} reqSystem=0x{reqSystem:x8} reqAppVer=0x{reqAppVer:x8}");
                    if (ext > 0 && ext <= raw.Length - 0x20)
                        lines.Add($"      EXT {Convert.ToHexString(raw.AsSpan(0x20, ext))}");
                    for (int c = 0; c < count && 0x20 + ext + (c + 1) * 0x38 <= raw.Length; c++)
                    {
                        var r = raw.AsSpan(0x20 + ext + c * 0x38, 0x38);
                        long size = 0;
                        for (int b = 4; b >= 0; b--) size = (size << 8) | r[0x30 + b];
                        lines.Add($"        REC[{c}] type={r[0x36]} idOff={r[0x37]} size={size} attr=0x{r[0x35]:x2} cid={Convert.ToHexString(r.Slice(0x20, 0x10)).ToLowerInvariant()} hash={Convert.ToHexString(r.Slice(0, 16)).ToLowerInvariant()}");
                    }
                }
            }
        }
        return lines;
    }

    public static List<string> DumpExefs(string nspPath, string outDir, string keysPath)
    {
        if (!File.Exists(nspPath)) throw new ToolException($"找不到 NSP：{nspPath}");
        if (!File.Exists(keysPath)) throw new ToolException($"找不到密钥：{keysPath}");
        var keyset = Keyset.Load(keysPath);
        // 单独诊断 UPD 时，TitleSet.Load 需要同目录的本体 BASE 才能解析 Patch CNMT。
        string dir = Path.GetDirectoryName(Path.GetFullPath(nspPath))!;
        var inputs = Directory.EnumerateFiles(dir, "*.nsp")
            .Concat(Directory.EnumerateFiles(dir, "*.xci"))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!inputs.Contains(nspPath, StringComparer.OrdinalIgnoreCase))
            inputs = [.. inputs, nspPath];
        using var set = TitleSet.Load(inputs, keyset);
        var lines = new List<string>();
        Directory.CreateDirectory(outDir);

        foreach (var job in set.Jobs)
        {
            lines.Add($"TITLE {job.Main.Meta.TitleId:x16} type=0x{job.Main.Meta.Type:x2} ver={job.Main.Meta.Version} contents={job.Contents.Count}");
            foreach (var c in job.Contents)
            {
                var primary = c.Primary;
                lines.Add($"  CONTENT type={c.Type} idOffset={c.IdOffset} ncaType={primary.ContentType} progId={primary.ProgramId:x16} size={primary.Header.Length}");
                if (primary.ContentType != NcaContentType.Program) continue;
                for (int i = 0; i < primary.Sections.Length; i++)
                {
                    var src = c.SectionAt(i);
                    if (src is null) continue;
                    var section = src.Value.Section;
                    lines.Add($"    sec{i} fsType={section.FsType} hashType={section.HashType} size={section.Size} enc={section.Encryption}");
                    if (section.FsType != NcaFsSection.FsPartition) continue;
                    var pfs0 = src.Value.Owner.OpenPfs0(section, src.Value.Original, verify: false);
                    string folder = Path.Combine(outDir, $"{primary.ProgramId:x16}_id{c.IdOffset}");
                    Directory.CreateDirectory(folder);
                    foreach (var entry in pfs0.Files)
                    {
                        string dest = Path.Combine(folder, Path.GetFileName(entry.Name));
                        var data = new byte[entry.Size];
                        pfs0.Data.Read(entry.Offset, data, 0, data.Length);
                        File.WriteAllBytes(dest, data);
                        lines.Add($"      FILE {entry.Name} {data.Length} B -> {dest}");
                    }
                }
            }
        }
        foreach (var p in set.Problems)
            lines.Add($"PROBLEM: {p.Message}");
        return lines;
    }

    /// <summary>逐段输出 BKTR / IVFC / PatchInfo 原始字段与桶树节点，用于对照官方更新与自制更新的间接表结构。</summary>
    public static List<string> DumpBktr(string nspPath, string keysPath)
    {
        var keyset = Keyset.Load(keysPath);
        var lines = new List<string>();
        using var archive = new GameArchive(nspPath);
        var tickets = new TicketStore(keyset);
        tickets.AddFrom(archive);
        lines.Add($"FILE {Path.GetFileName(nspPath)} bytes={new FileInfo(nspPath).Length} entries={archive.Entries.Count}");
        foreach (var entry in archive.Entries)
        {
            if (!entry.Name.EndsWith(".nca", StringComparison.OrdinalIgnoreCase)) continue;
            var nca = new NcaFile(archive.Open(entry), entry.Name, keyset, tickets);
            if (nca.ContentType != NcaContentType.Program && nca.ContentType != NcaContentType.Manual) continue;
            for (int i = 0; i < nca.Sections.Length; i++)
            {
                var s = nca.Sections[i];
                if (s is null) continue;
                lines.Add($"  NCA {entry.Name} type={nca.ContentType} prog={nca.ProgramId:x16} gen={nca.Header[0x206]}/{nca.Header[0x220]} sdk=0x{nca.SdkVersion:x8} sec{i} fs={s.FsType} hash={s.HashType} enc={s.Encryption} off=0x{s.Offset:x} size=0x{s.Size:x} upperIv=0x{s.UpperIv:x16} secureVal={s.SecureValue}");
                if (s.HashType == 3)
                {
                    int levels = BinaryPrimitives.ReadInt32LittleEndian(s.Header.AsSpan(0x14));
                    lines.Add($"    IVFC levels={levels} master={Convert.ToHexString(s.Header.AsSpan(0xC8, 0x20))[..16]}");
                    for (int l = 0; l < Math.Min(levels, 7); l++)
                        lines.Add($"      L{l} off=0x{BinaryPrimitives.ReadInt64LittleEndian(s.Header.AsSpan(0x18 + l * 0x18)):x} size=0x{BinaryPrimitives.ReadInt64LittleEndian(s.Header.AsSpan(0x18 + l * 0x18 + 8)):x} order={BinaryPrimitives.ReadInt32LittleEndian(s.Header.AsSpan(0x18 + l * 0x18 + 0x10))}");
                }
                lines.Add($"    patch indirectOffset=0x{s.IndirectOffset:x} indirectSize=0x{s.IndirectSize:x} ctrExOffset=0x{s.CtrExOffset:x} ctrExSize=0x{s.CtrExSize:x} sparseOff=0x{s.SparseTableOffset:x} sparseSize=0x{s.SparseTableSize:x} sparseGen={s.SparseGeneration} compOff=0x{s.CompressionOffset:x} compSize=0x{s.CompressionSize:x}");
                if (s.HasIndirect)
                {
                    DumpTable(lines, "INDIRECT", nca.ReadMetaTable(s, s.IndirectOffset, s.IndirectSize), s.IndirectHeader, 0x14);
                    if (s.CtrExSize > 0)
                        DumpTable(lines, "CTREX", nca.ReadMetaTable(s, s.CtrExOffset, s.CtrExSize), s.CtrExHeader, 0x10);
                }
            }
        }
        return lines;
    }

    private static void DumpTable(List<string> lines, string label, byte[] table, ReadOnlySpan<byte> header, int entrySize)
    {
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
        int count = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
        lines.Add($"    {label} header magic={(char)(magic & 0xFF)}{(char)((magic >> 8) & 0xFF)}{(char)((magic >> 16) & 0xFF)}{(char)((magic >> 24) & 0xFF)} ver={BinaryPrimitives.ReadUInt32LittleEndian(header[4..])} count={count} reserved={BinaryPrimitives.ReadInt32LittleEndian(header[12..])} tableLen=0x{table.Length:x}");
        if (count <= 0 || table.Length < 0x4000) return;
        int nodeSize = 0x4000;
        int offsetsPerNode = (nodeSize - 0x10) / 8;
        int perSet = (nodeSize - 0x10) / entrySize;
        int sets = (count + perSet - 1) / perSet;
        int l2 = sets <= offsetsPerNode ? 0 : (sets + offsetsPerNode - 1 + offsetsPerNode - 2) / offsetsPerNode;
        int nodeStorage = (1 + l2) * nodeSize;
        var l1 = table.AsSpan(0, nodeSize);
        lines.Add($"      geometry sets={sets} l2={l2} perSet={perSet} nodeStorage=0x{nodeStorage:x}");
        lines.Add($"      L1 idx={BinaryPrimitives.ReadInt32LittleEndian(l1)} count={BinaryPrimitives.ReadInt32LittleEndian(l1[4..])} end=0x{BinaryPrimitives.ReadInt64LittleEndian(l1[8..]):x} off0=0x{BinaryPrimitives.ReadInt64LittleEndian(l1[0x10..]):x} off1=0x{BinaryPrimitives.ReadInt64LittleEndian(l1[0x18..]):x}");
        for (int n = 0; n < l2 && (n + 1) * nodeSize <= table.Length; n++)
        {
            var node = table.AsSpan((n + 1) * nodeSize, nodeSize);
            lines.Add($"      L2[{n}] idx={BinaryPrimitives.ReadInt32LittleEndian(node)} count={BinaryPrimitives.ReadInt32LittleEndian(node[4..])} end=0x{BinaryPrimitives.ReadInt64LittleEndian(node[8..]):x} off0=0x{BinaryPrimitives.ReadInt64LittleEndian(node[0x10..]):x}");
        }
        for (int set = 0; set < sets; set++)
        {
            int off = nodeStorage + set * nodeSize;
            if (off + nodeSize > table.Length) { lines.Add($"      SET[{set}] OUT OF RANGE off=0x{off:x}"); break; }
            var node = table.AsSpan(off, nodeSize);
            lines.Add($"      SET[{set}] idx={BinaryPrimitives.ReadInt32LittleEndian(node)} count={BinaryPrimitives.ReadInt32LittleEndian(node[4..])} end=0x{BinaryPrimitives.ReadInt64LittleEndian(node[8..]):x} entry0=0x{BinaryPrimitives.ReadInt64LittleEndian(node[0x10..]):x}");
        }
        int printed = 0;
        BucketTree.EnumerateEntries(table, entrySize, count, label, (idx, e) =>
        {
            if (count <= 200 || idx < 5 || idx >= count - 3)
            {
                string extra = entrySize == 0x14
                    ? $" phys=0x{BinaryPrimitives.ReadInt64LittleEndian(e[8..]):x} fromPatch={BinaryPrimitives.ReadInt32LittleEndian(e[0x10..])}"
                    : $" unenc={e[8]} gen={BinaryPrimitives.ReadInt32LittleEndian(e[0xC..])}";
                lines.Add($"      ENTRY[{idx}] virt=0x{BinaryPrimitives.ReadInt64LittleEndian(e):x}{extra}");
            }
            printed++;
        });
        lines.Add($"      entriesEnumerated={printed}");
    }
}
