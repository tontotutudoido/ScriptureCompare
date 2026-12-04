# 书卷索引微基准

这是查询循环的诊断工具，不代表整套软件的速度。测试使用本机保留的真实原始译本，检查源文件与完整正文的 SHA256，计量两万次书卷／章号查询的时间和分配量。

输入为根目录 `cmn-cu89s_usfm.zip` 和 `local-data/bibles/engDRA_{usfm,vpl,usfx}.zip`。真实样本不自动提交至 Git。

从项目根目录执行：

```text
dotnet run --project tools/qa/BibleQueryBenchmark/BibleQueryBenchmark.csproj -c Release -- before
dotnet run --project tools/qa/BibleQueryBenchmark/BibleQueryBenchmark.csproj -c Release -- after
python tools/qa/BibleQueryBenchmark/compare_results.py
```

输出在根目录 `obj/bible-query-benchmark`。只有确实在修改前后分别运行，才能将两个结果解释为性能对比；同一代码上运行两遍仅用于检查稳定性。
