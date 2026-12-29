using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace SwitchNro2NspPack;

/// <summary>Assets found in the optional ASET section appended to an NRO.</summary>
internal sealed record NroAssets(
    byte[]? Icon,
    byte[]? Nacp,
    long RomFsOffset,
    long RomFsLength,
    string? TitleName,
    string? Publisher,
    string? Version);

/// <summary>
/// Converts an NRO homebrew executable directly into an NSO suitable for ExeFS/main.
/// This is what NSP ports of Xbox 360 / Wine emulators do: instead of shipping a
/// hbloader forwarder NSP, they strip the NRO header, LZ4-compress the three segments
/// into a real NSO0, and pair it with a generated main.npdm and control NACP.
/// </summary>
internal static class NroConverter
{
    private const int NsoHeaderSize = 0x100;
    private const uint NsoFlags = 0x3F; // text/ro/data LZ4 compressed + hash checked

    // Standard homebrew NPDM template (1016 bytes), used by hacbrewpack / NRO-to-NSP tools.
    // TitleID at 0x290 / 0x298 (ACID range) and 0x350 (ACI0), title name at 0x20 are patched per build.
    private const string NpdmTemplateBase64 =
        "TUVUQQAAAAAAAAAABwAsAAAAAAAAAAAAAAAAAAAAEAB0M2RvdG0AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAEADAAC4AAAAgAAAALgCAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAvVRzt+8mE7oE4RkmSh3ws4CGlBj7uhHkfwCpPFsn4TNVdLRoYYY17jQYWTtcOYPMcHxwUpgJyspGN8QGXEkJqY8j" +
        "ILv2eO0jBGtg7Br2afUBp6/xBOMT2RlYVX6H4a1UA19Hzmcn+T1hdDwS6oBYpi8rJSm0+q+yB34dueNkVsk4eKbjCNNKFi+XgyNBi41d57SPCrkcm/9tkagR" +
        "orE8vLcFPcXcYOjdXH3L4XTXq7sxxytAI66erfSc4XunkoLifcbfMOB3gjGCoQs6GfaiAU3TwxewQ7hdoqvj5Gm9VyHqzeDF5mUTlmed2I6m4ELxbV1b0lUg" +
        "uR5ZEzwXwiVWx0FDSUS4AQAAAAAAAAEAAAAAAKQIVkEAAQAApAhWQQABQAIAACwAAABwAgAABAAAAIACAAA4AAAAAAAAAAAAAAABAAAA//////////8AAAAA" +
        "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAKgAqAAAAAAAAAAAAAAAAt3MAA8///x/v//8/7///X+///3/v//+f7///v+///9/v/////wsCAP9f" +
        "AAD/PxgA/38AAv//BAAAAAAAAAAAAEFDSTAAAAAAAAAAAAAAAAAAAKQIVkEAAQAAAAAAAAAAQAAAACgAAABwAAAABAAAAIAAAAA4AAAAAAAAAAAAAAABAAAA" +
        "//////////8cAAAADAAAACgAAAAAAAAAAQAAAAAQAAAAAAABAAAAAAAAAACAKgAqAAAAAAAAAAAAAAAAt3MAA8///x/v//8/7///X+///3/v//+f7///v+//" +
        "/9/v/////wsCAP9fAAD/PxgA/38AAv//BAA=";

    public static byte[] BuildNpdm(ulong titleId, string? titleName)
    {
        byte[] npdm = System.Convert.FromBase64String(NpdmTemplateBase64);
        string name = titleName ?? "Homebrew";
        var ascii = new byte[0x10];
        byte[] nameBytes = Encoding.ASCII.GetBytes(name);
        nameBytes.AsSpan(0, Math.Min(nameBytes.Length, ascii.Length)).CopyTo(ascii);
        ascii.CopyTo(npdm, 0x20);
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(0x290), titleId);
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(0x298), titleId);
        BinaryPrimitives.WriteUInt64LittleEndian(npdm.AsSpan(0x350), titleId);
        return npdm;
    }

    /// <summary>只读取 NRO 的 ASET 图标 / NACP / RomFS 区段，不转换任何代码。</summary>
    public static NroAssets Read(string nroPath)
    {
        if (!File.Exists(nroPath))
            throw new ToolException($"找不到 NRO 文件：{nroPath}");
        using var fs = File.OpenRead(nroPath);
        long len = fs.Length;
        if (len < 0x80)
            throw new ToolException("NRO 文件过小");
        Span<byte> head = stackalloc byte[0x80];
        fs.ReadExactly(head);
        if (!head.Slice(0x10, 4).SequenceEqual("NRO0"u8))
            throw new ToolException("不是有效的 NRO：偏移 0x10 处缺少 NRO0 魔数");
        uint nroSize = BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x18, 4));
        long segEnd = 0;
        for (int i = 0; i < 3; i++)
        {
            long fileOff = BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x20 + i * 8, 4));
            int segSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x24 + i * 8, 4));
            segEnd = Math.Max(segEnd, fileOff + segSize);
        }
        return ReadAssets(fs, nroSize, segEnd, len);
    }

    public static NroAssets Convert(string nroPath, string exefsDir, Action<string>? log = null)
    {
        if (!File.Exists(nroPath))
            throw new ToolException($"找不到 NRO 文件：{nroPath}");
        Directory.CreateDirectory(exefsDir);
        using var fs = File.OpenRead(nroPath);
        long len = fs.Length;
        if (len < 0x80)
            throw new ToolException("NRO 文件过小");

        Span<byte> head = stackalloc byte[0x80];
        fs.ReadExactly(head);
        if (!head.Slice(0x10, 4).SequenceEqual("NRO0"u8))
            throw new ToolException("不是有效的 NRO：偏移 0x10 处缺少 NRO0 魔数");

        uint nroSize = BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x18, 4));
        uint bssSize = BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x38, 4));
        byte[] buildId = head.Slice(0x40, 0x20).ToArray();

        var fileOff = new long[3];
        var segSize = new int[3];
        for (int i = 0; i < 3; i++)
        {
            fileOff[i] = BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x20 + i * 8, 4));
            segSize[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(head.Slice(0x24 + i * 8, 4));
            if (segSize[i] <= 0 || segSize[i] > 512 * 1024 * 1024)
                throw new ToolException($"NRO 段 {i} 大小异常：{segSize[i]}");
            if (fileOff[i] < 0 || fileOff[i] + segSize[i] > len)
                throw new ToolException($"NRO 段 {i} 超出文件范围（偏移 {fileOff[i]}，大小 {segSize[i]}，文件 {len}）");
        }

        bool headerInsideText = fileOff[0] == 0;
        var dstOff = new uint[3]
        {
            0,
            Align((uint)segSize[0], 0x1000),
            Align(Align((uint)segSize[0], 0x1000) + (uint)segSize[1], 0x1000),
        };
        var compSizes = new uint[3];
        var hashes = new byte[3][];
        string mainPath = Path.Combine(exefsDir, "main");

        using (var output = File.Create(mainPath))
        {
            output.Write(new byte[NsoHeaderSize]);
            for (int i = 0; i < 3; i++)
            {
                log?.Invoke($"正在转换 NRO 段 {i + 1}/3（{segSize[i] / (1024 * 1024.0):0.0} MB）…");
                byte[] seg = new byte[segSize[i]];
                fs.Position = fileOff[i];
                fs.ReadExactly(seg);
                if (i == 0 && headerInsideText && seg.Length >= 0x80)
                    Array.Clear(seg, 0x10, 0x70); // remove the NRO0 header that overlapped .text
                hashes[i] = SHA256.HashData(seg);
                byte[] compressed = Lz4Block.Compress(seg);
                compSizes[i] = (uint)compressed.Length;
                output.Write(compressed);
                log?.Invoke($"段 {i + 1}：{segSize[i]} → {compressed.Length} 字节");
            }

            // Build the 0x100-byte NSO0 header and write it at offset 0.
            byte[] hdr = new byte[NsoHeaderSize];
            "NSO0"u8.CopyTo(hdr);
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(0x0C), NsoFlags);
            uint cur = NsoHeaderSize;
            for (int i = 0; i < 3; i++)
            {
                int p = 0x10 + i * 16;
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(p), cur);
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(p + 4), dstOff[i]);
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(p + 8), (uint)segSize[i]);
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(p + 12), i == 2 ? bssSize : 1);
                BinaryPrimitives.WriteUInt32LittleEndian(hdr.AsSpan(0x60 + i * 4), compSizes[i]);
                hashes[i].CopyTo(hdr, 0xA0 + i * 0x20);
                cur += compSizes[i];
            }
            buildId.CopyTo(hdr, 0x40);
            output.Position = 0;
            output.Write(hdr);
        }
        log?.Invoke($"已生成 NSO：{mainPath}（{new FileInfo(mainPath).Length} 字节）");

        return ReadAssets(fs, nroSize, fileOff[2] + segSize[2], len);
    }

    private static NroAssets ReadAssets(FileStream fs, uint nroSize, long segEnd, long fileLen)
    {
        long[] candidates =
        [
            nroSize,
            segEnd,
            Align(segEnd, 0x1000),
            nroSize + 0x80,
            fileLen - 0x38,
        ];
        long aset = -1;
        Span<byte> magic = stackalloc byte[4];
        foreach (long c in candidates)
        {
            if (c < 0 || c + 0x38 > fileLen)
                continue;
            fs.Position = c;
            fs.ReadExactly(magic);
            if (magic.SequenceEqual("ASET"u8))
            {
                aset = c;
                break;
            }
        }
        if (aset < 0)
            return new NroAssets(null, null, 0, 0, null, null, null);

        Span<byte> hdr = stackalloc byte[0x38];
        fs.Position = aset;
        fs.ReadExactly(hdr);
        byte[]? icon = ReadSection(fs, aset, hdr.Slice(0x08, 0x10), fileLen);
        byte[]? nacp = ReadSection(fs, aset, hdr.Slice(0x18, 0x10), fileLen);
        long romOff = 0, romLen = 0;
        ReadExtent(hdr.Slice(0x28, 0x10), aset, fileLen, out romOff, out romLen);

        string? title = null, publisher = null, version = null;
        if (nacp is { Length: >= Nacp.Size })
        {
            var titles = Nacp.Titles(nacp);
            var first = titles.FirstOrDefault(t => t.Name.Length > 0);
            title = first.Name;
            publisher = first.Publisher;
            version = Nacp.DisplayVersion(nacp);
        }
        return new NroAssets(icon, nacp, romOff, romLen, title, publisher, version);
    }

    private static byte[]? ReadSection(FileStream fs, long aset, ReadOnlySpan<byte> extent, long fileLen)
    {
        if (!ReadExtent(extent, aset, fileLen, out long off, out long size) || size <= 0 || size > 64 * 1024 * 1024)
            return null;
        byte[] data = new byte[size];
        fs.Position = off;
        fs.ReadExactly(data);
        return data;
    }

    private static bool ReadExtent(ReadOnlySpan<byte> extent, long aset, long fileLen, out long offset, out long size)
    {
        long rel = BinaryPrimitives.ReadInt64LittleEndian(extent.Slice(0, 8));
        size = BinaryPrimitives.ReadInt64LittleEndian(extent.Slice(8, 8));
        offset = aset + rel;
        return rel >= 0 && size >= 0 && offset >= 0 && offset + size <= fileLen;
    }

    private static uint Align(uint v, uint align) => (v + align - 1) & ~(align - 1);
    private static long Align(long v, long align) => (v + align - 1) & ~(align - 1);
}
