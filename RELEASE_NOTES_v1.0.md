# SwitchNro2NspPack v1.0

> 软件作者主页：https://space.bilibili.com/36010

## 发布物

| 文件 | 说明 |
|---|---|
| `SwitchNro2NspPack.exe` | 唯一发布物，38,335,050 字节，Windows x64 SelfContained 单文件 GUI/CLI；免 `.NET` 运行时、免 `hacpack`、缓存不占 C 盘 |

SHA256：`16c68cb0c2aa1ed1ac9a9eb6d1fbd7fcbe8668d399dfe25c3eef7f9a660476ec`

仅需这一个 exe 即可运行；`prod.keys` 请放在 exe 同目录或 `%USERPROFILE%\.switch\`，也可在界面点「选择密钥」。

## v1.0 功能

- **六种打包模式**：打包本体 BASE / 打包 UPD / 生成 DLC / 生成 DLC 解锁器 / 插件前端生成 / 全能模拟器 ROM 前端。
- **BKTR 官方间接增量 UPD**：为大体积商业游戏指定「本体文件」后，只写入改动文件并复用本体 RomFS 与 IVFC 第五层哈希，正确封装 `AesCtrEx`、`Indirect` / `CtrEx` 表与 `upperIv`，避免 `2002-4038` 与整段替换导致的资源读取失败；支持无 ExeFS 纯 RomFS 补丁。
- **LegalInformation 完整写入**：自动识别 `legalinfo` / `legalinfoN`，生成 LegalInfo NCA 并在 CNMT 登记（ContentType 5，idOffset 跟随 Program），已实机确认写入成功。
- **元数据规范**：BASE/UPD 的 `0x28` 写入用户所选 `RequiredSystemVersion`；DLC/解锁器 `0x28` 固定官方常用值 `0x00010000`；系统版本与密钥世代完全独立，密钥世代无需与本体对齐。
- **前端性能预设**：默认 3 核/36 位、高性能 4 核/36 位、大内存 3 核/39 位、高性能力 4 核/39 位，写入 NPDM 核心占用与地址空间类型；GUI 下拉每项直接显示该档写入参数与适用场景，选中后参数区同步显示说明。
- **素材与元数据**：自动读取/回填 TitleID、标题、发行商、显示版本；预览并原位替换图标（≤100 KB 自动压缩并覆盖全部语言槽位）、LOGO、启动动画；支持多 Program 与解锁器四种 TID 批量编排。
- **诊断 CLI**：`--inspect`、`--nspdiag`、`--bktrdiag`、`--nspdump`、`--nroinfo`、`--nropaths`、`--replaceasset` 等。

## 验证记录

| 项目 | 结果 |
|---|---|
| BKTR 增量 UPD（约 200 GB 本体，4 个 RomFS 文件改动） | 模拟器成功读取 RomFS，**实机安装测试通过**，LegalInformation 成功写入 |
| 独立 LibHac 联合 RomFS 校验 | `LIBHAC: ALL FILES OK`（76 文件 `ErrorOnInvalid` 逐文件读通） |
| 系统版本 × 密钥世代 × BASE/UPD/DLC/解锁器 | 112 组随机组合回归全绿 |
| ExeFS + LegalInfo + BKTR 组合打包 | CNMT 3 记录完整，LibHac 单包与联合校验均通过 |
| GUI 点 X 关闭 | 进程正常退出，无后台残留 |
| GUI 最小窗口 | 1080×820 客户区，小分辨率下菜单不重叠 |

## 使用须知

1. UPD 不能脱离 BASE 独立启动，TitleID 为 `Base | 0x800`；安装前请清理同 TitleID 的旧 UPD。
2. 实机运行自制 NSP 需要匹配的 sigpatches 与 `prod.keys`；本工具不含任何密钥、系统固件或游戏内容。
3. 插件前端与 ROM 前端仅保存启动路径，TF 卡上需保留原版 NRO / libretro 核心 / ROM 及其资源目录。
4. 详细操作步骤、性能预设说明、实现原理与编译方式见 [README.md](README.md)。

## 鸣谢与许可

基于 [GNU GPL-2.0-only](LICENSE) 发布，作者原创部分另叠加 [MITNC-1.0 附加排除条款](LICENSE-MITNC-1.0)（见 [LICENSE-ADDITIONAL.md](LICENSE-ADDITIONAL.md)）；核心与界面源自 [hacBrewPackLZ](https://gitlab.com/ismaellozanoperezserrano/hacbrewpacklz)。内嵌 [nx-hbloader](https://github.com/switchbrew/nx-hbloader)（ISC License，见 [assets/nx-hbloader.LICENSE.md](assets/nx-hbloader.LICENSE.md)）。格式与算法参考 Switchbrew Wiki、Atmosphère、LZ4、sphaira、Vita3K-nx、TooTallNate/switch-tools 等，详见 README 第 6 节。
