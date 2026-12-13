# Windows 1.2.0 安装包

使用固定版本 NSIS 3.13 的标准 MUI2 界面构建，仅当前用户安装，无须管理员权限。安装器提供阿拉伯语、简体中文、英语、法语、俄语、西班牙语、日语和韩语。

新构建的安装根目录分为 `app/`、`resources/bibles/` 和 `docs/`：`app/ScriptureCompare.exe` 是小型启动入口，应用 DLL 与 .NET 运行环境一同保留在 `app/`；SWORD 组件及其对应源码在 `app/tools/sword`，其他托管依赖资料在 `app/third-party/managed`。可选中文示例 ZIP 在 `resources/bibles/`，指南在 `docs/`。不要只复制启动 EXE。已有旧包的平铺目录不自动搬动或删除，历史验证记录仍描述其当时布局。

默认安装目录为 `%LOCALAPPDATA%\Programs\ScriptureCompare`，开始菜单与桌面快捷方式名为 **ScriptureCompare**。全新安装默认勾选创建桌面快捷方式，用户仍可取消；它不是必选组件。正式版采用固定 Stable 产品登记及目录归属标记，不接管旧 Preview 的安装登记。每个用户只登记一个正式版目录；更换位置须先卸载原登记。安装器只接受空目录或带有本产品标记的安装目录，结束后不会自动启动应用。

重装时不覆盖现有同名示例 ZIP。卸载同时核对产品标记与登记目录，只按生成的程序文件清单删除；未知文件、经文 ZIP、设置、译本库、文档歌篇库和聚会文件均保留，目录只在空时移除。

1.2.0 为第一阶段收官正式版，合并简略／详细选经、只读前文及固定单节、单屏宽正文与返回步骤、50%–800% 图片平滑缩放、空格＋左键拖动和输入框保护、大图缩略与原像素裁剪、免费声明／复看与免费提示、图标和底部配色修复，以及 180×50 DIP 居中的确认按钮。八语即时界面切换、TXT 与译本管理等既有功能保留。正式 Stable 包不带 Acceptance 后缀，沿用原正式版资料位置，不自动复制测试包资料。系统文件选择及确认提示继续使用 Windows 原生样式。更新前先正常退出旧程序，无需先删除个人资料；旧平铺目录遗留文件不自动清理，实际安装升级的验收范围以同版本记录为准。

## 一键本地构建

在 Windows x64 上安装 .NET 8 SDK、Python 3.11+，并准备本机 7-Zip。项目根目录须保留原始 `cmn-cu89s_usfm.zip`，以及完整的 `third-party/managed` 许可和源码资料。

```text
python installer/build_release.py
```

脚本直接调用 Python 和 dotnet，不依赖 PowerShell 子进程。也可使用根目录 `build-windows.ps1` 作为便捷入口。7-Zip 不在常见位置时：

```text
python installer/build_release.py --sevenzip "C:/Program Files/7-Zip/7z.exe"
```

执行顺序为：校验托管依赖资料 → 准备固定 SWORD 原生依赖及对应源码 → 构建独立 SWORD 读取器 → 运行 Core/App 测试 → 准备固定 NSIS → 多文件发布应用 → 自动复制示例译本、三份说明和托管依赖资料 → 构建安装包 → 静态解包并逐文件验证大小和 SHA256 → 生成完整便携 ZIP 并核验。任何步骤失败都会停止，日志保存在 `release/ScriptureCompare-1.2.0-build-logs`。

只有已对完全相同源码运行完测试时，才使用 `--skip-tests` 复用测试结果；流水线会明确记录本次跳过，没有将其记作本次通过。

`release/ScriptureCompare-Installer-Payload` 是构建输出，会在重新构建时重新生成，不要在其中放聚会或个人文件。脚本检查绝对路径、输出归属和链接，并拒绝清理含可疑用户资料的目录；初次接手旧 Preview payload 时还要求其完整文件集与已有生成清单一致。

版本信息由 `release.json` 与 App.csproj 显式元数据核对，当前版本为 **1.2.0**。原生 DLL、对应依赖源码、托管 DLL 和分发资料都必须与各自固定清单一致，缺项或哈希变化会阻止打包。

## 产物与单步操作

主要产物是 `release/ScriptureCompare-1.2.0-Setup.exe` 和 `release/ScriptureCompare-1.2.0-Windows-x64.zip`，`SHA256SUMS.txt` 记录二者校验值。同目录还保存安装文件清单、构建结果、流水线结果和静态验包结果；这些小型记录可以移入验证文档归档，`obj` 中的中间记录不需要随最终文件保留。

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

桌面选项可独立检查：`python installer/test_desktop_option.py`。它静态检查默认／取消两条组件路径及卸载所有权条件，并用固定 NSIS 编译、预处理 Stable、Acceptance 和 Acceptance-Layout 三种身份；**不运行任何生成的 EXE**。检查包含旧 `/o` 默认不选行为的负例。此结果不代表已经手点安装界面的复选框、生成真实桌面快捷方式或实际卸载。`python installer/test_payload_layout.py` 另检查新目录布局与组件归属。

安装目录检查还可独立验证：`python installer/test_directory_guard.py --compare-original`。它从当前安装脚本提取实际校验函数，使用固定版本NSIS编译一个仅作检查的微型程序；只在项目临时目录生成夹具和日志，不含安装、卸载或注册表写入。14例覆盖未创建目录、空目录、非空目录、正确／错误归属标记、盘符根目录、已登记更新及旧登记失效。此检查也已接入一键构建，在压缩安装包前失败即停止。

上述流水线不会运行安装器、卸载器或真实应用，也不会写安装登记或快捷方式。静态完整性验证不等于实际安装、升级、卸载或双屏现场投影已测试。这些结果必须按实际执行情况另行记录；真实应用入口检查应使用显式隔离的 `--profile-directory <绝对路径>`。

## 开发用独立验收身份

以下示例仅供另建开发测试包；1.2.0 收官正式包不使用这些测试开关，不替换此前历史文件。

保留现有发布包时不要直接运行固定输出路径的一键发布入口。可以在新的 `release` 子目录发布载荷，并为单步脚本指定独立输出和工作目录，例如：

```text
python installer/prepare_payload.py --payload release/acceptance-v1.2.0/payload --work-directory obj/acceptance-v1.2.0-installer-build
python installer/build_installer.py --payload release/acceptance-v1.2.0/payload --acceptance-layout --output-directory release/acceptance-v1.2.0 --work-directory obj/acceptance-v1.2.0-installer-build
python installer/verify_installer.py --build-record obj/acceptance-v1.2.0-installer-build/build-result.json --sevenzip "C:/Program Files/NVIDIA Corporation/NVIDIA App/7z.exe"
```

这些命令假设该新载荷已经按同一源码使用 `dotnet publish` 发布至 `payload/app`，且 App 构建显式启用了 `-p:AcceptanceBuild=true -p:AcceptanceLayoutBuild=true`。资源检查、编译和解包不会安装软件，不会替换原 Stable 发布产物。`--acceptance-layout` 强制指定独立输出和工作目录，避免将验收记录写回正式构建记录。

开发结构验收身份对外显示 **圣经投影（测试版）**；Acceptance 是内部测试标记，不是软件改名。内部使用独立 `Acceptance-Layout` 产品身份、`Software\ScriptureCompare\Acceptance-Layout` 登记、`Programs\ScriptureCompare-Acceptance-Layout` 默认安装目录，以及 `%LOCALAPPDATA%\ScriptureCompare-Acceptance-Layout` 资料目录，避免接管旧 Acceptance 或 Stable 安装。快捷方式显式传入该资料路径；App 对应编译的无参数默认值相同，实际程序测试仍显式指定工作区隔离资料。此前目录验收包名为 `ScriptureCompare-1.1.1-Layout-Acceptance-Setup.exe`。旧 Acceptance 包及正式发布文件保留，本轮不自动整理旧安装文件或迁移用户资料。

旧 `--acceptance` 身份仍保留原登记、目录、资料与英文显示名，供历史包核验；正常 Stable 编译不启用测试身份。上述静态检查不能替代两次独立全新安装、真实快捷方式目标和卸载清理的验收；当前 Windows 账户不运行安装器或卸载器。
