using System.Buffers.Binary;
using System.Security.Cryptography;

namespace SwitchNro2NspPack;

/// <summary>
/// Builds an official BKTR indirect RomFS patch section for an update NCA. Only the files supplied in the patch
/// directory are stored in the update; every untouched byte is referenced from the base game's Program NCA through
/// the indirect relocation table, so the console mounts one combined RomFS instead of replacing the whole game.
/// </summary>
internal static class BktrPatch
{
    private const int IndirectEntrySize = 0x14;
    private const int CtrExEntrySize = 0x10;
    private const int RegionAlign = 0x10; // AES-CTR block size; RomFS file offsets are 0x10-aligned
    private const int TableAlign = 0x200;
    private const uint SecureValue = 2; // RomFS section (index 1 + 1), as on official update NCAs
    private const uint Generation = 0; // AES-CTR-Ex subsection generation for patch-side data

    private readonly record struct Region(long Virtual, long Length, long Physical, bool FromPatch)
    {
        public long End => Virtual + Length;
    }

    public static NcaSection Build(NcaFile baseNca, NcaFsSection baseSection, string patchRomfsDir)
    {
        if (baseSection.FsType != NcaFsSection.FsRomFs || baseSection.DataLevelSize <= 0)
            throw new ToolException("本体 Program NCA 缺少可用的 RomFS 段，无法生成 BKTR 增量补丁");
        if (!Directory.Exists(patchRomfsDir))
            throw new ToolException($"找不到补丁 RomFS 目录：{patchRomfsDir}");

        DataSource basePhysical = baseNca.OpenPhysical(baseSection);
        var baseData = new SubSource(basePhysical, baseSection.DataLevelOffset, baseSection.DataLevelSize);
        var baseRom = RomFsArchive.Open(baseData, baseNca.Name);
        var baseFiles = baseRom.Files.ToDictionary(f => f.Path, f => (f.Offset, f.Size), StringComparer.Ordinal);

        var patchFiles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(patchRomfsDir, "*", SearchOption.AllDirectories))
            patchFiles[Path.GetRelativePath(patchRomfsDir, file).Replace('\\', '/')] = file;

        var merged = new List<(string Path, long Size, string? PatchPath, long BaseOffset)>();
        foreach (var (path, (off, size)) in baseFiles)
        {
            if (patchFiles.TryGetValue(path, out string? patch))
                merged.Add((path, new FileInfo(patch).Length, patch, -1));
            else
                merged.Add((path, size, null, off));
        }
        foreach (var (path, patch) in patchFiles)
        {
            if (!baseFiles.ContainsKey(path))
                merged.Add((path, new FileInfo(patch).Length, patch, -1));
        }
        merged.Sort((a, b) => RomFsKey(a.Path).AsSpan().SequenceCompareTo(RomFsKey(b.Path)));

        var entries = new List<(string path, DataSource data)>(merged.Count);
        foreach (var f in merged)
        {
            DataSource src = f.PatchPath is not null
                ? new FileSource(f.PatchPath, f.Size)
                : new SubSource(basePhysical, baseSection.DataLevelOffset + f.BaseOffset, f.Size);
            entries.Add((f.Path, src));
        }
        var (virtualRomfs, map) = RomFsBuilder.BuildFromWithMap(entries, baseRom.Directories);
        long romfsSize = virtualRomfs.Length;
        long virtualDataSize = romfsSize + IvfcBuilder.PadSize(romfsSize);
        long hashLevelsSize = IvfcBuilder.HashLevelsSize(romfsSize);
        long virtualSectionSize = hashLevelsSize + virtualDataSize;

        var byPath = merged.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var dataView = new ConcatSource().Add(virtualRomfs).Add(new ZeroSource(virtualDataSize - romfsSize));

        // Every indirect entry must start on a 0x10 boundary: the console's AES-CTR / AES-CTR-Ex storages
        // reject unaligned physical offsets, and every read into a region starts at an aligned virtual offset.
        // Patch regions therefore cover whole AES blocks; a base file whose length is not block-aligned is split
        // into an aligned base range plus a small patch range holding its trailing bytes.
        var regions = new List<Region>();
        var patchSources = new List<DataSource>();
        long physPos = 0;
        void AddRegion(long virt, long length, bool fromPatch, long physical)
        {
            if (length <= 0) return;
            if (!fromPatch && regions.Count > 0)
            {
                var last = regions[^1];
                if (!last.FromPatch && last.End == virt && last.Physical + last.Length == physical)
                {
                    regions[^1] = last with { Length = last.Length + length };
                    return;
                }
            }
            regions.Add(new Region(virt, length, physical, fromPatch));
        }
        void AddPatch(long virt, DataSource source)
        {
            long length = source.Length;
            if (length <= 0) return;
            long physical = physPos;
            physPos += length;
            regions.Add(new Region(virt, length, physical, true));
            patchSources.Add(source);
        }
        void PatchView(long virt, long start, long length) =>
            AddPatch(virt, length > 0 ? new SubSource(dataView, start, length) : new ZeroSource(0));

        // [0, hashLevelsSize) holds the new IVFC hash levels; its source is filled in once the hash tree is built.
        AddPatch(0, new ZeroSource(hashLevelsSize));
        long dataPos = 0;
        PatchView(hashLevelsSize, dataPos, map.HeaderSize);
        dataPos = Align(map.HeaderSize, RegionAlign);
        foreach (var f in map.Files.OrderBy(f => f.Offset))
        {
            if (f.Offset > dataPos)
            {
                PatchView(hashLevelsSize + dataPos, dataPos, f.Offset - dataPos);
                dataPos = f.Offset;
            }
            var meta = byPath[f.Path];
            long next = Align(f.Offset + f.Size, RegionAlign);
            if (meta.PatchPath is not null)
            {
                PatchView(hashLevelsSize + f.Offset, f.Offset, next - f.Offset);
            }
            else
            {
                long alignedBase = f.Size & ~(RegionAlign - 1);
                long basePhys = baseSection.DataLevelOffset + meta.BaseOffset;
                if (alignedBase > 0)
                    AddRegion(hashLevelsSize + f.Offset, alignedBase, false, basePhys);
                long tail = f.Size - alignedBase;
                if (tail > 0)
                {
                    var sector = new byte[RegionAlign];
                    basePhysical.Read(basePhys + alignedBase, sector, 0, (int)tail);
                    AddPatch(hashLevelsSize + f.Offset + alignedBase, new BytesSource(sector));
                }
            }
            dataPos = next;
        }
        // RomFS table offsets are only 4-byte aligned, so cover the whole tail (tables + padding) as one
        // sector-aligned patch region instead of splitting at the individual table offsets.
        PatchView(hashLevelsSize + dataPos, dataPos, virtualDataSize - dataPos);

        if (regions.Count == 0 || regions[0].Virtual != 0 || regions[^1].End != virtualSectionSize)
            throw new ToolException("BKTR 补丁区间未能完整覆盖虚拟 RomFS");
        for (int i = 1; i < regions.Count; i++)
        {
            if (regions[i].Virtual != regions[i - 1].End)
                throw new ToolException("BKTR 补丁区间存在空洞");
            if (regions[i].Virtual % RegionAlign != 0 || regions[i].Length % RegionAlign != 0)
                throw new ToolException("BKTR 补丁区间未按扇区对齐");
        }

        var indirect = regions;
        var indirectHeader = new byte[0x10];
        BucketTree.WriteHeader(indirectHeader, indirect.Count);
        var indirectTable = BucketTree.BuildTable(indirect.Count, IndirectEntrySize, virtualSectionSize, (e, i) =>
        {
            var r = indirect[i];
            BinaryPrimitives.WriteInt64LittleEndian(e, r.Virtual);
            BinaryPrimitives.WriteInt64LittleEndian(e[8..], r.Physical);
            BinaryPrimitives.WriteInt32LittleEndian(e[0x10..], r.FromPatch ? 1 : 0);
        });

        long indirectOffset = Align(physPos, TableAlign);
        long ctrExOffset = Align(indirectOffset + indirectTable.Length, TableAlign);
        var ctrExTable = BucketTree.BuildTable(1, CtrExEntrySize, ctrExOffset, (e, _) =>
        {
            BinaryPrimitives.WriteInt64LittleEndian(e, 0);
            e[8] = 0; // 0 = encrypted with the subsection's AES-CTR counter
            BinaryPrimitives.WriteInt32LittleEndian(e[0xC..], (int)Generation);
        });

        DataSource BuildPhysical(DataSource? hashLevelsSource)
        {
            var concat = new ConcatSource();
            for (int i = 0; i < patchSources.Count; i++)
                concat.Add(i == 0 && hashLevelsSource is not null ? hashLevelsSource : patchSources[i]);
            concat.Add(new ZeroSource(indirectOffset - concat.Length));
            concat.Add(new BytesSource(indirectTable));
            concat.Add(new ZeroSource(ctrExOffset - concat.Length));
            concat.Add(new BytesSource(ctrExTable));
            return concat;
        }

        var logical = new IndirectSource(basePhysical, BuildPhysical(null), indirectTable, indirectHeader, "BKTR patch");
        byte[] level5 = BuildLevel5Hashes(baseSection, basePhysical, logical, indirect, hashLevelsSize, virtualDataSize);
        var ivfc = IvfcBuilder.FinishLevel5(level5, romfsSize);
        // 官方 BKTR 更新段的 aes_ctr_upper_iv.generation 为 0、secure_value 为 sectionIndex+1；
        // CTR-Ex 表项的 generation 也为 0，所以整段与表共用同一 upper IV，不做分段 IV 切换。
        ulong sectionUpperIv = (ulong)SecureValue << 32;
        var fsHeader = NcaSections.PatchRomFsHeader(ivfc, sectionUpperIv, SecureValue,
            indirectOffset, indirectTable.Length, indirect.Count,
            ctrExOffset, ctrExTable.Length, 1);
        return new NcaSection
        {
            FsHeader = fsHeader,
            Data = BuildPhysical(new BytesSource(ivfc.HashLevels)),
            Encrypted = true,
            UpperIv = sectionUpperIv,
        };
    }

    /// <summary>Reuses the base game's lowest IVFC hash level wherever the virtual bytes match the base at the same offset.</summary>
    private static byte[] BuildLevel5Hashes(NcaFsSection baseSection, DataSource basePhysical, DataSource logical,
        List<Region> indirect, long hashLevelsSize, long virtualDataSize)
    {
        long baseLevel5At = BinaryPrimitives.ReadInt64LittleEndian(baseSection.Header.AsSpan(0x18 + 4 * 0x18));
        long baseLevel5Size = BinaryPrimitives.ReadInt64LittleEndian(baseSection.Header.AsSpan(0x18 + 4 * 0x18 + 8));
        var baseLevel5 = new byte[baseLevel5Size];
        basePhysical.Read(baseLevel5At, baseLevel5, 0, baseLevel5.Length);

        var dirty = new List<(long Start, long End)>();
        foreach (var r in indirect)
        {
            if (!r.FromPatch && r.Physical - baseSection.DataLevelOffset == r.Virtual - hashLevelsSize)
                continue;
            dirty.Add((r.Virtual, r.End));
        }
        dirty.Sort((a, b) => a.Start.CompareTo(b.Start));

        int blockCount = checked((int)((virtualDataSize + IvfcBuilder.BlockSize - 1) / IvfcBuilder.BlockSize));
        var level5 = new byte[blockCount * 0x20];
        var block = new byte[IvfcBuilder.BlockSize];
        int d = 0;
        for (int i = 0; i < blockCount; i++)
        {
            long start = hashLevelsSize + (long)i * IvfcBuilder.BlockSize;
            long end = start + IvfcBuilder.BlockSize;
            while (d < dirty.Count && dirty[d].End <= start) d++;
            bool canReuse = (long)i * 0x20 + 0x20 <= baseLevel5.Length &&
                (d >= dirty.Count || dirty[d].Start >= end);
            if (canReuse)
                Array.Copy(baseLevel5, i * 0x20, level5, i * 0x20, 0x20);
            else
            {
                logical.Read(start, block, 0, block.Length);
                SHA256.HashData(block, level5.AsSpan(i * 0x20, 0x20));
            }
        }
        return level5;
    }

    private static byte[] RomFsKey(string path)
    {
        var bytes = new List<byte>();
        foreach (var part in path.Split('/'))
        {
            if (bytes.Count > 0) bytes.Add((byte)'\\');
            bytes.AddRange(System.Text.Encoding.UTF8.GetBytes(part));
        }
        return [.. bytes];
    }

    private static long Align(long value, long alignment) => (value + alignment - 1) & ~(alignment - 1);
}
