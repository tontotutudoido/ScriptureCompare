using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ScriptureCompare.Core;

/// <summary>
/// Reads only verified translation-level metadata. Book headings and filename
/// codes are deliberately not interpreted as names for the whole translation.
/// Optional metadata can fail without making readable scripture unusable.
/// </summary>
internal static class BibleMetadataReader
{
    private const int MaxMetadataBytes = 1024 * 1024;
    private const int MaxNameLength = 200;
    private sealed record Name(string Title, string? Abbreviation, int Priority);

    internal static IBible Apply(string path, IBible bible, string format)
    {
        // The SWORD adapter already uses its module's Description setting.
        if (format == "SWORD 模块") return bible;
        try
        {
            var names = new List<Name>();
            if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                using var archive = ZipFile.OpenRead(path);
                if (archive.Entries.Count > 4096) return bible;
                foreach (var entry in archive.Entries.Where(e => e.Name.Length > 0))
                {
                    var extension = Path.GetExtension(entry.Name).ToLowerInvariant();
                    if (extension is ".xml" or ".osis")
                    {
                        using var stream = entry.Open();
                        if (TryXmlName(stream) is { } name) names.Add(name);
                    }
                    else if ((entry.Name.Equals("copr.htm", StringComparison.OrdinalIgnoreCase) ||
                              entry.Name.EndsWith("_about.htm", StringComparison.OrdinalIgnoreCase)) &&
                             entry.Length <= MaxMetadataBytes)
                    {
                        using var stream = entry.Open();
                        if (TryEbibleHtmlName(stream, entry.Name) is { } name) names.Add(name);
                    }
                }
            }
            else if (Path.GetExtension(path).ToLowerInvariant() is ".xml" or ".osis")
            {
                using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (TryXmlName(stream) is { } name) names.Add(name);
            }
            if (names.Count == 0) return bible;
            var priority = names.Min(n => n.Priority);
            var candidates = names.Where(n => n.Priority == priority).ToArray();
            // Ambiguous metadata is not resolved by archive order.
            if (candidates.Select(n => n.Title).Distinct(StringComparer.Ordinal).Count() != 1) return bible;
            var selected = candidates[0];
            var abbreviations = candidates.Select(n => n.Abbreviation).Where(a => a is not null).Distinct(StringComparer.Ordinal).ToArray();
            return new NamedBible(bible, selected.Title, abbreviations.Length == 1 ? abbreviations[0] : null);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                             InvalidDataException or XmlException or DecoderFallbackException or ArgumentException)
        {
            return bible;
        }
    }

    internal static bool IsOptionalMetadataFileName(string name) =>
        name.Equals("BookNames.xml", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("metadata.xml", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("-VernacularAdditional.xml", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith("-VernacularParms.xml", StringComparison.OrdinalIgnoreCase);

    private static Name? TryXmlName(Stream stream)
    {
        try
        {
            using var reader = XmlReader.Create(stream, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxMetadataBytes,
                IgnoreComments = true,
                IgnoreProcessingInstructions = true,
                CloseInput = false
            });
            reader.MoveToContent();
            if (reader.LocalName == "DBLMetadata")
            {
                if (reader.GetAttribute("type") is { Length: > 0 } type && type != "text") return null;
                var depth = reader.Depth;
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.Depth != depth + 1) continue;
                    if (reader.LocalName != "identification") continue;
                    using var subtree = reader.ReadSubtree();
                    var identification = XElement.Load(subtree);
                    var title = ChildText(identification, "nameLocal") ?? ChildText(identification, "name");
                    var abbreviation = ChildText(identification, "abbreviationLocal") ?? ChildText(identification, "abbreviation");
                    return title is null ? null : new Name(title, abbreviation, 0);
                }
            }
            else if (reader.LocalName == "osis")
            {
                while (reader.Read())
                {
                    if (reader.NodeType != XmlNodeType.Element || reader.Depth != 1 || reader.LocalName != "osisText") continue;
                    var workId = reader.GetAttribute("osisIDWork");
                    if (string.IsNullOrWhiteSpace(workId)) return null;
                    while (reader.Read())
                    {
                        if (reader.NodeType != XmlNodeType.Element || reader.Depth != 2) continue;
                        if (reader.LocalName != "header") return null;
                        using var subtree = reader.ReadSubtree();
                        var header = XElement.Load(subtree);
                        var works = header.Elements().Where(e => e.Name.LocalName == "work" &&
                            (string?)e.Attribute("osisWork") == workId).ToArray();
                        if (works.Length != 1) return null;
                        var title = ChildText(works[0], "title");
                        return title is null ? null : new Name(title, null, 1);
                    }
                    return null;
                }
            }
            return null;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or XmlException or ArgumentException)
        {
            return null;
        }
    }

    private static string? ChildText(XElement parent, string name)
    {
        var elements = parent.Elements().Where(e => e.Name.LocalName == name).ToArray();
        if (elements.Length != 1 || elements[0].HasElements) return null;
        return CleanName(elements[0].Value);
    }

    private static Name? TryEbibleHtmlName(Stream stream, string fileName)
    {
        try
        {
            using var output = new MemoryStream();
            var buffer = new byte[8192];
            int read;
            while ((read = stream.Read(buffer)) > 0)
            {
                if (output.Length + read > MaxMetadataBytes) return null;
                output.Write(buffer, 0, read);
            }
            var html = new UTF8Encoding(false, true).GetString(output.ToArray());
            // These are the actual eBible/Haiola copyright and VPL-about
            // layouts. Their HTML <title> is not consistently a Bible name.
            if (!html.Contains("eBible.org", StringComparison.OrdinalIgnoreCase)) return null;
            if (fileName.Equals("copr.htm", StringComparison.OrdinalIgnoreCase) &&
                (!html.Contains("HTML generated with", StringComparison.Ordinal) ||
                 !html.Contains("Haiola", StringComparison.OrdinalIgnoreCase))) return null;
            if (fileName.EndsWith("_about.htm", StringComparison.OrdinalIgnoreCase) &&
                !html.Contains("This archive contains BIBLE TEXT ONLY.", StringComparison.Ordinal)) return null;
            var matches = Regex.Matches(html, @"<h1(?:\s[^<>]*)?>\s*([^<>]+?)\s*</h1\s*>",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
            if (matches.Count != 1) return null;
            var title = CleanName(WebUtility.HtmlDecode(matches[0].Groups[1].Value));
            return title is null ? null : new Name(title, null, 2);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or DecoderFallbackException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string? CleanName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 1024) return null;
        var name = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length is > 0 and <= MaxNameLength && !name.Any(char.IsControl) ? name : null;
    }
}
