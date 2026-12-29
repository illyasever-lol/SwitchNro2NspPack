# SwitchNro2NspPack v1.0.1

> 软件作者主页：https://space.bilibili.com/36010

**v1.0.1 是一次针对 DLC / DLC 解锁器的兼容性修复版本**，解决自制 DLC 与其他内容一起合并打包后实机安装报 `2005-0003 / 0x00000605 filesystem corrupted` 的问题。其余功能与 v1.0 一致。

## 发布物

| 文件 | 说明 |
|---|---|
| `SwitchNro2NspPack.exe` | 唯一发布物，Windows x64 SelfContained 单文件 GUI/CLI；免 `.NET` 运行时、免 `hacpack`、缓存不占 C 盘 |

SHA256：`4a6ba94dd35f9f9230b3d1fe34aca5359aa2edddeda4906d29adc373b8aae0be`

仅需这一个 exe 即可运行；`prod.keys` 请放在 exe 同目录或 `%USERPROFILE%\.switch\`，也可在界面点「选择密钥」。

## 本次修复内容

### DLC / DLC 解锁器 NCA 头字段与官方不一致（安装报 2005-0003）

**现象**：用 v1.0 的「生成 DLC」打包出的 NSP，单独安装可用，但与本体、UPD、其他 DLC 一起用 `hacbrewpacklz-gui_zh` 合并打包后，实机安装报
`2005-0003 / 0x00000605 filesystem corrupted`；换成官方原版 DLC 参与相同合并流程则安装正常。

**定位过程**：用本工具 `--nspdiag` 对照两个约 2.9 GB 的合并包，PFS0 条目数与各 NCA 大小完全一致；再逐字节比对，报错包与正常包中该 DLC 的 Data NCA **除头部 `0x200–0x21F` 这一个 XTS 加密块外，前 8 MB 数据区全同**，说明 RomFS / IVFC / 加密数据都正常，问题只出在 NCA 头的明文元数据被合并工具原样继承。

| 头字段 | 官方 DLC / 正常合并包 | v1.0 自制 DLC / 报错合并包 |
|---|---|---|
| `0x205` ContentType | `5` = Data | `4` = LegalInformation |
| Data NCA `0x21C` SdkAddonVersion | `0x0A040000`（10.4.0） | `0x000B0000`（0.11.0） |
| Meta NCA `0x21C` SdkAddonVersion | `0x0D020000`（13.2.0） | `0x000B0000`（0.11.0） |

项目内部枚举中 `NcaContentType.Data` 实际值是 `4`（对应官方 LegalInformation），`PublicData` 才是 `5`（官方 Data）。CNMT 记录写的是 `type=2 (Data)`，NCA 头却声明成 LegalInformation，再叠加过低的 SDK 版本，HOS 按错误类型/特性解析 NCA，导致文件系统校验失败。

**修复**（`src/Builder.cs`，`src/PackService.cs` 注释同步）：

- `WriteDlc` 的 Data NCA 改用 `NcaContentType.PublicData`（`0x205=5`）；
- Data NCA 传 `sdkVersion=0x0A040000`（10.4.0），Meta NCA 传 `0x0D020000`（13.2.0），与官方 AddOnContent 头一致；
- `WriteMeta` 增加可选 sdk 参数，仅 DLC 路径传入，不影响 BASE / UPD 的既有 SDK 计算；
- CNMT `0x28=0x00010000` 按既有规范保留（该字段是 `RequiredApplicationVersion`，与本故障无关）。

`Dlc`、`DlcUnlocker`、BASE 附带多 DLC 三条路径都经过 `RunDlcOnly → WriteDlc`，因此 **DLC 解锁器存在的同类问题一并修复**。

### 验证

| 项目 | 结果 |
|---|---|
| 修复版重新打包「疯狂兔子：奇遇派对（国行）」`0100770010F6D003` DLC，`--nspdiag` | Data NCA `type=PublicData`、`sdk=0x0a040000`，Meta NCA `sdk=0x0d020000`，与官方 DLC 头一致 |
| DLC 解锁器回归打包 | 同上字段与官方小 DLC 一致 |
| 编译 | 0 错误，重新生成单文件 exe |
| 官方 DLC 与自制 DLC 的 RomFS / IVFC / 加密数据 | 未改动，逐字节一致（本次只修正头元数据） |

### 升级建议

- **使用过 v1.0 的「生成 DLC」或「生成 DLC 解锁器」的用户建议升级**：请用 v1.0.1 重新打包相关 DLC / 解锁器，再参与合并安装；已生成的旧 NSP 需重做。
- 仅打包 BASE / UPD / 插件前端 / ROM 前端的用户不受影响。
- v1.0 与 v1.0.1 功能完全相同，差别只在上述 DLC 头字段与程序版本号（关于页显示 `v1.0.1`）。

## 使用须知

1. UPD 不能脱离 BASE 独立启动，TitleID 为 `Base | 0x800`；安装前请清理同 TitleID 的旧 UPD。
2. 实机运行自制 NSP 需要匹配的 sigpatches 与 `prod.keys`；本工具不含任何密钥、系统固件或游戏内容。
3. 插件前端与 ROM 前端仅保存启动路径，TF 卡上需保留原版 NRO / libretro 核心 / ROM 及其资源目录。
4. 详细操作步骤、性能预设说明、实现原理与编译方式见仓库 [README.md](README.md)。

## 鸣谢与许可

基于 [GNU GPL-2.0-only](LICENSE) 发布，作者原创部分另叠加 [MITNC-1.0 附加排除条款](LICENSE-MITNC-1.0)（见 [LICENSE-ADDITIONAL.md](LICENSE-ADDITIONAL.md)）；核心与界面源自 [hacBrewPackLZ](https://gitlab.com/ismaellozanoperezserrano/hacbrewpacklz)。内嵌 [nx-hbloader](https://github.com/switchbrew/nx-hbloader)（ISC License）。格式与算法参考 Switchbrew Wiki、Atmosphère、LZ4 等，详见 README 第 6 节。
