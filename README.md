# 圣经投影

面向教会使用的 Windows 离线投影软件，支持经文、歌词和歌篇图片。项目使用 C#、.NET 8 和 WPF 开发，独立于 Church Presenter 和浏览器。

## 从这里开始

- 当前开发源码位于本目录，以原来的 **v0.9-dev** 快照为基线。它包含单实例功能；本机编译及核心测试通过，但单实例和现场投影交互仍需实机验收，不能将开发版视为已验收的正式版本。
- 用户目前桌面快捷方式使用的 v0.8 保留在原路径 ScriptureCompare-Native-Source-v0.8。不要随意移动该目录，否则快捷方式可能失效。
- [项目现状与待办](docs/项目现状.md)说明版本来源、已知事项和下一步。
- [v0.8 原始功能说明](docs/v0.8-功能说明-原始.md)和 [v0.9 单实例验收](docs/08-V0.9-SINGLE-INSTANCE-TESTS.md)供参考。其他早期文档记录当时的设计和状态，可能已过时。

## 目录

| 位置 | 用途 |
| --- | --- |
| src/ | 应用和核心代码 |
| tests/ | 核心测试 |
| data/ | 运行所需的校正后圣经数据 |
| docs/ | 需求、交互、测试和项目现状 |
| tools/ | 数据校验工具 |
| 历史归档/ | 本机保留的原始版本目录、压缩包、早期文档和 Git 备份，不上传至仓库 |

## 构建与测试

在安装 .NET 8 SDK 的 Windows 电脑上，从本目录运行：

    powershell -ExecutionPolicy Bypass -File .\test-windows.ps1
    powershell -ExecutionPolicy Bypass -File .\build-windows.ps1

发布脚本会生成 release/ScriptureCompare-Windows-x64.zip。请以实际测试结果为准；整理目录本身不代表软件已通过编译或现场验收。

本目录已恢复 v0.8 基线及 v0.9-dev 开发历史。GitHub 私有仓库以 v0.9-dev 为默认分支，另有 v0.8-baseline 分支与 v0.8.0 标签；原 main 分支仅含临时初始化提交。历史 bundle 保存在本机归档中。公开发布前应核查经文数据、图标及其他素材的授权。
