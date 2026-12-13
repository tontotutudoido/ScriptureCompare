# 应用实际入口验收

此工具运行已经发布或从安装包静态解出的 **ScriptureCompare.exe**，不会运行安装器或卸载器。会短暂显示受验应用的主窗口，逐例正常关闭；失败时只终止本工具启动的进程。

从项目目录运行：

```text
dotnet run --project tests/ScriptureCompare.Entry.Tests/ScriptureCompare.Entry.Tests.csproj -c Release -- "<已发布目录的绝对路径>/ScriptureCompare.exe"
```

完整模式需要以下原始测试资料：

- 根目录 `cmn-cu89s_usfm.zip`：英语界面与中文 USFM。
- `local-data/bibles/engDRA_usfm.zip`：阿拉伯语界面与 DRA USFM。
- `local-data/bibles/engDRA1899eb.zip`：英语界面与 DRA SWORD。

缺少资料会在启动应用前失败并列明位置，不会悄悄跳过检查。资料由本机另行准备，不随测试源码提交。

仅检查不含 SWORD 工具的核心部署时，明确添加 `--usfm-only`：

```text
dotnet run --project tests/ScriptureCompare.Entry.Tests/ScriptureCompare.Entry.Tests.csproj -c Release -- "<已发布目录的绝对路径>/ScriptureCompare.exe" --usfm-only
```

此模式保留两个 USFM 启动用例，并运行下述独立的删除与重启用例；若缺少 DRA USFM，阿拉伯语界面明确改用根目录中文样本，控制台及结果记录会说明实际来源。它不代表 DRA 或 SWORD 已通过。

工具从当前目录或自身目录向上查找 `ScriptureCompare.sln`，不依赖特定盘符。每次结果写入根目录 `obj/entry-tests/runs/<唯一编号>`；应用通过 `--profile-directory` 使用该目录中的隔离设置、译本库和歌篇库。成功时验证主窗口、界面语言、当前译本、关键按钮可见性、正常退出及窗口设置保存，并核对通常用户资料和文档歌篇库的文件哈希没有改变。

第一例英语／USFM还会实际通过UI Automation调用语言按钮与菜单，切换到`العربية`再切回`English`。每次核对语言、投影按钮及导入按钮的实际名称发生变化，进程和主窗口句柄不变，当前译本标记保持，并已保存隔离设置。最后仍以英语正常退出。菜单只从主窗口或桌面直属的同进程弹窗查找，调用前再次核对进程；不使用全局按键或鼠标坐标。状态轮询最长15秒，整段切换另有60秒总时限（覆盖UIA调用阻塞）；失败时由既有流程关闭本工具启动的测试进程。

结果包含`liveLanguageSwitchVerified`以及两次切换的实际控件名称、进程和窗口句柄。此项仅覆盖第一例主窗口中的英语→阿拉伯语→英语切换，不代表所有语言组合或真实投影现场均已验证；没有点击投影按钮或启动投影。

本地界面改版后，主操作按当前显示区域数量显示“单屏全屏／一键投屏”。入口检查读取当前源码的八语资源并核对对应文案，因此应使用与当前源码匹配的新构建；不能用新界面文案去验旧正式版安装包。

三个原有完整模式启动用例保持在结果的`cases`数组中。另设英语／中文USFM删除用例，使用`en-USFM-delete-last`隔离profile，从根目录原始ZIP建立唯一的管理副本及读取报告，不复用任何原有用例或真实用户库。它通过主窗口`BibleImportReportButton`打开本进程拥有的译本列表，调用`Delete translation`，在原生确认窗先选择“否”（Button AutomationId `7`），核对条目、活动译本、管理副本及报告的哈希未变；再次调用后选择“是”（`6`），核对最后一个条目及活动选择清空、管理副本与报告删除、有效的空列表仍保存。

关闭自己的译本列表后，核对原主窗口的快速经文输入禁用、导入及歌篇库按钮仍可见可用、标题和当前译本栏不再把已删标记显示为活动源。随后正常退出并以同一profile重启，要求直接进入无译本主界面，没有首次样例导入或原生提示窗，再正常退出0；前后核对根目录下载ZIP的SHA256不变。歌篇库按钮在当前界面没有AutomationId，此例以固定英语下唯一的`Hymn library`名称定位。此项不导入歌词或图片，也不创建聚会或启动投影；其保留行为由另外的核心及界面测试覆盖。

列表和确认窗从同进程的可见窗口树中查找，列表必须由已记录的测试主窗口拥有，`#32770`确认窗的原生owner必须确为该测试列表，同时核对标题、测试译本标记及`6`／`7`按钮。原生确认按钮还要核对其窗口进程、父窗口和控件ID，之后只向该按钮发送`BM_CLICK`；不使用全局按键或鼠标坐标。无法可靠定位时明确失败。每段状态等待最多15秒，启动最多45秒；删除流程另有90秒总时限、重启检查60秒总时限，正常退出等待15秒。异常只终止本工具启动的对应测试进程。

独立结果存放在`deleteCase`，不改变原`cases`数组结构。成功摘要另有`actualBibleDeletionVerified`，记录取消／确认事实、原生按钮实际名称、进程和窗口句柄、删除路径、源ZIP哈希、空列表及重启结果。只有所有断言及两次退出0均通过才会写入成功摘要。

调试删除流程时可明确传入`--delete-only`，仅运行独立删除及重启用例；此时摘要中`cases`为空、`liveLanguageSwitchVerified`为false，不代表完整入口验收通过。

检查新目录结构中的附带示例首次启动，可单独传入 `--bundled-first-use-only`，并将待测程序路径指向 `payload/app/ScriptureCompare.exe`。此模式要求 `payload/resources/bibles/` 中恰有 `cmn-cu89s_usfm.zip` 一个 ZIP，`payload/` 与 `payload/app/` 没有 ZIP。它在 `obj/structured-entry-tests/runs/` 新建全新隔离资料，仅预先确认声明，不预建译本列表；通过实际 EXE 的报告窗口确认导入，检查当前译本、管理副本、报告、原样本哈希，以及同资料正常重启不再重复报告。它不读写正常用户资料，不运行安装器，不启动投影；结果仅适用于该附带示例和被测目录结构，不代表全部首次导入或安装场景已验收。

不覆盖实际安装/升级/卸载、安装后快捷方式与注册信息、首次交互导入、文件选择器、干净 Windows 或双屏现场投影。
