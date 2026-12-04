namespace ScriptureCompare.Core;

internal static class BibleBookCatalog
{
    private static readonly string[] Codes =
    [
        "GEN", "EXO", "LEV", "NUM", "DEU", "JOS", "JDG", "RUT", "1SA", "2SA", "1KI", "2KI", "1CH", "2CH", "EZR", "NEH", "EST", "JOB", "PSA", "PRO", "ECC", "SNG", "ISA", "JER", "LAM", "EZK", "DAN", "HOS", "JOL", "AMO", "OBA", "JON", "MIC", "NAM", "HAB", "ZEP", "HAG", "ZEC", "MAL",
        "MAT", "MRK", "LUK", "JHN", "ACT", "ROM", "1CO", "2CO", "GAL", "EPH", "PHP", "COL", "1TH", "2TH", "1TI", "2TI", "TIT", "PHM", "HEB", "JAS", "1PE", "2PE", "1JN", "2JN", "3JN", "JUD", "REV"
    ];
    private static readonly string[] OsisCodes = "Gen Exod Lev Num Deut Josh Judg Ruth 1Sam 2Sam 1Kgs 2Kgs 1Chr 2Chr Ezra Neh Esth Job Ps Prov Eccl Song Isa Jer Lam Ezek Dan Hos Joel Amos Obad Jonah Mic Nah Hab Zeph Hag Zech Mal Matt Mark Luke John Acts Rom 1Cor 2Cor Gal Eph Phil Col 1Thess 2Thess 1Tim 2Tim Titus Phlm Heb Jas 1Pet 2Pet 1John 2John 3John Jude Rev".Split(' ');
    private static readonly string[] BibleWorksCodes = "GEN EXO LEV NUM DEU JOS JDG RUT 1SA 2SA 1KI 2KI 1CH 2CH EZR NEH EST JOB PSA PRO ECC SOL ISA JER LAM EZE DAN HOS JOE AMO OBA JON MIC NAH HAB ZEP HAG ZEC MAL MAT MAR LUK JOH ACT ROM 1CO 2CO GAL EPH PHI COL 1TH 2TH 1TI 2TI TIT PHM HEB JAM 1PE 2PE 1JO 2JO 3JO JUD REV".Split(' ');
    private static readonly string[] EnglishNames = "Genesis|Exodus|Leviticus|Numbers|Deuteronomy|Joshua|Judges|Ruth|1 Samuel|2 Samuel|1 Kings|2 Kings|1 Chronicles|2 Chronicles|Ezra|Nehemiah|Esther|Job|Psalms|Proverbs|Ecclesiastes|Song of Solomon|Isaiah|Jeremiah|Lamentations|Ezekiel|Daniel|Hosea|Joel|Amos|Obadiah|Jonah|Micah|Nahum|Habakkuk|Zephaniah|Haggai|Zechariah|Malachi|Matthew|Mark|Luke|John|Acts|Romans|1 Corinthians|2 Corinthians|Galatians|Ephesians|Philippians|Colossians|1 Thessalonians|2 Thessalonians|1 Timothy|2 Timothy|Titus|Philemon|Hebrews|James|1 Peter|2 Peter|1 John|2 John|3 John|Jude|Revelation".Split('|');
    // Codes follow the USFM 3.1 book identifier list; these are grouping hints,
    // not a required canon or a chapter/verse mapping.
    // https://docs.usfm.bible/usfm/3.1.1/doc/books.html
    private static readonly HashSet<string> AdditionalOldTestament = new(StringComparer.Ordinal)
    {
        "TOB", "JDT", "ESG", "WIS", "SIR", "BAR", "LJE", "S3Y", "SUS", "BEL",
        "1MA", "2MA", "3MA", "4MA", "1ES", "2ES", "MAN", "PS2", "ODA", "PSS",
        "EZA", "5EZ", "6EZ", "DAG", "PS3", "2BA", "LBA", "JUB", "ENO", "1MQ",
        "2MQ", "3MQ", "REP", "4BA", "ADE", "JSA", "JDB", "TBS", "SST", "DNT", "BLT", "PSO", "PJE"
    };
    private static readonly Dictionary<string, string> Aliases = CreateAliases();

    internal static string NormalizeCode(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (Aliases.TryGetValue(Key(value), out var code)) return code;
        var literal = value.Trim().ToUpperInvariant();
        if (IsLiteralCode(literal)) return literal;
        throw new InvalidDataException($"无法识别的书卷编号：{value}。请使用来源中的合法三字符书卷代码。");
    }
    internal static int GetId(string code)
    {
        code = NormalizeCode(code);
        var legacy = Array.IndexOf(Codes, code);
        if (legacy >= 0) return legacy + 1;
        var value = 0;
        foreach (var character in code) value = value * 36 + (character <= '9' ? character - '0' : character - 'A' + 10);
        return 1000 + value;
    }
    internal static string GetCode(int id)
    {
        if (id is >= 1 and <= 66) return Codes[id - 1];
        if (id is < 1000 or > 47655) throw new InvalidDataException($"无效的书卷标识：{id}。");
        var value = id - 1000;
        var code = new char[3];
        for (var index = 2; index >= 0; index--)
        {
            var digit = value % 36;
            code[index] = (char)(digit < 10 ? '0' + digit : 'A' + digit - 10);
            value /= 36;
        }
        var result = new string(code);
        if (GetId(result) != id) throw new InvalidDataException($"书卷标识与规范代码不一致：{id}。");
        return result;
    }
    internal static string GetName(int id) => id is >= 1 and <= 66 ? EnglishNames[id - 1] : GetCode(id);
    internal static Testament GetTestament(int id) => GetTestament(GetCode(id));
    internal static Testament GetTestament(string code)
    {
        code = NormalizeCode(code);
        var legacy = Array.IndexOf(Codes, code);
        if (legacy is >= 0 and < 39 || AdditionalOldTestament.Contains(code)) return Testament.Old;
        return legacy >= 39 ? Testament.New : Testament.Other;
    }
    internal static bool IsSupplementary(string code) => code.ToUpperInvariant() is "FRT" or "INT" or "BAK" or "OTH" or "GLO" or "CNC" or "TDX" or "NDX";
    private static bool IsLiteralCode(string value) => value.Length == 3 && value.All(c => c is >= 'A' and <= 'Z' or >= '0' and <= '9');
    private static string Key(string value) => string.Concat(value.Where(c => !char.IsWhiteSpace(c) && c is not '-' and not '_' and not '.')).ToUpperInvariant();
    private static Dictionary<string, string> CreateAliases()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < Codes.Length; i++)
            foreach (var alias in new[] { Codes[i], OsisCodes[i], EnglishNames[i], BibleWorksCodes[i] }) result[Key(alias)] = Codes[i];
        result["SONGOFSONGS"] = "SNG";
        result["CANTICLES"] = "SNG";
        result["PSALM"] = "PSA";
        result["1PETER"] = "1PE";
        result["2PETER"] = "2PE";
        // Official CrossWire OSIS-to-USFM identifiers. Separate additions retain
        // separate IDs; e.g. Esther and Greek Esther are never folded together.
        // https://wiki.crosswire.org/OSIS_Book_Abbreviations
        foreach (var pair in new[]
        {
            ("Tob", "TOB"), ("Jdt", "JDT"), ("EsthGr", "ESG"), ("AddEsth", "ADE"),
            ("Wis", "WIS"), ("Sir", "SIR"), ("Bar", "BAR"), ("EpJer", "LJE"),
            ("DanGr", "DAG"), ("PrAzar", "S3Y"), ("Sus", "SUS"), ("Bel", "BEL"),
            ("1Macc", "1MA"), ("2Macc", "2MA"), ("3Macc", "3MA"), ("4Macc", "4MA"),
            ("PrMan", "MAN"), ("1Esd", "1ES"), ("2Esd", "2ES"), ("AddPs", "PS2"),
            ("Odes", "ODA"), ("PssSol", "PSS"), ("JoshA", "JSA"), ("JudgB", "JDB"),
            ("TobS", "TBS"), ("SusTh", "SST"), ("DanTh", "DNT"), ("BelTh", "BLT"),
            ("EpLao", "LAO"), ("5Ezra", "5EZ"), ("4Ezra", "EZA"), ("6Ezra", "6EZ"),
            ("PrSol", "PSO"), ("PrJer", "PJE"), ("1En", "ENO"), ("Jub", "JUB"),
            ("4Bar", "4BA"), ("1Meq", "1MQ"), ("2Meq", "2MQ"), ("3Meq", "3MQ"),
            ("2Bar", "2BA"), ("EpBar", "LBA"), ("5ApocSyrPss", "PS3")
        }) result[Key(pair.Item1)] = pair.Item2;
        return result;
    }
}
