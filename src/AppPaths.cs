namespace SwitchNro2NspPack;

/// <summary>
/// 统一的工作缓存目录：默认放在程序同级的 cache/，避免打包大型 NRO/NSP 时把客户 C 盘临时目录塞爆。
/// 若程序所在目录只读（例如装在 Program Files 且未提权），自动回退到系统临时目录。
/// </summary>
internal static class AppPaths
{
    private static readonly string CacheRoot = Resolve();

    public static string Root => CacheRoot;

    public static string NewTemp(string prefix) =>
        Path.Combine(CacheRoot, prefix + Guid.NewGuid().ToString("N")[..8]);

    private static string Resolve()
    {
        var candidates = new List<string>();
        string? exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
            candidates.Add(Path.GetDirectoryName(exe) ?? "");
        candidates.Add(AppContext.BaseDirectory);

        foreach (string dir in candidates)
        {
            if (dir.Length == 0)
                continue;
            try
            {
                string cache = Path.Combine(dir, "cache");
                Directory.CreateDirectory(cache);
                string probe = Path.Combine(cache, ".probe_" + Guid.NewGuid().ToString("N")[..8]);
                File.WriteAllText(probe, "");
                File.Delete(probe);
                return cache;
            }
            catch { }
        }
        return Path.GetTempPath();
    }

    /// <summary>启动时清理上次异常退出残留的 switchpkg_* 临时文件/目录。</summary>
    public static void CleanStale()
    {
        if (!Directory.Exists(CacheRoot))
            return;
        try
        {
            foreach (string item in Directory.EnumerateFileSystemEntries(CacheRoot, "switchpkg_*"))
            {
                try
                {
                    if (Directory.Exists(item))
                        Directory.Delete(item, true);
                    else
                        File.Delete(item);
                }
                catch { }
            }
        }
        catch { }
    }
}
