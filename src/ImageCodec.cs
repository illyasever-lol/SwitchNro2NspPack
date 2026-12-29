using System.Runtime.InteropServices;

namespace SwitchNro2NspPack;

/// <summary>GDI+ 图像编解码辅助：用于 icon / NintendoLogo / StartupMovie 的预览与格式尺寸规范化。</summary>
internal static class ImageCodec
{
    // GDI+ 内置编码器 CLSID（MSDN: GetEncoderClsid 示例与 Gdiplusimaging.h）
    public static readonly Guid Jpeg = new("557CF401-1A04-11D3-9A73-0000F81EF32E");
    public static readonly Guid Png = new("557CF406-1A04-11D3-9A73-0000F81EF32E");
    public static readonly Guid Gif = new("557CF402-1A04-11D3-9A73-0000F81EF32E");

    public static Guid EncoderFor(string mime) => mime.ToLowerInvariant() switch
    {
        "image/jpeg" => Jpeg,
        "image/png" => Png,
        "image/gif" => Gif,
        _ => throw new ToolException($"不支持的图像格式：{mime}"),
    };

    public static unsafe bool Info(byte[] data, out int width, out int height, out string format)
    {
        width = height = 0;
        format = "";
        if (data.Length < 12)
            return false;
        if (data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            format = "jpeg";
        else if (data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            format = "png";
        else if (data.AsSpan(0, 6).SequenceEqual("GIF87a"u8) || data.AsSpan(0, 6).SequenceEqual("GIF89a"u8))
            format = "gif";
        else
            return false;

        IntPtr stream = Win32.SHCreateMemStream(data, (uint)data.Length);
        if (stream == IntPtr.Zero)
            return false;
        try
        {
            if (Win32.GdipCreateBitmapFromStream(stream, out IntPtr image) != 0)
                return false;
            try
            {
                if (Win32.GdipGetImageWidth(image, out uint w) != 0 || Win32.GdipGetImageHeight(image, out uint h) != 0)
                    return false;
                width = (int)w;
                height = (int)h;
                return width > 0 && height > 0;
            }
            finally
            {
                Win32.GdipDisposeImage(image);
            }
        }
        finally
        {
            var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(*(void***)stream + 2));
            release(stream);
        }
    }

    /// <summary>把任意 GDI+ 可识别的图片高质量缩放到目标格式与尺寸；JPEG 可指定质量(0-100)。</summary>
    /// <summary>NRO 缺少 ASET 图标时的兜底 JPEG（256×256，≤100KB）。</summary>
    public static byte[] DefaultIcon()
    {
        string temp = AppPaths.NewTemp("switchpkg_icon_");
        Guid encoder = Jpeg;
        try
        {
            if (Win32.GdipCreateBitmapFromScan0(256, 256, 0, 0x26200A, IntPtr.Zero, out IntPtr bmp) != 0)
                throw new ToolException("创建默认图标失败");
            try
            {
                if (Win32.GdipGetImageGraphicsContext(bmp, out IntPtr gr) != 0)
                    throw new ToolException("创建默认图标绘图上下文失败");
                try
                {
                    Win32.GdipCreateSolidFill(0xFF2D6CDF, out IntPtr brush);
                    try { Win32.GdipFillEllipse(gr, brush, 8, 8, 240, 240); }
                    finally { Win32.GdipDeleteBrush(brush); }
                }
                finally { Win32.GdipDeleteGraphics(gr); }
                if (Win32.GdipSaveImageToFile(bmp, temp, ref encoder, IntPtr.Zero) != 0)
                    throw new ToolException("编码默认图标失败");
            }
            finally { Win32.GdipDisposeImage(bmp); }
            return File.ReadAllBytes(temp);
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    public static unsafe byte[] Convert(byte[] data, string mime, int width, int height, int? quality = null)
    {
        Guid encoder = EncoderFor(mime);
        IntPtr stream = Win32.SHCreateMemStream(data, (uint)data.Length);
        if (stream == IntPtr.Zero)
            throw new ToolException("无法读取图片数据");
        string temp = AppPaths.NewTemp("switchpkg_img_");
        try
        {
            if (Win32.GdipCreateBitmapFromStream(stream, out IntPtr full) != 0)
                throw new ToolException("图片格式不受支持，请使用 JPG / PNG / GIF");
            try
            {
                // 显式高质量缩放（GdipGetImageThumbnail 会带来预乘 alpha 色偏与半透明）。
                if (Win32.GdipCreateBitmapFromScan0(width, height, 0, 0x26200A, IntPtr.Zero, out IntPtr fitted) != 0)
                    throw new ToolException("创建目标位图失败");
                try
                {
                    if (Win32.GdipGetImageGraphicsContext(fitted, out IntPtr gr) != 0)
                        throw new ToolException("创建绘图上下文失败");
                    try
                    {
                        Win32.GdipSetInterpolationMode(gr, 7);     // HighQualityBicubic
                        Win32.GdipSetSmoothingMode(gr, 4);         // AntiAlias
                        Win32.GdipSetPixelOffsetMode(gr, 4);       // HighQuality
                        Win32.GdipSetCompositingQuality(gr, 4);    // HighQuality
                        int draw = Win32.GdipDrawImageRectI(gr, full, 0, 0, width, height);
                        if (draw != 0)
                            throw new ToolException($"图片缩放失败（GDI+ 状态 {draw}）");
                    }
                    finally { Win32.GdipDeleteGraphics(gr); }

                    IntPtr parms = IntPtr.Zero;
                    if (quality is { } q && mime == "image/jpeg")
                        parms = BuildJpegParams(Math.Clamp(q, 1, 100));
                    try
                    {
                        int status = Win32.GdipSaveImageToFile(fitted, temp, ref encoder, parms);
                        if (status != 0)
                            throw new ToolException($"图片编码失败（GDI+ 状态 {status}）");
                    }
                    finally { if (parms != IntPtr.Zero) FreeJpegParams(parms); }
                }
                finally { Win32.GdipDisposeImage(fitted); }
            }
            finally { Win32.GdipDisposeImage(full); }
            return File.ReadAllBytes(temp);
        }
        finally
        {
            var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)(*(*(void***)stream + 2));
            release(stream);
            try { File.Delete(temp); } catch { }
        }
    }

    private static readonly Guid EncoderQuality = new("1D5BE4B5-FA4A-452D-9CDD-5DB35105E7EB");

    [StructLayout(LayoutKind.Sequential)]
    private struct EncoderParameter
    {
        public Guid Guid;
        public uint NumberOfValues;
        public uint Type;   // 4 = ULONG
        public IntPtr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EncoderParameters
    {
        public uint Count;
        public IntPtr Parameter;
    }

    private static IntPtr BuildJpegParams(int quality)
    {
        IntPtr value = Marshal.AllocHGlobal(sizeof(long));
        Marshal.WriteInt64(value, quality);
        IntPtr single = Marshal.AllocHGlobal(Marshal.SizeOf<EncoderParameter>());
        Marshal.StructureToPtr(new EncoderParameter { Guid = EncoderQuality, NumberOfValues = 1, Type = 4, Value = value }, single, false);
        IntPtr all = Marshal.AllocHGlobal(Marshal.SizeOf<EncoderParameters>());
        Marshal.StructureToPtr(new EncoderParameters { Count = 1, Parameter = single }, all, false);
        return all;
    }

    private static void FreeJpegParams(IntPtr all)
    {
        var outer = Marshal.PtrToStructure<EncoderParameters>(all);
        var inner = Marshal.PtrToStructure<EncoderParameter>(outer.Parameter);
        Marshal.FreeHGlobal(inner.Value);
        Marshal.FreeHGlobal(outer.Parameter);
        Marshal.FreeHGlobal(all);
    }
}
