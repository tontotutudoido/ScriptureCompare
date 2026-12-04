// SPDX-License-Identifier: GPL-2.0-only
// An isolated adapter to CrossWire SWORD. No native code is loaded by the GUI.
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (args.Length != 4) return 2;
try
{
    var native = Path.GetFullPath(args[0]);
    var root = Path.GetFullPath(args[1]);
    var moduleName = args[2];
    var output = args[3];
    var api = new SwordApi(native);
    var manager = api.New(root.Replace('\\', '/'));
    if (manager == 0) throw new InvalidDataException("SWORD 无法创建模块读取器。");
    try
    {
        var handle = api.Module(manager, moduleName);
        if (handle == 0) throw new InvalidDataException("SWORD 没有找到配置指定的模块。");
        var driver = api.Config(handle, "ModDrv");
        var isLinked = api.LinkedFunction(driver);
        var module = Marshal.ReadIntPtr(handle); // fixed upstream flatapi HandleSWModule first field: SWModule *mod
        api.SetKey(handle, "=Gen.1.1");
        var key = api.Key(module, 0);
        if (key == 0) throw new InvalidDataException("SWORD 模块不是经文章节模块。");
        nint previous = 0;
        string? previousRef = null;
        long characters = 0;
        using var writer = new StreamWriter(output, false, new UTF8Encoding(false));
        writer.WriteLine(JsonSerializer.Serialize(new { kind = "module", name = moduleName, title = api.Description(handle), driver, versification = api.Config(handle, "Versification"), sourceType = api.Config(handle, "SourceType"), encoding = api.Config(handle, "Encoding") }));
        try
        {
            for (var count = 0; ; count++)
            {
                if (count >= 100000) throw new InvalidDataException("SWORD 章节数超过支持范围。");
                var values = api.Children(handle);
                var reference = values[7];
                if (reference == previousRef) throw new InvalidDataException("SWORD 章节遍历未能前进。");
                var raw = api.Raw(handle);
                characters += raw.Length;
                if (raw.Length > 2 * 1024 * 1024 || characters > 128 * 1024 * 1024) throw new InvalidDataException("SWORD 正文超过支持的大小限制。");
                var linked = previous != 0 && raw.Length != 0 && isLinked(module, previous, key) != 0;
                writer.WriteLine(JsonSerializer.Serialize(new { kind = "verse", reference, book = values[10], chapter = values[2], number = values[3], bookName = values[6], raw, linked }));
                if ((count & 255) == 0)
                {
                    writer.Flush();
                    if (writer.BaseStream.Position > 256L * 1024 * 1024) throw new InvalidDataException("SWORD 导出文件超过大小限制。");
                }
                if (previous != 0) api.DeleteKey(previous);
                previous = api.CloneKey(key);
                previousRef = reference;
                api.IncrementKey(key, 1); // VerseKey increment keeps empty verses and linked verse identities.
                if (api.KeyError(key) != 0) break;
            }
        }
        finally { if (previous != 0) api.DeleteKey(previous); }
    }
    finally { api.DeleteManager(manager); }
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

sealed class SwordApi
{
    private readonly nint _dll;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint NewDelegate([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint ModuleDelegate(nint manager, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void DeleteDelegate(nint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate byte SetDelegate(nint module, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint GetDelegate(nint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint ConfigDelegate(nint module, [MarshalAs(UnmanagedType.LPUTF8Str)] string key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate nint KeyDelegate(nint module, nint key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate void IncrementDelegate(nint key, int steps);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate byte ErrorDelegate(nint key);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] internal delegate byte LinkedDelegate(nint module, nint left, nint right);
    internal readonly NewDelegate New;
    internal readonly ModuleDelegate Module;
    internal readonly DeleteDelegate DeleteManager;
    internal readonly SetDelegate SetKey;
    internal readonly KeyDelegate Key;
    internal readonly GetDelegate CloneKey;
    internal readonly DeleteDelegate DeleteKey;
    internal readonly IncrementDelegate IncrementKey;
    internal readonly ErrorDelegate KeyError;
    private readonly GetDelegate _children, _raw, _description;
    private readonly ConfigDelegate _config;
    internal SwordApi(string directory)
    {
        // The few C++ entry points below are verified against exactly this
        // upstream binary, rather than assuming a stable C++ object ABI.
        var libraryPath = Path.Combine(directory, "libsword-1-9-0.dll");
        using (var input = File.OpenRead(libraryPath))
            if (Convert.ToHexString(SHA256.HashData(input)) != "3722D927F38071F1ABB79532E2426AE452FD97CD3A0808AE1F414FF2E921350F")
                throw new InvalidDataException("SWORD 引擎版本或校验值不匹配，请使用软件附带的原版读取工具。");
        SetDefaultDllDirectories(0x1000); // default safe directories
        if (AddDllDirectory(directory) == 0) throw new InvalidDataException("SWORD 动态库目录无效。");
        _dll = NativeLibrary.Load(libraryPath);
        New = Get<NewDelegate>("org_crosswire_sword_SWMgr_newWithPath");
        Module = Get<ModuleDelegate>("org_crosswire_sword_SWMgr_getModuleByName");
        DeleteManager = Get<DeleteDelegate>("org_crosswire_sword_SWMgr_delete");
        SetKey = Get<SetDelegate>("org_crosswire_sword_SWModule_setKeyText");
        _children = Get<GetDelegate>("org_crosswire_sword_SWModule_getKeyChildren");
        _raw = Get<GetDelegate>("org_crosswire_sword_SWModule_getRawEntry");
        _description = Get<GetDelegate>("org_crosswire_sword_SWModule_getDescription");
        _config = Get<ConfigDelegate>("org_crosswire_sword_SWModule_getConfigEntry");
        Key = Get<KeyDelegate>("_ZNK5sword6SWText16getVerseKeyConstEPKNS_5SWKeyE");
        CloneKey = Get<GetDelegate>("_ZNK5sword8VerseKey5cloneEv");
        DeleteKey = Get<DeleteDelegate>("_ZN5sword8VerseKeyD0Ev");
        IncrementKey = Get<IncrementDelegate>("_ZN5sword8VerseKey9incrementEi");
        KeyError = Get<ErrorDelegate>("_ZN5sword5SWKey8popErrorEv");
    }
    internal LinkedDelegate LinkedFunction(string driver) => Get<LinkedDelegate>(driver switch
    {
        "zText" => "_ZThn104_NK5sword5zText8isLinkedEPKNS_5SWKeyES3_",
        "zText4" => "_ZThn104_NK5sword6zText48isLinkedEPKNS_5SWKeyES3_",
        "RawText" => "_ZNK5sword7RawText8isLinkedEPKNS_5SWKeyES3_",
        "RawText4" => "_ZNK5sword8RawText48isLinkedEPKNS_5SWKeyES3_",
        _ => throw new InvalidDataException($"暂不支持 SWORD 驱动：{driver}。")
    });
    internal string Raw(nint handle) => Utf8(_raw(handle));
    internal string Description(nint handle) => Utf8(_description(handle));
    internal string Config(nint handle, string name) => Utf8(_config(handle, name));
    internal string[] Children(nint handle)
    {
        var result = _children(handle);
        if (result == 0) throw new InvalidDataException("SWORD 经文章节信息不存在。");
        var values = new string[12];
        for (var i = 0; i < values.Length; i++) values[i] = Utf8(Marshal.ReadIntPtr(result, i * IntPtr.Size));
        return values;
    }
    private T Get<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_dll, name));
    private static string Utf8(nint value) => Marshal.PtrToStringUTF8(value) ?? "";
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint AddDllDirectory(string path);
}
