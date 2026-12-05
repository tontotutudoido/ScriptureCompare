# Windows 1.1.1 安装包

使用固定版本 NSIS 3.13 的标准 MUI2 界面构建，仅当前用户安装，无须管理员权限。安装器提供阿拉伯语、简体中文、英语、法语、俄语、西班牙语、日语和韩语。

应用、运行依赖和资源采用多文件部署：`ScriptureCompare.exe` 是小型启动入口，应用 DLL 与 .NET 运行环境为独立文件；SWORD 组件及其对应源码位于 `tools/sword`；其他托管依赖的分发资料位于 `third-party/managed`；中文示例译本 ZIP 和使用说明可在安装时选择。不要只复制启动 EXE。

默认安装目录为 `%LOCALAPPDATA%\Programs\ScriptureCompare`，开始菜单与可选桌面快捷方式名为 **ScriptureCompare**。正式版采用固定 Stable 产品登记及目录归属标记，不接管旧 Preview 的安装登记。每个用户只登记一个正式版目录；更换位置须先卸载原登记。安装器只接受空目录或带有本产品标记的安装目录，结束后不会自动启动应用。

重装时不覆盖现有同名示例 ZIP。卸载同时核对产品标记与登记目录，只按生成的程序文件清单删除；未知文件、经文 ZIP、设置、译本库、文档歌篇库和聚会文件均保留，目录只在空时移除。

1.1.1 纳入已确认的内层菜单与七类弹窗统一、页签垃圾桶、快捷输入聚焦提示修复和添加经文按钮强调。原操作和资料格式保留，系统文件选择及确认提示继续使用 Windows 原生样式。更新前先正常退出旧程序，无需先卸载或删除个人资料；实际安装升级的验收范围以同版本记录为准。

## 一键本地构建

在 Windows x64 上安装 .NET 8 SDK、Python 3.11+，并准备本机 7-Zip。项目根目录须保留原始 `cmn-cu89s_usfm.zip`，以及完整的 `third-party/managed` 许可和源码资料。

```text
python installer/build_release.py
```

脚本直接调用 Python 和 dotnet，不依赖 PowerShell 子进程。也可使用根目录 `build-windows.ps1` 作为便捷入口。7-Zip 不在常见位置时：

```text
python installer/build_release.py --sevenzip "C:/Program Files/7-Zip/7z.exe"
```

执行顺序为：校验托管依赖资料 → 准备固定 SWORD 原生依赖及对应源码 → 构建独立 SWORD 读取器 → 运行 Core/App 测试 → 准备固定 NSIS → 多文件发布应用 → 自动复制示例译本、三份说明和托管依赖资料 → 构建安装包 → 静态解包并逐文件验证大小和 SHA256 → 生成完整便携 ZIP 并核验。任何步骤失败都会停止，日志保存在 `release/ScriptureCompare-1.1.1-build-logs`。

只有已对完全相同源码运行完测试时，才使用 `--skip-tests` 复用测试结果；流水线会明确记录本次跳过，没有将其记作本次通过。

`release/ScriptureCompare-Installer-Payload` 是构建输出，会在重新构建时重新生成，不要在其中放聚会或个人文件。脚本检查绝对路径、输出归属和链接，并拒绝清理含可疑用户资料的目录；初次接手旧 Preview payload 时还要求其完整文件集与已有生成清单一致。

版本信息由 `release.json` 与 App.csproj 显式元数据核对，当前版本为 **1.1.1**。原生 DLL、对应依赖源码、托管 DLL 和分发资料都必须与各自固定清单一致，缺项或哈希变化会阻止打包。

## 产物与单步操作

主要产物是 `release/ScriptureCompare-1.1.1-Setup.exe` 和 `release/ScriptureCompare-1.1.1-Windows-x64.zip`，`SHA256SUMS.txt` 记录二者校验值。同目录还保存安装文件清单、构建结果、流水线结果和静态验包结果；这些小型记录可以移入验证文档归档，`obj` 中的中间记录不需要随最终文件保留。

需要分步调试时，完成多文件 `dotnet publish` 后可以运行：

```text
python installer/prepare_payload.py
python installer/prepare_nsis.py
python installer/write_installer_languages.py
python installer/build_installer.py
python installer/verify_installer.py --sevenzip "C:/Program Files/7-Zip/7z.exe"
```

完整 publish 参数可从 `build_release.py` 查看；必须使用 `PublishSingleFile=false`。`prepare_payload.py` 自动生成 `docs/First-Use.txt`、`docs/Bible-Import-Guide.txt`、`docs/Installation-Notes.txt` 并复制原始示例 ZIP。SWORD 读取器自身仍可作为独立 helper EXE，不影响主应用的多文件部署。

NSIS 从[官方下载](https://nsis.sourceforge.io/Download)对应的 [3.13 发布目录](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/)获取便携 ZIP，只解压到 `obj/installer-tools`，不安装编译器。原始ZIP另在忽略上传的 `local-data/build-cache` 保留一份已校验缓存，清理临时目录后也可复用。ZIP 和编译器 SHA256 固定在 `nsis-tool-lock.json`。静态解包针对同一安装包哈希复用一个检查目录，避免重复完整副本不断积累。

## 验收边界

安装目录检查还可独立验证：`python installer/test_directory_guard.py --compare-original`。它从当前安装脚本提取实际校验函数，使用固定版本NSIS编译一个仅作检查的微型程序；只在项目临时目录生成夹具和日志，不含安装、卸载或注册表写入。14例覆盖未创建目录、空目录、非空目录、正确／错误归属标记、盘符根目录、已登记更新及旧登记失效。此检查也已接入一键构建，在压缩安装包前失败即停止。

上述流水线不会运行安装器、卸载器或真实应用，也不会写安装登记或快捷方式。静态完整性验证不等于实际安装、升级、卸载或双屏现场投影已测试。这些结果必须按实际执行情况另行记录；真实应用入口检查应使用显式隔离的 `--profile-directory <绝对路径>`。
