# GitHub 手动发布 1.2.0

本地 1.2.0 为第一阶段收官版，正式包及源代码检查已完成。提交、同步、推送、标签及 Release 均由维护者手动操作；助手只做只读核对和本地文件准备。

## 先提交并同步源码

1. 在 GitHub Desktop 选择本项目 **ScriptureCompare**，当前分支为 **v0.9-dev**。
2. 变更列表包含本批源码、测试及文档；`release/`、`local-data/`、`bin/obj` 已被忽略，不进入源码提交。安装包在下一步通过 Release 附件上传。
3. Summary 填写“发布 1.2.0：第一阶段收官”，点击 **Commit to v0.9-dev**。
4. 点击 **Fetch origin**。GitHub 上 2026-12-09 有一笔 README 修改；如按钮显示 **Pull origin**，先点击同步，再 **Push origin**。该网页修改已保留，本地已用独立文件预演三方合并通过，但没有执行 Git 合并或推送。
5. 若实际出现冲突，保留现状，交由助手核对文件后继续；不要用强制推送或丢弃本批工作。到网页确认该分支最新提交包含 1.2.0 源码与版本信息。

## 创建 1.2.0 Release

1. 仓库网页进入 Releases → Draft a new release。
2. 新建标签 **v1.2.0**，Target 选择刚推送的 **v0.9-dev** 提交。若标签已存在，先核对它指向的提交，不能把旧提交当成本版。
3. 标题填写 **圣经投影 / ScriptureCompare 1.2.0 · 第一阶段收官版**。
4. 正文复制 `docs/releases/v1.2.0.md`。
5. 从 `release/phase1-v1.2.0/` 上传下面四个附件：
   - `ScriptureCompare-1.2.0-Setup.exe`
   - `ScriptureCompare-1.2.0-Windows-x64.zip`
   - `SHA256SUMS.txt`
   - `ScriptureCompare-1.2.0-TEST-RESULTS.txt`
6. 可选附上同目录 `ScriptureCompare-1.2.0-TEST-RESULTS.json`。不上传 `payload`、旧版本或独立测试包；GitHub 自动生成的源码 ZIP 不是可直接运行的软件包。
7. 不勾选 pre-release，核对标签、提交、正文和附件版本后，由维护者点击 Publish release。

## 已验证及未验范围

核心 169/169、界面 158/158；安装包 654 个载荷文件、便携包 655 个成员校验一致。两个包的真实 EXE 入口、译本读取/删除/重启、声明、语言切换和附带样本首次导入已验证。完整记录见 [1.2.0 验证](validation/v1.2.0/README.md)。

2026-12-13 用户报告已安装并体验良好。助手未运行安装器/卸载器；实际快捷方式两条安装路径、卸载清理、混合 DPI 与双屏现场未被独立验收，不能写成全数通过。

便携包完整解压后从 `app/ScriptureCompare.exe` 启动。旧平铺安装就地升级后应使用新快捷方式或 `app` 入口；旧根目录 EXE 会保留，真实资料不自动迁移或删除。此前独立测试版资料不会自动复制进正式版资料库。
