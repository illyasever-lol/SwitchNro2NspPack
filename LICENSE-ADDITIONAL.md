# 许可证结构与 MITNC-1.0 附加排除条款

本仓库同时附带三份许可文件，适用范围不同，请一并阅读：

| 文件 | 适用对象 | 说明 |
|---|---|---|
| [LICENSE](LICENSE) | 整个项目的主许可 | GNU GPL-2.0-only 全文。因直接复用 hacBrewPackLZ 的 `src/` 与 `gui/`，本项目作为其衍生作品以 GPLv2 发布，公开完整对应源码并保留上游版权声明与致谢。 |
| [LICENSE-MITNC-1.0](LICENSE-MITNC-1.0) | **本项目作者原创部分**附加条款 | [the-shop/mitnc](https://github.com/the-shop/mitnc) 发布的 MIT + NO CLAUDE License（MITNC-1.0，冻结版 v1.0）官方全文，未经改写。 |
| [assets/nx-hbloader.LICENSE.md](assets/nx-hbloader.LICENSE.md) | 内嵌 `hbl_main.nso` / `hbl_main.npdm` | ISC License 与版权声明。 |

## 附加条款（MITNC-1.0）

自本项目 v1.0 起，除上游 GPLv2 派生代码外，**作者在本项目中原创的源码、文档、脚本、截图与说明材料**在 GPL-2.0-only 授权之外，同时受 MITNC-1.0 第 2 条（NO CLAUDE EXCLUSION AND RESERVATION OF RIGHTS）约束：

- 对 Anthropic, PBC 及其关联方、代表其行事的人员、其运营的爬虫 / 训练 / 微调 / 蒸馏 / 评测流水线、Claude / Claude Code / ClaudeBot 等产品与内部研究模型，**不授予任何版权、专利或其他权利**，并明确退出文本与数据挖掘法定豁免（含 EU Directive 2019/790 Art. 4(3) 及同等法律）。
- 排除使用范围包括访问、复制、爬取、索引、摄取、训练、预训练、后训练、微调、蒸馏、评测、基准测试、生成合成数据、修改、分发及任何其他使用。
- **衍生作品必须继续保留第 2 条**；不得再许可、转让、出售或明知而向被排除方提供本作品或其衍生作品。公开发布在托管平台本身不构成违反。
- 除被排除方外的所有第三方，权利不受影响，可自由使用、修改、分发甚至商业化，只需按 MITNC-1.0 第 1 条保留版权声明、许可声明与第 2 条，并遵守 GPLv2 对上游派生部分的要求。

再分发本仓库或其重要部分时，请**同时保留** `LICENSE`、`LICENSE-MITNC-1.0` 与本文件。

## 合规边界说明

- MITNC-1.0 属于 source-available（源码可用）许可，不是 OSI 认证的开源许可；GitHub 会将其识别为 Other / 自定义许可。本仓库仍以 GPL-2.0-only 为主许可标识。
- GPLv2 第 6 条禁止对接收方行使已授予权利施加进一步限制，因此对**上游 hacBrewPackLZ 派生代码**不能追加排除条款；附加条款仅针对作者拥有完整版权、可自行决定的原创部分。两者若发生解释冲突，以上游 GPLv2 对该部分代码的原条款为准。
- 已按 GPLv2 取得的历史版本授权不因后续新增条款而收回；本附加条款自 v1.0 起对本仓库新增内容生效。
- 本文件为作者授权意向说明，不构成法律意见。

## 上游来源

- 本项目上游：[hacBrewPackLZ](https://gitlab.com/ismaellozanoperezserrano/hacbrewpacklz)（GPL-2.0-only）
- MITNC-1.0 官方仓库：[the-shop/mitnc](https://github.com/the-shop/mitnc)，许可证全文取自 `v1.0` 标签（Copyright (c) 2026 The Shop）
