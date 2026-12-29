using System.Runtime.InteropServices;

namespace SwitchNro2NspPack;

internal static class GuiProgram
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            AppPaths.CleanStale();
            var gdiPlus = new GdiplusStartupInput { Version = 1 };
            Win32.GdiplusStartup(out _, ref gdiPlus, IntPtr.Zero);
            if (args.Length > 0 && args[0] is "--inspect" or "--unlock" or "--pack" or "--nroinfo" or "--nropaths" or "--nro2nso" or "--forwarder" or "--romfrontend" or "--nspdump" or "--nspdiag" or "--bktrdiag" or "--replaceasset")
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "cli_result.txt"), RunCli(args));
                return 0;
            }
            Win32.SetProcessDpiAwarenessContext(Win32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            Win32.OleInitialize(IntPtr.Zero);
            var controls = new INITCOMMONCONTROLSEX { Size = (uint)Marshal.SizeOf<INITCOMMONCONTROLSEX>(), Classes = 0x4000 };
            Win32.InitCommonControlsEx(ref controls);
            Theme.Refresh();

            var window = new WorkbenchWindow();
            Ui.Sink = window;
            window.Show();
            Ui.Detail($"缓存目录：{AppPaths.Root}（与程序同目录，不占用 C 盘临时空间）");

            while (Win32.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                Win32.TranslateMessage(ref message);
                Win32.DispatchMessageW(ref message);
            }
            return 0;
        }
        catch (Exception e)
        {
            Fatal(e);
            return 1;
        }
    }

    public static void Fatal(Exception e)
    {
        Win32.MessageBoxW(IntPtr.Zero, $"程序发生意外错误。\n\n{e.GetType().Name}: {e.Message}\n\n{e.StackTrace}", AppInfo.Name, Win32.MB_OK | Win32.MB_ICONERROR);
        Environment.Exit(1);
    }

    private static List<string> RunCli(string[] args)
    {
        string keys = PackService.DetectKeys().FirstOrDefault() ?? "";
        try
        {
            if (args[0] == "--inspect")
            {
                if (args.Length < 2)
                    return ["用法：--inspect <nsp> [prod.keys]"];
                if (args.Length > 2)
                    keys = args[2];
                return PackService.InspectNsp(args[1], keys);
            }
            if (args[0] == "--nroinfo")
            {
                if (args.Length < 2)
                    return ["用法：--nroinfo <nro>"];
                try
                {
                    var assets = NroConverter.Read(args[1]);
                    return [
                        $"标题：{assets.TitleName ?? "(空)"}",
                        $"发行商：{assets.Publisher ?? "(空)"}",
                        $"版本：{assets.Version ?? "(空)"}",
                        $"图标：{assets.Icon?.Length ?? 0} 字节",
                        $"NACP：{assets.Nacp?.Length ?? 0} 字节",
                        $"RomFS：{assets.RomFsOffset} @ {assets.RomFsLength} 字节",
                    ];
                }
                catch (Exception e) { return ["ERROR: " + e.Message]; }
            }
            if (args[0] == "--nropaths")
            {
                if (args.Length < 2)
                    return ["用法：--nropaths <nro> [输出名称]"];
                var bytes = File.ReadAllBytes(args[1]);
                string? stem = args.Length > 2 ? args[2] : null;
                var lines = new List<string> { $"文件：{args[1]}（{bytes.Length} 字节）" };
                foreach (var target in new[] { PathRewriter.Target.Nsp, PathRewriter.Target.SdCard })
                {
                    var r = PathRewriter.RewriteNro(bytes, target, stem);
                    lines.Add(target == PathRewriter.Target.Nsp ? "=== 目标 romfs:/ 路径检查 ===" : "=== 目标 sdmc:/ 路径检查 ===");
                    lines.AddRange(r.Hits.Select(h => $"  [{h.Offset:X}] {h.Text}"));
                    lines.Add($"改写 {r.Changes.Count} 处：");
                    lines.AddRange(r.Changes.Select(c => "  " + c));
                    if (r.ExpectedFolder is not null)
                        lines.Add($"  需要按 NRO 内路径命名输出：/switch/{r.ExpectedFolder}/{r.ExpectedNroName}");
                }
                return lines;
            }
            if (args[0] == "--nro2nso")
            {
                if (args.Length < 3)
                    return ["用法：--nro2nso <nro> <输出的main(NSO)>"];
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
                string temp = AppPaths.NewTemp("switchpkg_nro2nso_");
                try
                {
                    NroConverter.Convert(args[1], temp);
                    File.Copy(Path.Combine(temp, "main"), args[2], true);
                    return [$"已生成 NSO：{args[2]}（{new FileInfo(args[2]).Length} 字节）"];
                }
                finally { try { Directory.Delete(temp, true); } catch { } }
            }
            if (args[0] == "--forwarder")
            {
                if (args.Length < 3)
                    return ["用法：--forwarder <nro或目录> <输出目录> [prod.keys] [输出名称] [sdmc:/switch/.../x.nro] [--tid=...] [--args=...] [--cores=3|4] [--bits=36|39] [--title=...] [--publisher=...] [--displayver=...]"];
                var opt = args.Skip(3).Where(a => a.StartsWith("--")).Select(a => a.Split('=', 2))
                    .Where(a => a.Length == 2).ToDictionary(a => a[0].TrimStart('-'), a => a[1], StringComparer.OrdinalIgnoreCase);
                string Get(string k) => opt.TryGetValue(k, out var v) ? v : "";
                string posKeys = args.Length > 3 && !args[3].StartsWith("--") ? args[3] : keys;
                string? posName = args.Length > 4 && !args[4].StartsWith("--") ? args[4] : null;
                string? posSdmc = args.Length > 5 && !args[5].StartsWith("--") ? args[5] : null;
                ulong tid = Get("tid").Length > 0 ? PackService.ParseTitleId(Get("tid")) : 0;
                var job = new PackJob(PackMode.Forwarder, posKeys, args[1], args[2], posName ?? "", tid,
                    0, 1, 1, 1, 0, false,
                    Get("title").Length > 0 ? Get("title") : null,
                    Get("publisher").Length > 0 ? Get("publisher") : null,
                    SdmcPath: posSdmc, ForwarderArgs: Get("args").Length > 0 ? Get("args") : null,
                    DisplayVersion: Get("displayver").Length > 0 ? Get("displayver") : null,
                    CpuCores: Get("cores") == "4" ? 4 : 3,
                    AddressSpaceBits: Get("bits") == "39" ? 39 : 36,
                    ProfileSelection: Get("profile") == "1");
                var outputs = PackService.Run(job);
                return outputs;
            }
            if (args[0] == "--romfrontend")
            {
                if (args.Length < 3)
                    return ["用法：--romfrontend <.lpl或ROM或目录> <输出目录> [prod.keys] [输出名称] [--core=retroarch/cores/core.nro] [--rompath=roms/rom_name.ext] [--args=--fullscreen] [--screenshot=0|1] [--videocapture=0|1] [--displayver=1.0.0] [--cores=3|4] [--bits=36|39] [--publisher=...]"];
                var opt = args.Skip(3).Where(a => a.StartsWith("--")).Select(a => a.Split('=', 2))
                    .Where(a => a.Length == 2).ToDictionary(a => a[0].TrimStart('-'), a => a[1], StringComparer.OrdinalIgnoreCase);
                string Get(string k) => opt.TryGetValue(k, out var v) ? v : "";
                string posKeys = args.Length > 3 && !args[3].StartsWith("--") ? args[3] : keys;
                string? posName = args.Length > 4 && !args[4].StartsWith("--") ? args[4] : null;
                var job = new PackJob(PackMode.RomFrontend, posKeys, args[1], args[2], posName ?? "", 0,
                    0, 1, 1, 1, 0, false,
                    Get("title").Length > 0 ? Get("title") : null,
                    Get("publisher").Length > 0 ? Get("publisher") : null,
                    SdmcPath: Get("rompath").Length > 0 ? Get("rompath") : null,
                    ForwarderArgs: Get("args").Length > 0 ? Get("args") : null,
                    DisplayVersion: Get("displayver").Length > 0 ? Get("displayver") : null,
                    CpuCores: Get("cores") == "4" ? 4 : 3,
                    AddressSpaceBits: Get("bits") == "39" ? 39 : 36,
                    Screenshot: Get("screenshot") != "0",
                    VideoCapture: Get("videocapture") != "0",
                    ProfileSelection: Get("profile") == "1",
                    RetroArchNroPath: Get("ranro").Length > 0 ? Get("ranro") : null,
                    RetroArchCorePath: Get("core").Length > 0 ? Get("core") : null);
                return PackService.Run(job);
            }
            if (args[0] == "--nspdiag")
            {
                if (args.Length < 2)
                    return ["用法：--nspdiag <nsp> [prod.keys]"];
                if (args.Length > 2)
                    keys = args[2];
                return NspDiagnostics.DumpRaw(args[1], keys);
            }
            if (args[0] == "--bktrdiag")
            {
                if (args.Length < 2)
                    return ["用法：--bktrdiag <nsp> [prod.keys]"];
                if (args.Length > 2)
                    keys = args[2];
                return NspDiagnostics.DumpBktr(args[1], keys);
            }
            if (args[0] == "--nspdump")
            {
                if (args.Length < 3)
                    return ["用法：--nspdump <nsp> <输出目录> [prod.keys]"];
                if (args.Length > 3)
                    keys = args[3];
                return NspDiagnostics.DumpExefs(args[1], args[2], keys);
            }
            if (args[0] == "--replaceasset")
            {
                if (args.Length < 4)
                    return ["用法：--replaceasset <源目录> <icon|logo|movie> <图片路径>"];
                var kind = args[2].ToLowerInvariant() switch
                {
                    "icon" => AssetKind.Icon,
                    "logo" => AssetKind.Logo,
                    _ => AssetKind.StartupMovie,
                };
                return [AssetService.Replace(args[1], kind, args[3])];
            }
            if (args[0] == "--pack")
            {
                var map = args.Skip(1).Select(a => a.Split('=', 2))
                    .Where(a => a.Length == 2)
                    .ToDictionary(a => a[0].TrimStart('-'), a => a[1], StringComparer.OrdinalIgnoreCase);
                string Get(string k, string fallback = "") => map.TryGetValue(k, out var v) ? v : fallback;
                string? Opt(string k) => Get(k).Length > 0 ? Get(k) : null;
                if (Get("keys").Length > 0)
                    keys = Get("keys");
                var mode = Enum.Parse<PackMode>(Get("mode", "Base"), true);
                var style = Get("namestyle", "standard").ToLowerInvariant() switch
                {
                    "legacy" => UnlockerNaming.LegacyUnlock,
                    "indexed" => UnlockerNaming.IndexedDlc,
                    _ => UnlockerNaming.StandardDlc,
                };
                var tidMode = Get("tidmode", "sequential").ToLowerInvariant() switch
                {
                    "stride" => UnlockerTidMode.Stride,
                    "custom" or "slots" => UnlockerTidMode.Custom,
                    "scan" => UnlockerTidMode.Scan,
                    _ => UnlockerTidMode.Sequential,
                };
                ulong tid = Get("tid").Length > 0 ? PackService.ParseTitleId(Get("tid")) : 0;
                if (mode is not (PackMode.Forwarder or PackMode.RomFrontend) && tid == 0)
                {
                    string? source = Opt("source");
                    if (mode == PackMode.Update && source is { Length: > 0 } && Directory.Exists(source)
                        && !File.Exists(Path.Combine(source, "exefs", "main.npdm")))
                        return ["ERROR: 源目录无 exefs/main.npdm（纯 RomFS 补丁），请通过 --tid= 填写本体 TitleID（末三位 000）"];
                    return ["ERROR: 请填写 --tid=..."];
                }
                uint requiredSystem = PackService.ParseFirmware(Get("fw", "23.5.0"));
                int g = int.TryParse(Get("gen", "1"), out int parsedGen) ? parsedGen : 1;
                var job = new PackJob(mode, keys, Get("source"), Get("out"), Get("name", "SwitchPkg"),
                    tid,
                    uint.TryParse(Get("version", "65536"), out uint v) ? v : 65536u,
                    int.TryParse(Get("dlc", "1"), out int di) ? di : 1,
                    int.TryParse(Get("count", "1"), out int dc) ? dc : 1,
                    g,
                    requiredSystem,
                    Get("compress", "0") == "1", Opt("title"), Opt("publisher"), style,
                    tidMode,
                    int.TryParse(Get("stride", "1"), out int st) ? st : 1,
                    Get("slots"), Get("scan"),
                    Get("displayver").Length > 0 ? Get("displayver") : null,
                    SdmcPath: Get("sdmcpath").Length > 0 ? Get("sdmcpath") : null,
                    ForwarderArgs: Get("args").Length > 0 ? Get("args") : null,
                    CpuCores: Get("cores") == "4" ? 4 : 3,
                    AddressSpaceBits: Get("bits") == "39" ? 39 : 36,
                    Screenshot: Get("screenshot") != "0",
                    VideoCapture: Get("videocapture") != "0",
                    ProfileSelection: Get("profile") == "1",
                    RetroArchNroPath: Get("ranro").Length > 0 ? Get("ranro") : null,
                    RetroArchCorePath: Get("core").Length > 0 ? Get("core") : null,
                    BaseProgramNca: Opt("baseprogramnca") ?? Opt("basenca"));
                return PackService.Run(job);
            }
            if (args.Length < 4)
                return ["用法：--unlock <输出目录> <本体TitleID> <数量> [prod.keys] [名称前缀]"];
            if (args.Length > 4)
                keys = args[4];
            string unlockName = args.Length > 5 ? args[5] : "Unlock";
            var unlockJob = new PackJob(PackMode.DlcUnlocker, keys, null, args[1], unlockName,
                PackService.ParseTitleId(args[2]), 0, 1, int.Parse(args[3]), 1,
                PackService.ParseFirmware("1.0.0"), false, null, null);
            return PackService.Run(unlockJob);
        }
        catch (Exception e)
        {
            return ["ERROR: " + e.Message];
        }
    }
}
