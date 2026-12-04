using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ScriptureCompare.Core;

var root=FindRoot();
var label=args.FirstOrDefault()??"before";
if(label is not "before" and not "after") throw new ArgumentException("before or after required");
var output=Path.Combine(root,"obj","bible-query-benchmark",label+".json");
var cases=new[] {
 ("cmn-usfm",Path.Combine(root,"cmn-cu89s_usfm.zip")),
 ("dra-usfm",Path.Combine(root,"local-data","bibles","engDRA_usfm.zip")),
 ("dra-vpl",Path.Combine(root,"local-data","bibles","engDRA_vpl.zip")),
 ("dra-usfx",Path.Combine(root,"local-data","bibles","engDRA_usfx.zip"))
};
Directory.CreateDirectory(Path.GetDirectoryName(output)!);
var results=new List<object>();
foreach(var(name,path)in cases) {
 var original=FileHash(path);
 var imported=BibleImportService.Load(path);
 if(!imported.CanUse)throw new InvalidOperationException(imported.Report.ToText());
 var bible=imported.Bible!;
 var ids=bible.Books.Select(book=>book.Id).ToArray();
 Query(bible,ids,2000);
 var samples=new List<object>();
 for(var repeat=0;repeat<3;repeat++) {
  var allocation=GC.GetAllocatedBytesForCurrentThread();
  var timer=Stopwatch.StartNew();
  var checksum=Query(bible,ids,20000);
  timer.Stop();
  var bytes=GC.GetAllocatedBytesForCurrentThread()-allocation;
  samples.Add(new {milliseconds=timer.Elapsed.TotalMilliseconds,allocatedBytes=bytes,checksum});
 }
 var dataHash=DataHash(bible);
 if(FileHash(path)!=original)throw new InvalidOperationException("Source changed");
 results.Add(new{name,bookCount=bible.Books.Count,chapterCount=imported.Report.ChapterCount,verseCount=imported.Report.VerseCount,
  iterations=20000,sourceSha256=original,dataSha256=dataHash,samples});
 Console.WriteLine($"PASS {label} {name}: {bible.Books.Count}/{imported.Report.ChapterCount}/{imported.Report.VerseCount}; "+JsonSerializer.Serialize(samples));
}
File.WriteAllText(output,JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine(output);

static long Query(IBible bible,int[] ids,int count) {
 long checksum=0;
 for(var n=0;n<count;n++) {
  var id=ids[n%ids.Length];
  var book=bible.GetBook(id);
  var chapters=bible.GetChapterNumbers(id);
  checksum+=book.Id+chapters.Count+chapters[n%chapters.Count];
 }
 return checksum;
}
static string FileHash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
static string DataHash(IBible bible) {
 using var buffer=new MemoryStream();
 using(var writer=new Utf8JsonWriter(buffer)) {
  writer.WriteStartArray();
  foreach(var book in bible.Books) {
   writer.WriteStartObject();writer.WriteNumber("id",book.Id);writer.WriteString("name",book.Name);writer.WriteString("code",book.Code);
   writer.WriteNumber("group",(int)book.Testament);writer.WriteNumber("maxChapter",book.ChapterCount);writer.WriteStartArray("chapters");
   foreach(var chapter in bible.GetChapterNumbers(book.Id)) {
    writer.WriteStartObject();writer.WriteNumber("chapter",chapter);writer.WriteStartArray("verses");
    foreach(var verse in bible.GetChapter(book.Id,chapter)) {
     writer.WriteStartArray();writer.WriteNumberValue(verse.Number);writer.WriteNumberValue(verse.EndNumber);writer.WriteStringValue(verse.Text);writer.WriteEndArray();
    }
    writer.WriteEndArray();writer.WriteEndObject();
   }
   writer.WriteEndArray();writer.WriteEndObject();
  }
  writer.WriteEndArray();
 }
 return Convert.ToHexString(SHA256.HashData(buffer.ToArray()));
}
static string FindRoot() {
 for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent)
  if(File.Exists(Path.Combine(dir.FullName,"ScriptureCompare.sln")))return dir.FullName;
 throw new DirectoryNotFoundException();
}
