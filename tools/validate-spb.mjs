import { readFileSync } from "node:fs";
import { resolve } from "node:path";

const path = resolve(process.argv[2] ?? "data/CHI_US_corrected.spb");
const lines = readFileSync(path, "utf8").replace(/^\uFEFF/, "").split(/\r?\n/);
const books = [];
const chapters = new Map();
let inVerses = false;

for (let index = 0; index < lines.length; index += 1) {
  const line = lines[index];
  if (!line) continue;
  if (line === "-----") {
    inVerses = true;
    continue;
  }
  if (!inVerses) {
    if (line.startsWith("##")) continue;
    const fields = line.split("\t");
    if (fields.length !== 3) throw new Error(`第${index + 1}行书卷目录格式错误`);
    books.push({ id: Number(fields[0]), name: fields[1], chapterCount: Number(fields[2]) });
    continue;
  }

  const fields = line.split("\t");
  if (fields.length < 5) throw new Error(`第${index + 1}行经节格式错误`);
  const book = Number(fields[1]);
  const chapter = Number(fields[2]);
  const verse = Number(fields[3]);
  const text = fields.slice(4).join("\t").replaceAll(" ", "");
  if (![book, chapter, verse].every(Number.isInteger) || !text) throw new Error(`第${index + 1}行经节无效`);
  const key = `${book}:${chapter}`;
  const map = chapters.get(key) ?? new Map();
  if (map.has(verse)) throw new Error(`第${index + 1}行经节重复`);
  map.set(verse, text);
  chapters.set(key, map);
}

if (books.length !== 66) throw new Error(`应有66卷，实际${books.length}卷`);
for (let expected = 1; expected <= 66; expected += 1) {
  const book = books.find((candidate) => candidate.id === expected);
  if (!book) throw new Error(`缺少书卷编号${expected}`);
  for (let chapter = 1; chapter <= book.chapterCount; chapter += 1) {
    if (!chapters.has(`${expected}:${chapter}`)) throw new Error(`缺少${book.name}第${chapter}章`);
  }
}

const psalm119 = chapters.get("19:119");
if (psalm119?.size !== 176) throw new Error("诗篇119篇不是176节");
if (!chapters.get("23:7")?.get(14)?.includes("必有童女怀孕生子")) throw new Error("以赛亚书7:14校验失败");
if (!chapters.get("40:1")?.get(23)?.includes("以马内利")) throw new Error("马太福音1:23校验失败");
if (!chapters.get("1:1")?.get(1)?.includes("　神")) throw new Error("创世记1:1全角空格校验失败");

const verseCount = [...chapters.values()].reduce((sum, chapter) => sum + chapter.size, 0);
console.log(`SPB OK: ${books.length}卷，${chapters.size}章，${verseCount}节`);
