using System.Text.Json.Nodes;
using ScriptureCompare.Core;

internal static class ImageZoomPersistenceTests
{
    public static IEnumerable<(string Name, Action Run)> All()
    {
        yield return ("歌篇图片50%至800%随聚会文件往返并保留原图", ExpandedZoomRoundTrip);
        yield return ("旧图片聚会保留默认100%及原50%至200%缩放", LegacyZoomRemainsCompatible);
        yield return ("800%地图的现场快照与编辑副本保留独立原图和比例", ExpandedZoomClones);
        yield return ("图片缩放越界或非有限时拒绝且不覆盖已导出文件", RejectsInvalidZoom);
    }

    private static void ExpandedZoomRoundTrip() => WithDirectory(directory =>
    {
        var file = Path.Combine(directory, "map.scsermon");
        var source = Png();
        var service = new SermonFileService();
        foreach (var mode in new[] { ImageViewMode.FitHeight, ImageViewMode.FitWidth })
        foreach (var zoom in new[] { ProjectionPage.MinImageZoom, 1d, 2d, 4d, 7.95d, ProjectionPage.MaxImageZoom })
        {
            var page = ImagePage(source, mode, zoom);
            var plan = new ComparisonPlan { Name = "隔离地图测试", Pages = [page] };
            service.Export(file, plan);
            var restored = service.Import(file, EmptyBible.Instance).Pages.Single();
            Check(restored.ImageZoom == zoom && restored.ImageViewMode == mode, "扩大的缩放比例或适合方式往返丢失。");
            Check(restored.ImageData.SequenceEqual(source), "放大地图后保存了重采样图片，而非原图。");
            var json = JsonNode.Parse(File.ReadAllText(file))!;
            Check(json["FormatVersion"]!.GetValue<int>() == 3, "只扩大比例无须改变图片JSON结构或版本。");
        }
    });

    private static void LegacyZoomRemainsCompatible() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "legacy.scsermon");
        var service = new SermonFileService();
        service.Export(path, new ComparisonPlan { Pages = [ImagePage(Png(), ImageViewMode.FitHeight, 1d)] });
        var original = JsonNode.Parse(File.ReadAllText(path))!;
        foreach (var version in new[] { 3, 4, 5, 6 })
        foreach (var zoom in new double?[] { null, 0.5, 1, 1.7, 2 })
        {
            var document = original.DeepClone();
            document["FormatVersion"] = version;
            var page = document["Pages"]![0]!.AsObject();
            if (zoom is null) page.Remove("ImageZoom"); else page["ImageZoom"] = zoom.Value;
            File.WriteAllText(path, document.ToJsonString());
            var imported = service.Import(path, EmptyBible.Instance).Pages.Single();
            Check(imported.ImageZoom == (zoom ?? 1d) && imported.ImageData.SequenceEqual(Png()), "旧图片文件的比例或默认值改变。");
        }
    });

    private static void ExpandedZoomClones()
    {
        var page = ImagePage(Png(), ImageViewMode.FitWidth, ProjectionPage.MaxImageZoom);
        var live = page.Clone();
        var editable = page.DuplicateForEditing();
        page.ImageZoom = 1d; page.ImageData[0] = 0;
        Check(live.ImageZoom == 8d && editable.ImageZoom == 8d && live.ImageViewMode == ImageViewMode.FitWidth && editable.ImageViewMode == ImageViewMode.FitWidth,
            "现场快照或编辑副本仍限制在200%。");
        Check(live.ImageData.SequenceEqual(Png()) && editable.ImageData.SequenceEqual(Png()) && editable.Id != page.Id && live.Id == page.Id,
            "副本原图或标识不独立。");
    }

    private static void RejectsInvalidZoom() => WithDirectory(directory =>
    {
        var path = Path.Combine(directory, "protected.scsermon");
        var service = new SermonFileService();
        var page = ImagePage(Png(), ImageViewMode.FitHeight, 1d);
        var plan = new ComparisonPlan { Pages = [page] };
        service.Export(path, plan);
        var original = File.ReadAllBytes(path);
        foreach (var zoom in new[] { -1d, 0d, 0.49d, 8.01d, double.MaxValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            page.ImageZoom = zoom;
            ThrowsInvalid(() => service.Export(path, plan));
            Check(File.ReadAllBytes(path).SequenceEqual(original), "无效缩放覆盖了原导出文件。");
            if (!double.IsFinite(zoom)) continue; // JSON itself rejects non-finite numeric literals.
            var document = JsonNode.Parse(original)!;
            document["Pages"]![0]!["ImageZoom"] = zoom;
            File.WriteAllText(path, document.ToJsonString());
            ThrowsInvalid(() => service.Import(path, EmptyBible.Instance));
            File.WriteAllBytes(path, original);
        }
    });

    private static ProjectionPage ImagePage(byte[] bytes, ImageViewMode mode, double zoom) => new()
    {
        ContentType = PageContentType.HymnImage, Title = "地图", ImageFileName = "map.png",
        ImageMimeType = "image/png", ImageData = bytes, ImageViewMode = mode, ImageZoom = zoom
    };
    private static byte[] Png() => Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    private static void WithDirectory(Action<string> run)
    {
        var root = FindRoot();
        var directory = Path.Combine(root, "tests", "ScriptureCompare.Core.Tests", "obj", "image-zoom", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        run(directory);
    }
    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "ScriptureCompare.sln"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository not found.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void ThrowsInvalid(Action run)
    {
        try { run(); } catch (InvalidDataException) { return; }
        throw new InvalidOperationException("无效缩放未被拒绝。");
    }
}
