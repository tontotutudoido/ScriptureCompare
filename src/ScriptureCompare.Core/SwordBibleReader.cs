using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ScriptureCompare.Core;

internal static class SwordBibleReader
{
    private const long MaxBytes = 256L * 1024 * 1024;
    private static readonly HashSet<string> Drivers = new(StringComparer.Ordinal) { "zText", "zText4", "RawText", "RawText4" };
    private static readonly HashSet<string> UniqueSettings = new(StringComparer.OrdinalIgnoreCase)
        { "DataPath", "ModDrv", "SourceType", "Encoding", "Versification", "MinimumVersion", "CompressType", "BlockType", "OSISqToTick" };
    private static readonly HashSet<string> Inline = new(StringComparer.Ordinal)
        { "w", "hi", "divineName", "transChange", "seg", "foreign", "name", "reference", "abbr", "inscription", "catchWord", "mentioned", "date", "signed", "salute", "closer", "speaker", "speech" };

    internal static IBible Read(string zipPath, List<BibleImportIssue> issues)
    {
        if (!OperatingSystem.IsWindows() || RuntimeInformation.OSArchitecture != Architecture.X64)
            throw new InvalidDataException("SWORD 读取工具目前支持 Windows x64；请在其他设备上选用 USFM 或 XML 文件。");
        var temporary = Path.Combine(Path.GetTempPath(), "ScriptureCompareSword", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            var config = ExtractModule(zipPath, temporary);
            var runtime = FindRuntime();
            var output = Path.Combine(temporary, "export.jsonl");
            var start = new ProcessStartInfo(Path.Combine(runtime, "SwordExport.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = temporary,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            foreach (var argument in new[] { Path.Combine(runtime, "native"), temporary, config.Name, output }) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidDataException("无法启动 SWORD 读取工具。");
            using var job = new SwordProcessJob(process);
            var error = DrainDiagnosticAsync(process.StandardError);
            var standard = DrainDiagnosticAsync(process.StandardOutput);
            if (!process.WaitForExit(30000))
            {
                process.Kill(true);
                throw new InvalidDataException("SWORD 读取超过 30 秒，已停止独立读取进程；请核对模块或选用其他格式。");
            }
            if (process.ExitCode != 0)
            {
                var detail = error.GetAwaiter().GetResult();
                if (detail.Length > 1000) detail = detail[..1000];
                throw new InvalidDataException($"SWORD 读取工具未能安全完成（{process.ExitCode}）。{detail}");
            }
            standard.GetAwaiter().GetResult();
            if (!File.Exists(output) || new FileInfo(output).Length > MaxBytes) throw new InvalidDataException("SWORD 导出结果不存在或超过大小限制。");
            return ReadExport(output, config, issues);
        }
        finally
        {
            // Only this freshly created task directory is removed, never the source module.
            if (Directory.Exists(temporary)) Directory.Delete(temporary, true);
        }
    }

    private static (string Name, string Title, string SourceType, bool ExplicitQuotes, string Versification) ExtractModule(string zipPath, string destination)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > 4096 || archive.Entries.Sum(e => e.Length) > MaxBytes)
            throw new InvalidDataException("SWORD 压缩包超过文件数或大小限制。");
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
        {
            var path = SafePath(entry.FullName);
            if (!entries.TryAdd(path, entry)) throw new InvalidDataException("SWORD 包内有重复文件路径。");
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new InvalidDataException("SWORD 包不能包含符号链接。");
        }
        var configs = entries.Where(e => Regex.IsMatch(e.Key, @"^mods\.d/[^/]+\.conf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)).ToArray();
        if (configs.Length != 1) throw new InvalidDataException("一个 SWORD ZIP 必须只包含一个模块配置，请分别下载或导入译本。");
        if (configs[0].Value.Length > 1024 * 1024) throw new InvalidDataException("SWORD 配置文件过大。");
        var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? name = null;
        using (var reader = new StreamReader(configs[0].Value.Open(), new UTF8Encoding(false, true)))
        {
            while (reader.ReadLine() is { } source)
            {
                var line = source.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    if (name is not null) throw new InvalidDataException("SWORD 配置包含多个模块。");
                    name = line[1..^1];
                    if (!Regex.IsMatch(name, @"^[A-Za-z0-9_-]{1,100}$", RegexOptions.CultureInvariant)) throw new InvalidDataException("SWORD 模块名称无效。");
                    continue;
                }
                var equals = line.IndexOf('=');
                if (equals < 1 || name is null) throw new InvalidDataException("SWORD 配置格式不正确。");
                var key = line[..equals].Trim();
                if (key.Equals("CipherKey", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("此 SWORD 模块设有加密密钥，暂不支持读取；请使用来源允许下载的未加密版本。");
                if (!settings.TryAdd(key, line[(equals + 1)..].Trim()) && UniqueSettings.Contains(key))
                    throw new InvalidDataException($"SWORD 配置重复指定 {key}。");
            }
        }
        if (name is null || !settings.TryGetValue("ModDrv", out var driver) || !Drivers.Contains(driver)) throw new InvalidDataException("此 SWORD 包不是支持的圣经正文驱动（zText、zText4、RawText、RawText4）。");
        var sourceType = settings.GetValueOrDefault("SourceType", "Plaintext");
        if (sourceType is not ("OSIS" or "Plaintext")) throw new InvalidDataException($"暂不支持 SWORD 正文标记格式：{sourceType}，请选用 OSIS 或纯文本模块。");
        if (!settings.GetValueOrDefault("Encoding", "Latin-1").Equals("UTF-8", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SWORD 读取目前要求 UTF-8 模块，请选用 UTF-8 或 USFM/XML 版本。");
        if (settings.TryGetValue("MinimumVersion", out var minimum))
        {
            if (!Version.TryParse(minimum, out var required) || new Version(required.Major, required.Minor, Math.Max(0, required.Build), Math.Max(0, required.Revision)) > new Version(1, 9, 0, 0))
                throw new InvalidDataException($"此 SWORD 模块要求的引擎版本 {minimum} 超过当前读取工具支持的 1.9.0，或版本号无法识别。");
        }
        var dataPath = SafePath(settings.GetValueOrDefault("DataPath", "").TrimEnd('/'));
        if (!Regex.IsMatch(dataPath, @"^modules/texts/(?:ztext4?|rawtext4?)/[A-Za-z0-9_-]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new InvalidDataException("SWORD 数据目录必须位于包内 modules/texts 目录。");
        var files = entries.Where(e => e.Key.StartsWith(dataPath + "/", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (files.Length == 0) throw new InvalidDataException("SWORD 包内缺少配置指定的正文数据。");
        foreach (var pair in files)
        {
            var relative = pair.Key[(dataPath.Length + 1)..];
            if (!Regex.IsMatch(relative, @"^(?:ot|nt)(?:\.(?:[bcv]z[svz]|vss))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                throw new InvalidDataException($"SWORD 数据目录包含不支持的文件：{relative}。");
            var target = Path.GetFullPath(Path.Combine(destination, pair.Key.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(Path.GetFullPath(destination) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SWORD 文件路径越界。");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = pair.Value.Open();
            using var output = new FileStream(target, FileMode.CreateNew);
            var buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer)) > 0)
            {
                if (output.Length + read > 64L * 1024 * 1024) throw new InvalidDataException("SWORD 单个数据文件过大。");
                output.Write(buffer, 0, read);
            }
        }
        var title = settings.GetValueOrDefault("Description", name);
        var safeSettings = new StringBuilder().AppendLine($"[{name}]").AppendLine($"DataPath=./{dataPath}/");
        foreach (var key in new[] { "ModDrv", "SourceType", "Encoding", "CompressType", "BlockType", "Versification", "Description", "Lang", "OSISqToTick" })
            if (settings.TryGetValue(key, out var value)) safeSettings.AppendLine($"{key}={value}");
        Directory.CreateDirectory(Path.Combine(destination, "mods.d"));
        File.WriteAllText(Path.Combine(destination, "mods.d", "module.conf"), safeSettings.ToString(), new UTF8Encoding(false));
        return (name, title, sourceType, settings.GetValueOrDefault("OSISqToTick") == "false", settings.GetValueOrDefault("Versification", "KJV（SWORD 默认）"));
    }

    private static string SafePath(string raw)
    {
        var path = raw.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        if (path.Length == 0 || path.StartsWith('/') || path.Contains(':') || path.Split('/').Any(p => p is "" or "." or ".." || p.EndsWith('.') || p.EndsWith(' ')))
            throw new InvalidDataException("SWORD 包内含有不安全的文件路径。");
        return path;
    }

    private static string FindRuntime()
    {
        var candidates = new List<string> { Path.Combine(AppContext.BaseDirectory, "tools", "sword", "runtime") };
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            candidates.Add(Path.Combine(directory.FullName, "tools", "sword", "runtime"));
        return candidates.FirstOrDefault(p => File.Exists(Path.Combine(p, "SwordExport.exe")) && File.Exists(Path.Combine(p, "native", "libsword-1-9-0.dll")))
            ?? throw new InvalidDataException("尚未找到 SWORD 读取组件。请在安装程序中添加该组件，或完整解压包含 SWORD 工具的便携包后再试。");
    }

    private static async Task<string> DrainDiagnosticAsync(StreamReader reader)
    {
        var text = new StringBuilder();
        var buffer = new char[4096];
        int read;
        while ((read = await reader.ReadAsync(buffer)) > 0)
            if (text.Length < 4096) text.Append(buffer, 0, Math.Min(read, 4096 - text.Length));
        return text.ToString();
    }

    private static IBible ReadExport(string path, (string Name, string Title, string SourceType, bool ExplicitQuotes, string Versification) config, List<BibleImportIssue> issues)
    {
        var builder = new BibleDocumentBuilder(config.Title, "SWORD");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sourceBooks = new HashSet<string>(StringComparer.Ordinal);
        var hasModule = false;
        (string Code, int Chapter, int Start, int End, string Text, bool NoteOnly)? pending = null;
        void Flush()
        {
            if (pending is not { } verse) return;
            builder.AddVerse(verse.Code, verse.Chapter, verse.Start == verse.End ? $"{verse.Start}" : $"{verse.Start}-{verse.End}", verse.Text, verse.NoteOnly);
            pending = null;
        }
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            if (line.Length > 16 * 1024 * 1024) throw new InvalidDataException("SWORD 导出单节过大。");
            using var row = JsonDocument.Parse(line);
            var root = row.RootElement;
            if (root.GetProperty("kind").GetString() == "module")
            {
                if (hasModule || root.GetProperty("name").GetString() != config.Name) throw new InvalidDataException("SWORD 导出模块标识不匹配。");
                hasModule = true;
                continue;
            }
            if (!hasModule) throw new InvalidDataException("SWORD 导出没有模块标识。");
            var reference = root.GetProperty("reference").GetString()!;
            if (!seen.Add(reference)) throw new InvalidDataException($"SWORD 导出经节重复：{reference}。");
            var raw = root.GetProperty("raw").GetString() ?? "";
            // SWORD enumerates all keys of its versification, including absent books.
            if (raw.Length == 0) { Flush(); continue; }
            var chapter = int.Parse(root.GetProperty("chapter").GetString()!, CultureInfo.InvariantCulture);
            var number = int.Parse(root.GetProperty("number").GetString()!, CultureInfo.InvariantCulture);
            var body = config.SourceType == "Plaintext" ? (Text: raw, NoteOnly: false) : ReadFragment(raw, config.ExplicitQuotes);
            if (chapter < 1 || number < 1)
            {
                Flush();
                if (!string.IsNullOrWhiteSpace(body.Text)) throw new InvalidDataException($"SWORD 存在无法归属到数字经节的正文：{reference}。");
                continue;
            }
            var code = BibleBookCatalog.NormalizeCode(root.GetProperty("book").GetString()!);
            if (sourceBooks.Add(code))
            {
                var sourceName = root.TryGetProperty("bookName", out var bookName) ? bookName.GetString() : null;
                builder.AddBook(code, string.IsNullOrWhiteSpace(sourceName) ? null : sourceName);
            }
            if (root.GetProperty("linked").GetBoolean())
            {
                if (pending is not { } prior || prior.Code != code || prior.Chapter != chapter || prior.End + 1 != number || prior.Text != body.Text)
                    throw new InvalidDataException($"SWORD 关联经节跨章、不连续或正文不一致，暂不能安全映射：{reference}。");
                pending = (prior.Code, prior.Chapter, prior.Start, number, prior.Text, prior.NoteOnly);
            }
            else
            {
                Flush();
                pending = (code, chapter, number, number, body.Text, body.NoteOnly);
            }
        }
        Flush();
        if (!hasModule) throw new InvalidDataException("SWORD 没有生成有效导出内容。");
        var bible = builder.Build();
        issues.AddRange(builder.Issues);
        issues.Add(new(BibleImportSeverity.Info, "SWORD_ENGINE", "由固定版本的 CrossWire SWORD 引擎读取；合节依据模块的关联记录识别，不按正文相同合并。"));
        issues.Add(new(BibleImportSeverity.Info, "SWORD_VERSIFICATION", $"保留模块的 {config.Versification} 章节编号及书卷顺序，不转换成其他译本的编号；同一内容的其他下载格式可能使用不同分节。"));
        if (config.SourceType == "OSIS")
            issues.Add(new(BibleImportSeverity.Info, "SWORD_METADATA", "源模块标为非正典的标题、小标题及注释不进入投影正文；标为正典的诗题保留。不同格式可能给同一标题使用不同分类。"));
        return bible;
    }

    private static (string Text, bool NoteOnly) ReadFragment(string raw, bool explicitQuotes)
    {
        var document = BibleImportService.ReadXml(Encoding.UTF8.GetBytes("<fragment>" + raw + "</fragment>"));
        var text = new StringBuilder();
        var note = false;
        void Walk(XNode node, int depth)
        {
            if (depth > 128) throw new InvalidDataException("SWORD OSIS 片段嵌套过深。");
            if (node is XText value) { text.Append(value.Value); return; }
            if (node is not XElement element) return;
            var name = element.Name.LocalName;
            if (name == "note") { note = true; return; }
            if (name is "figure" or "index") return;
            if (name == "title" && (string?)element.Attribute("canonical") != "true" && (string?)element.Attribute("type") is not ("psalm" or "acrostic")) return;
            if (name is "div" or "chapter" or "verse")
            {
                if (element.Nodes().Any()) throw new InvalidDataException($"SWORD OSIS 结构元素 {name} 内含正文，无法安全归属。");
                text.Append(' '); return;
            }
            if (name is "p" or "lg" or "l" or "lb" or "list" or "item" or "table" or "row" or "cell")
            {
                text.Append(' ');
                foreach (var child in element.Nodes()) Walk(child, depth + 1);
                text.Append(' '); return;
            }
            if (name == "q")
            {
                var marker = (string?)element.Attribute("marker");
                if (marker is null && !explicitQuotes) throw new InvalidDataException("SWORD OSIS 含隐式引号，暂不能安全还原，请选用 USFM/XML 或提供明确引号的模块。");
                if (marker is { Length: > 0 } && element.Nodes().Any()) throw new InvalidDataException("SWORD OSIS 成对引文同时指定 marker，暂不能安全还原结束引号，请选用明确标点的模块。");
                if (marker is { Length: > 0 }) text.Append(marker);
                foreach (var child in element.Nodes()) Walk(child, depth + 1);
                return;
            }
            if (name == "milestone")
            {
                var type = (string?)element.Attribute("type");
                if (type is "x-strongsMarkup" or "x-importer") return;
                if (type is not ("line" or "x-p" or "x-extra-p" or "cQuote")) throw new InvalidDataException($"SWORD OSIS 里程碑不支持：{type}。");
                text.Append(' ').Append((string?)element.Attribute("marker")); return;
            }
            if (name != "title" && !Inline.Contains(name)) throw new InvalidDataException($"SWORD OSIS 中有暂不支持的正文元素：{name}。");
            foreach (var child in element.Nodes()) Walk(child, depth + 1);
        }
        foreach (var node in document.Root!.Nodes()) Walk(node, 0);
        return (Regex.Replace(text.ToString(), @"[\r\n\t ]+", " ").Trim(), note);
    }

    private sealed class SwordProcessJob : IDisposable
    {
        private nint _handle;
        internal SwordProcessJob(Process process)
        {
            _handle = CreateJobObject(0, null);
            if (_handle == 0) { process.Kill(true); throw new InvalidDataException("无法隔离 SWORD 读取进程。"); }
            var limits = new JobLimits { Basic = new BasicLimits { LimitFlags = 0x2000 | 0x100 }, ProcessMemoryLimit = 512UL * 1024 * 1024 };
            if (!SetInformationJobObject(_handle, 9, ref limits, Marshal.SizeOf<JobLimits>()) || !AssignProcessToJobObject(_handle, process.Handle))
            { process.Kill(true); Dispose(); throw new InvalidDataException("无法限制 SWORD 读取进程资源。"); }
        }
        public void Dispose() { if (_handle != 0) { CloseHandle(_handle); _handle = 0; } }
        [StructLayout(LayoutKind.Sequential)] private struct BasicLimits { public long ProcessTime, JobTime; public uint LimitFlags; public nuint MinimumSet, MaximumSet; public uint ActiveProcessLimit; public nuint Affinity; public uint Priority, Scheduling; }
        [StructLayout(LayoutKind.Sequential)] private struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
        [StructLayout(LayoutKind.Sequential)] private struct JobLimits { public BasicLimits Basic; public IoCounters Io; public ulong ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemory, PeakJobMemory; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObject(nint attributes, string? name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(nint job, int type, ref JobLimits limits, int size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(nint job, nint process);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint handle);
    }
}
