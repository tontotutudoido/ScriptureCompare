# 04 数据与 SPB 规则

## 1. SPB 文件

默认文件名：`CHI_US_corrected.spb`。

查找顺序：

1. 可执行文件同目录的 `CHI_US_corrected.spb`；
2. 应用发布包内的默认数据目录；
3. 用户上次手动选择且仍然存在的 SPB 路径。

同目录文件优先，方便以后只替换圣经文件。

## 2. SPB 结构

- UTF-8 文本，可有 BOM。
- `-----` 之前为元数据和书卷目录。
- 书卷目录为：书卷编号、中文名、章数，以制表符分隔。
- `-----` 之后为逐节记录。
- 逐节记录至少五列：记录键、书卷编号、章、节、正文。
- 正文中的普通 ASCII 空格属于排版空格，应移除。
- 中文全角空格 `U+3000` 有语义和传统排版用途，必须保留。

## 3. 加载验证

加载时至少检查：

- 有 66 卷书；
- 书卷编号唯一且连续；
- 书卷声明章数有效；
- 每条经节的书卷、章、节均为正整数；
- 同一书卷章节内不能有重复节号；
- 每卷声明的章都至少有一节；
- 无法解析的非空记录应报告行号，不静默忽略。

默认文件的自动测试应核对代表性位置：创世记 1:1、诗篇 119、以赛亚书 7:14、马太福音 1:22-23、启示录末章。

## 4. 内部模型

```text
Bible
 └─ Book(id, name, testament, chapterCount)
     └─ Chapter(number)
         └─ Verse(number, text)

ComparisonPlan(id, name)
 └─ ProjectionPage(id, displayMode, fontAdjustment)
     └─ PassageBlock(id, bookId, chapter, startVerse, endVerse)
```

旧约为书卷 1-39，新约为 40-66。

## 5. 用户数据

建议保存位置：

```text
%LOCALAPPDATA%\ScriptureCompare\
  settings.json
  plans.json
```

- `settings.json` 保存颜色、最后笔色、上次模式、上次 SPB 路径和窗口设置。
- `plans.json` 保存讲章、大页顺序、每页显示模式、每页字号补正及经文块顺序。
- 文件写入采用临时文件加原子替换。
- 当前小页、滚动位置和黑屏属于现场临时状态，不写入讲章文件。

## 6. 兼容与迁移

本项目不读取旧网页试验版的数据文件，不承诺与 ChurchPresenter 的方案文件兼容。唯一继续使用的外部圣经格式是 SPB。
旧版 `.scsermon` 若只有全局字号，导入时把该值迁移到每个大页；新版文件逐页保存字号补正。
