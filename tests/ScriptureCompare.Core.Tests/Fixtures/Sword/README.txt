These four tiny synthetic module archives contain no copyrighted Bible text.
They were generated from fixture.osis.xml with the official CrossWire osis2mod
from SWORD commit a711004e4987ee53707d094f31867de53e666bbf (1.9.0).

Rebuild each module into a new, empty modules/texts/<lowercase driver>/fixture folder:
  osis2mod <folder> fixture.osis.xml -z z -b 3       (zText)
  osis2mod <folder> fixture.osis.xml -z z -b 3 -s 4  (zText4)
  osis2mod <folder> fixture.osis.xml                 (RawText)
  osis2mod <folder> fixture.osis.xml -s 4            (RawText4)

Archive the module files plus the included mods.d/fixture.conf, with no common
wrapper directory. All configurations specify SourceType=OSIS, Encoding=UTF-8,
Versification=KJV and OSISqToTick=false. Compressed modules use ZIP/CHAPTER.

The first two verses have identical text but distinct storage records. Verses
3 and 4 are one linked entry. Verse 5 contains only a note. The importer must
not infer linkage from text equality or include notes as scripture.
