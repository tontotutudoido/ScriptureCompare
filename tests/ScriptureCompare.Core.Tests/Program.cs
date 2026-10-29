using ScriptureCompare.Core;

var repositoryRoot = FindRepositoryRoot(AppContext.BaseDirectory);
var biblePath = Path.Combine(repositoryRoot, "data", "CHI_US_corrected.spb");
var tests = new (string Name, Action Run)[]
{
    ("读取完整66卷", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Equal(66, bible.Books.Count);
        Equal("创世记", bible.Books[0].Name);
        Equal("启示录", bible.Books[^1].Name);
    }),
    ("旧约与新约分组", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Equal(39, bible.GetBooks(Testament.Old).Count);
        Equal(27, bible.GetBooks(Testament.New).Count);
    }),
    ("诗篇119篇176节", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Equal(176, bible.GetChapter(19, 119).Count);
    }),
    ("单节和范围选择", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Equal("以赛亚书 7:14", bible.Select(23, 7, 14).Reference);
        Equal("马太福音 1:22-23", bible.Select(40, 1, 22, 23).Reference);
    }),
    ("校正后的代表经文", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Contains(bible.Select(23, 7, 14).Verses[0].Text, "必有童女怀孕生子");
        Contains(bible.Select(40, 1, 22, 23).Verses[1].Text, "以马内利");
    }),
    ("保留全角空格并移除ASCII空格", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var text = bible.Select(1, 1, 1).Verses[0].Text;
        Contains(text, "　神");
        True(!text.Contains(' '), "经文仍包含ASCII空格");
    }),
    ("拒绝不存在的经节", () =>
    {
        var bible = SpbBible.Load(biblePath);
        Throws<ArgumentOutOfRangeException>(() => bible.Select(40, 1, 99));
    }),
    ("快速输入单节和范围", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var parser = new PassageReferenceParser(bible);
        True(parser.TryParseMany("太1:1", out var single, out var singleError), singleError);
        Equal("马太福音 1:1", bible.Resolve(single.Single()).Reference);
        True(parser.TryParseMany("可1：2-3", out var range, out var rangeError), rangeError);
        Equal("马可福音 1:2-3", bible.Resolve(range.Single()).Reference);
    }),
    ("快速输入一批经文并保持顺序", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var parser = new PassageReferenceParser(bible);
        True(parser.TryParseMany("太1:1；可1：2-3 赛7:14", out var passages, out var error), error);
        Equal(3, passages.Count);
        Equal("马太福音 1:1", bible.Resolve(passages[0]).Reference);
        Equal("马可福音 1:2-3", bible.Resolve(passages[1]).Reference);
        Equal("以赛亚书 7:14", bible.Resolve(passages[2]).Reference);
    }),
    ("快速输入支持全称和全角数字", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var parser = new PassageReferenceParser(bible);
        True(parser.TryParseMany("约翰福音３：１６", out var passages, out var error), error);
        Equal("约翰福音 3:16", bible.Resolve(passages.Single()).Reference);
    }),
    ("快速输入错误时整批拒绝", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var parser = new PassageReferenceParser(bible);
        True(!parser.TryParseMany("太1:1 可99:2 约3:16", out var passages, out var error), "错误输入不应通过");
        Equal(0, passages.Count);
        Contains(error, "可99:2");
    }),
    ("设置和方案可靠保存", () =>
    {
        var testDirectory = Path.Combine(Path.GetTempPath(), "ScriptureCompareTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new LocalDataStore(testDirectory);
            store.SaveSettings(new DisplaySettings { TextColor = "#FFD600" });
            Equal("#FFD600", store.LoadSettings().TextColor);
            var plan = new ComparisonPlan { Name = "测试讲章" };
            plan.Pages.Add(new ProjectionPage
            {
                FontAdjustment = 12,
                Passages = { new PassageBlock { BookId = 43, Chapter = 3, StartVerse = 16, EndVerse = 16 } }
            });
            plan.Pages.Add(new ProjectionPage
            {
                ContentType = PageContentType.Lyrics,
                Title = "本地歌词",
                Lyrics = { "第一句", "第二句" }
            });
            plan.Pages.Add(new ProjectionPage
            {
                ContentType = PageContentType.HymnImage,
                Title = "本地歌篇",
                ImageFileName = "本地歌篇.png",
                ImageMimeType = "image/png",
                ImageData = SamplePng(),
                ImageViewMode = ImageViewMode.FitWidth,
                ImageZoom = 1.4
            });
            store.SavePlans([plan]);
            var loaded = store.LoadPlans().Single();
            Equal("测试讲章", loaded.Name);
            Equal(3, loaded.Pages.Count);
            Equal(43, loaded.Pages[0].Passages[0].BookId);
            Equal(12d, loaded.Pages[0].FontAdjustment);
            Equal(PageContentType.Lyrics, loaded.Pages[1].ContentType);
            Equal("第二句", loaded.Pages[1].Lyrics[1]);
            Equal(PageContentType.HymnImage, loaded.Pages[2].ContentType);
            Equal(ImageViewMode.FitWidth, loaded.Pages[2].ImageViewMode);
            Equal(1.4d, loaded.Pages[2].ImageZoom);
            Equal(SamplePng().Length, loaded.Pages[2].ImageData.Length);
        }
        finally
        {
            if (Directory.Exists(testDirectory))
            {
                Directory.Delete(testDirectory, true);
            }
        }
    }),
    ("混合投影文件完整往返", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareTests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "主日讲章.scsermon");
        try
        {
            var plan = new ComparisonPlan { Name = "主日讲章" };
            plan.Pages.Add(new ProjectionPage
            {
                FontAdjustment = -48,
                Passages = { new PassageBlock { BookId = 23, Chapter = 7, StartVerse = 14, EndVerse = 14 } }
            });
            plan.Pages.Add(new ProjectionPage
            {
                DisplayMode = PageDisplayMode.Scroll,
                FontAdjustment = 48,
                Passages =
                {
                    new PassageBlock { BookId = 40, Chapter = 1, StartVerse = 22, EndVerse = 23 },
                    new PassageBlock { BookId = 43, Chapter = 3, StartVerse = 16, EndVerse = 16 }
                }
            });
            plan.Pages.Add(new ProjectionPage
            {
                ContentType = PageContentType.Lyrics,
                Title = "奇异恩典",
                DisplayMode = PageDisplayMode.Paginated,
                FontAdjustment = 8,
                Lyrics = { "奇异恩典何等甘甜", "我罪已得赦免", "前我失丧今被寻回" }
            });
            plan.Pages.Add(new ProjectionPage
            {
                ContentType = PageContentType.HymnImage,
                Title = "恩典歌篇",
                ImageFileName = "恩典歌篇.png",
                ImageMimeType = "image/png",
                ImageData = SamplePng(),
                ImageViewMode = ImageViewMode.FitWidth,
                ImageZoom = 1.7
            });

            var service = new SermonFileService();
            service.Export(path, plan);
            var imported = service.Import(path, bible);
            Equal("主日讲章", imported.Title);
            Equal(4, imported.Pages.Count);
            Equal(2, imported.Pages[1].Passages.Count);
            Equal(PageDisplayMode.Scroll, imported.Pages[1].DisplayMode);
            Equal(-48d, imported.Pages[0].FontAdjustment);
            Equal(48d, imported.Pages[1].FontAdjustment);
            Equal(40, imported.Pages[1].Passages[0].BookId);
            Equal(43, imported.Pages[1].Passages[1].BookId);
            Equal(PageContentType.Lyrics, imported.Pages[2].ContentType);
            Equal("奇异恩典", imported.Pages[2].Title);
            Equal(3, imported.Pages[2].Lyrics.Count);
            Equal(8d, imported.Pages[2].FontAdjustment);
            Equal(PageContentType.HymnImage, imported.Pages[3].ContentType);
            Equal("恩典歌篇", imported.Pages[3].Title);
            Equal(ImageViewMode.FitWidth, imported.Pages[3].ImageViewMode);
            Equal(1.7d, imported.Pages[3].ImageZoom);
            Equal(SamplePng().Length, imported.Pages[3].ImageData.Length);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }),
    ("歌词大页副本与编辑内容相互独立", () =>
    {
        var original = new ProjectionPage
        {
            ContentType = PageContentType.Lyrics,
            Title = "原歌名",
            DisplayMode = PageDisplayMode.Scroll,
            FontAdjustment = 12,
            Lyrics = { "第一句", "第二句" }
        };
        var snapshot = original.Clone();
        original.DisplayMode = PageDisplayMode.Paginated;
        original.FontAdjustment = -4;
        original.Title = "新歌名";
        original.Lyrics[0] = "已修改";
        Equal(PageDisplayMode.Scroll, snapshot.DisplayMode);
        Equal(12d, snapshot.FontAdjustment);
        Equal("原歌名", snapshot.Title);
        Equal("第一句", snapshot.Lyrics[0]);
        Equal(original.Id, snapshot.Id);
    }),
    ("编辑副本生成独立标识", () =>
    {
        var original = new ProjectionPage
        {
            Passages = { new PassageBlock { BookId = 43, Chapter = 3, StartVerse = 16, EndVerse = 16 } }
        };
        var first = original.DuplicateForEditing();
        var second = original.DuplicateForEditing();
        True(first.Id != original.Id && second.Id != original.Id && first.Id != second.Id, "页面标识没有独立生成");
        True(first.Passages[0].Id != original.Passages[0].Id, "经文标识没有独立生成");
    }),
    ("歌篇图片副本内容与标识独立", () =>
    {
        var original = new ProjectionPage
        {
            ContentType = PageContentType.HymnImage,
            Title = "原歌篇",
            ImageFileName = "原歌篇.png",
            ImageMimeType = "image/png",
            ImageData = SamplePng(),
            ImageViewMode = ImageViewMode.FitWidth,
            ImageZoom = 1.3
        };
        var snapshot = original.Clone();
        var editable = original.DuplicateForEditing();
        original.ImageData[0] = 0;
        original.ImageViewMode = ImageViewMode.FitHeight;
        original.ImageZoom = 1.8;
        Equal((byte)0x89, snapshot.ImageData[0]);
        Equal((byte)0x89, editable.ImageData[0]);
        Equal(ImageViewMode.FitWidth, snapshot.ImageViewMode);
        Equal(1.3d, snapshot.ImageZoom);
        Equal(1.3d, editable.ImageZoom);
        True(editable.Id != original.Id, "歌篇页编辑副本没有新标识");
    }),
    ("歌词TXT按非空行导入", () =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"赞美诗-{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, "第一句\r\n\r\n  第二句  \n第三句");
            var page = new LyricsTextFileService().Import(path);
            Equal(PageContentType.Lyrics, page.ContentType);
            Equal(3, page.Lyrics.Count);
            Equal("第二句", page.Lyrics[1]);
            Contains(page.Title, "赞美诗-");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }),
    ("导入PNG歌篇并默认适合高度", () =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"恩典-{Guid.NewGuid():N}.png");
        try
        {
            File.WriteAllBytes(path, SamplePng());
            var page = new HymnImageFileService().Import(path);
            Equal(PageContentType.HymnImage, page.ContentType);
            Equal(Path.GetFileName(path), page.ImageFileName);
            Equal("image/png", page.ImageMimeType);
            Equal(ImageViewMode.FitHeight, page.ImageViewMode);
            Contains(page.Title, "恩典-");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }),
    ("歌篇库持久保存并按字符检索", () =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareTests", Guid.NewGuid().ToString("N"));
        try
        {
            var library = new HymnLibraryService(directory);
            var saved = library.AddOrUpdate(new ProjectionPage
            {
                ContentType = PageContentType.HymnImage,
                Title = "奇异恩典 001",
                ImageFileName = "原图.png",
                ImageMimeType = "image/png",
                ImageData = SamplePng()
            });
            Equal(1, library.Search("奇异").Count);
            Equal(1, library.Search("恩典").Count);
            Equal(1, library.Search("001").Count);
            var page = library.LoadPage(saved.Id);
            Equal("奇异恩典 001", page.Title);
            Equal(ImageViewMode.FitHeight, page.ImageViewMode);
            Equal(1d, page.ImageZoom);
            True(File.Exists(Path.Combine(library.ImagesDirectory, saved.StoredFileName)), "歌篇图片没有存入统一目录");
            library.Delete(saved.Id);
            Equal(0, library.LoadEntries().Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }),
    ("智能裁剪排除手机栏并保留歌谱安全边距", () =>
    {
        const int width = 800;
        const int height = 1000;
        var suggestion = SmartCropDetector.DetectBgra32(SyntheticScreenshot(width, height), width, height, width * 4);
        True(suggestion.IsReliable, suggestion.Description);
        True(suggestion.Y > 0.12 && suggestion.Y < 0.24, $"智能裁剪上边界异常：{suggestion.Y}");
        True(suggestion.Y + suggestion.Height > 0.52 && suggestion.Y + suggestion.Height < 0.72,
            $"智能裁剪下边界异常：{suggestion.Y + suggestion.Height}");
        True(suggestion.X < 0.13 && suggestion.X + suggestion.Width > 0.86, "歌谱左右安全边距被切除");
    }),
    ("已整理歌篇文件夹批量入库并跳过同名", () =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "ScriptureCompareTests", Guid.NewGuid().ToString("N"));
        var source = Path.Combine(directory, "待导入");
        try
        {
            Directory.CreateDirectory(Path.Combine(source, "子文件夹"));
            File.WriteAllBytes(Path.Combine(source, "同名歌篇.png"), SamplePng());
            File.WriteAllBytes(Path.Combine(source, "第一首.png"), SamplePng());
            File.WriteAllBytes(Path.Combine(source, "子文件夹", "第二首.jpg"), SampleJpeg());
            File.WriteAllText(Path.Combine(source, "说明.txt"), "不应导入");
            var library = new HymnLibraryService(Path.Combine(directory, "歌篇库"));
            library.AddOrUpdate(new ProjectionPage
            {
                ContentType = PageContentType.HymnImage,
                Title = "同名歌篇",
                ImageFileName = "同名歌篇.png",
                ImageMimeType = "image/png",
                ImageData = SamplePng()
            });
            var result = library.ImportPreparedFolder(source);
            Equal(3, result.CandidateCount);
            Equal(2, result.ImportedCount);
            Equal(1, result.SkippedDuplicateCount);
            Equal(0, result.FailedFiles.Count);
            Equal(3, library.LoadEntries().Count);
            Equal(1, library.Search("第二首").Count);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }),
    ("拒绝旧版和损坏的投影文件", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.scsermon");
        try
        {
            File.WriteAllText(path, """{"format":"ScriptureCompare.Sermon","formatVersion":1}""");
            Throws<InvalidDataException>(() => new SermonFileService().Import(path, bible));
            File.WriteAllText(path, "{ 这不是有效JSON");
            Throws<InvalidDataException>(() => new SermonFileService().Import(path, bible));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }),
    ("投影文件含无效经节时整份拒绝", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.scsermon");
        try
        {
            File.WriteAllText(path, """
                {
                  "format": "ScriptureCompare.Sermon",
                  "formatVersion": 3,
                  "title": "损坏讲章",
                  "pages": [
                    { "contentType": 0, "displayMode": 0, "fontAdjustment": 0, "passages": [{ "bookId": 40, "chapter": 1, "startVerse": 99, "endVerse": 99 }], "lyrics": [] }
                  ]
                }
                """);
            Throws<InvalidDataException>(() => new SermonFileService().Import(path, bible));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }),
    ("投影文件页面内容不一致时拒绝", () =>
    {
        var bible = SpbBible.Load(biblePath);
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.scsermon");
        try
        {
            File.WriteAllText(path, """
                {
                  "format": "ScriptureCompare.Sermon",
                  "formatVersion": 3,
                  "title": "类型损坏文件",
                  "pages": [
                    {
                      "contentType": 0,
                      "displayMode": 0,
                      "fontAdjustment": 0,
                      "lyrics": ["一句"],
                      "passages": []
                    }
                  ]
                }
                """);
            Throws<InvalidDataException>(() => new SermonFileService().Import(path, bible));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    })
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS  {test.Name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.Error.WriteLine($"FAIL  {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"{tests.Length - failures}/{tests.Length} tests passed");
return failures == 0 ? 0 : 1;

static string FindRepositoryRoot(string start)
{
    var current = new DirectoryInfo(start);
    while (current is not null)
    {
        if (File.Exists(Path.Combine(current.FullName, "ScriptureCompare.sln")))
        {
            return current.FullName;
        }

        current = current.Parent;
    }

    throw new DirectoryNotFoundException("找不到项目根目录。");
}

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
    {
        throw new InvalidOperationException($"预期 {expected}，实际 {actual}");
    }
}

static void Contains(string actual, string expected)
{
    if (!actual.Contains(expected, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"文本中找不到“{expected}”");
    }
}

static void True(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static void Throws<TException>(Action action) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"预期抛出 {typeof(TException).Name}");
}

static byte[] SamplePng() => Convert.FromBase64String(
    "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");

static byte[] SampleJpeg() => Convert.FromBase64String(
    "/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////2wBDAf//////////////////////////////////////////////////////////////////////////////////////wAARCAABAAEDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAX/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIQAxAAAAF//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABBQJ//8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAgBAwEBPwF//8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAgBAgEBPwF//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQAGPwJ//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPyF//9oADAMBAAIAAwAAABAf/8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAgBAwEBPxB//8QAFBEBAAAAAAAAAAAAAAAAAAAAAP/aAAgBAgEBPxB//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPxB//9k=");

static byte[] SyntheticScreenshot(int width, int height)
{
    var pixels = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    for (var x = 0; x < width; x++)
    {
        var offset = (y * width + x) * 4;
        var interfaceBand = y < 120 || y >= 860;
        pixels[offset] = interfaceBand ? (byte)165 : (byte)255;
        pixels[offset + 1] = interfaceBand ? (byte)185 : (byte)255;
        pixels[offset + 2] = interfaceBand ? (byte)20 : (byte)255;
        pixels[offset + 3] = 255;
    }
    for (var line = 0; line < 13; line++)
    {
        var top = 190 + line * 32;
        for (var y = top; y < top + 6; y++)
        for (var x = 92; x < 710; x++)
        {
            var offset = (y * width + x) * 4;
            pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = 25;
        }
    }
    return pixels;
}
