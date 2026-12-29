using System.Buffers.Binary;

namespace SwitchNro2NspPack;

/// <summary>Compresses a single raw LZ4 block of arbitrary length (used by NSO segments).</summary>
internal static class Lz4Block
{
    private const int HashBits = 16;
    private const int HashSize = 1 << HashBits;
    private const int MinMatch = 4;
    private const int MfLimit = 12;
    private const int LastLiterals = 5;
    private const int MaxDistance = 65535;

    public static byte[] Compress(ReadOnlySpan<byte> src)
    {
        int n = src.Length;
        var dst = new byte[n + n / 4 + 64];
        int[] table = new int[HashSize];
        int d = 0, anchor = 0, ip = 0;
        int mflimit = n - MfLimit;
        int matchlimit = n - LastLiterals;

        while (ip <= mflimit)
        {
            uint seq = BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(ip, 4));
            int h = (int)((seq * 2654435761u) >> (32 - HashBits));
            int cand = table[h] - 1;
            table[h] = ip + 1;
            int offset = ip - cand;
            if (cand >= 0 && offset <= MaxDistance
                && BinaryPrimitives.ReadUInt32LittleEndian(src.Slice(cand, 4)) == seq)
            {
                int litLen = ip - anchor;
                int token = d++;
                dst[token] = (byte)(Math.Min(litLen, 15) << 4);
                WriteExtra(dst, ref d, litLen - 15);
                src.Slice(anchor, litLen).CopyTo(dst.AsSpan(d));
                d += litLen;

                int matchLen = MinMatch;
                while (ip + matchLen < matchlimit && src[cand + matchLen] == src[ip + matchLen])
                    matchLen++;
                int matchCode = matchLen - MinMatch;
                dst[token] |= (byte)Math.Min(matchCode, 15);
                dst[d++] = (byte)offset;
                dst[d++] = (byte)(offset >> 8);
                WriteExtra(dst, ref d, matchCode - 15);
                ip += matchLen;
                anchor = ip;
            }
            else
            {
                ip++;
            }
        }

        int tail = n - anchor;
        int lastToken = d++;
        dst[lastToken] = (byte)(Math.Min(tail, 15) << 4);
        WriteExtra(dst, ref d, tail - 15);
        src.Slice(anchor, tail).CopyTo(dst.AsSpan(d));
        d += tail;
        return dst[..d];
    }

    /// <summary>解压单个标准 LZ4 block（NSO0 段使用），校验输出长度与偏移合法性。</summary>
    public static byte[] Decompress(ReadOnlySpan<byte> src, int dstSize)
    {
        var dst = new byte[dstSize];
        int ip = 0, d = 0;
        while (ip < src.Length)
        {
            int token = src[ip++];
            int litLen = token >> 4;
            if (litLen == 15)
            {
                int extra;
                do
                {
                    if (ip >= src.Length) throw new ToolException("LZ4 数据截断（字面量长度）");
                    extra = src[ip++];
                    litLen += extra;
                } while (extra == 255);
            }
            if (ip + litLen > src.Length || d + litLen > dstSize)
                throw new ToolException("LZ4 字面量越界");
            src.Slice(ip, litLen).CopyTo(dst.AsSpan(d));
            ip += litLen;
            d += litLen;
            if (ip >= src.Length)
                break;

            if (ip + 2 > src.Length)
                throw new ToolException("LZ4 数据截断（匹配偏移）");
            int offset = src[ip] | (src[ip + 1] << 8);
            ip += 2;
            if (offset == 0 || offset > d)
                throw new ToolException($"LZ4 匹配偏移非法：{offset}");

            int matchLen = (token & 0xF) + MinMatch;
            if ((token & 0xF) == 15)
            {
                int extra;
                do
                {
                    if (ip >= src.Length) throw new ToolException("LZ4 数据截断（匹配长度）");
                    extra = src[ip++];
                    matchLen += extra;
                } while (extra == 255);
            }
            if (d + matchLen > dstSize)
                throw new ToolException("LZ4 匹配输出越界");
            for (int i = 0; i < matchLen; i++)
            {
                // 不要在左侧用 d++：C# 先求值左侧索引，右侧会拿到已递增的 d。
                dst[d] = dst[d - offset];
                d++;
            }
        }
        if (d != dstSize)
            throw new ToolException($"LZ4 解压长度不符：期望 {dstSize}，实际 {d}");
        return dst;
    }

    private static void WriteExtra(byte[] dst, ref int d, int extra)
    {
        if (extra < 0)
            return;
        while (extra >= 255)
        {
            dst[d++] = 255;
            extra -= 255;
        }
        dst[d++] = (byte)extra;
    }
}
