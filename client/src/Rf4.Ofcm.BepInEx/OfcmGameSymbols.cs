using System.Reflection;

namespace Rf4.Ofcm.BepInEx;

/// <summary>
/// Maps OFCM's canonical (4.0.25034) obfuscated symbol names to runtime names for builds
/// whose metadata uses different obfuscated identifiers (e.g. 4.0.25696).
/// Default/non-matching profiles return every name unchanged, preserving 25034 behavior.
/// </summary>
internal static class OfcmGameSymbols
{
    private const string CatalogType25696 = "JIIIIJIJJJJIJIJJJJJIJJIIJIIIJJJIJIJIIIIJJJIJIJI";
    private const string TokenRpcTypeCanonical = "kdnajnloahj";
    private const string LegacyGenericByIdCanonical = "gccllnckgck";

    // 4.0.25696 static Token RPC methods verified against metadata and interop signatures:
    // (Il2CppStringArray, int, string, string, bool, JIJJIJII...): IIJJIJJJJ...
    private static readonly HashSet<string> TokenMethodNames25696 = new(StringComparer.Ordinal)
    {
        "IJIJJIIIJJIJIJIJIJJIIIIJIJIJIIIJIJIJJJIIJIIIIII",
        "IJIIJJJIIJIJJJIIIJIIJIIJIJJJIJJIJIJJJJIIJJIIJII",
    };

    private static readonly object ProfileGate = new();
    private static bool _profile25696Confirmed;

    /// <summary>
    /// Resolves the 25696 profile without permanently caching negative results: if called before
    /// Assembly-CSharp / the 25696 catalog type is loaded, a negative answer must not stick.
    /// Only a positive match is cached for the lifetime of the process.
    /// </summary>
    internal static bool Is25696Profile
    {
        get
        {
            if (Volatile.Read(ref _profile25696Confirmed)) return true;
            lock (ProfileGate)
            {
                if (_profile25696Confirmed) return true;
                var found = Detect25696Profile();
                if (found) Volatile.Write(ref _profile25696Confirmed, true);
                return found;
            }
        }
    }

    private static bool Detect25696Profile()
    {
        return ResolveProfile25696(IsCatalogTypeLoaded);
    }

    // Pure/injectable seam for unit tests: positive lookup returns true, negative lookup returns false
    // and callers are expected to invoke this again later rather than caching false forever.
    internal static bool ResolveProfile25696(Func<bool> catalogTypePresent)
    {
        try { return catalogTypePresent(); }
        catch { return false; }
    }

    private static bool IsCatalogTypeLoaded()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                if (assembly.GetType(CatalogType25696, false) is not null)
                    return true;
            }
            catch
            {
                // Ignore partially loaded or dynamic assemblies.
            }
        }

        return false;
    }

    private static readonly Dictionary<string, string> Map25696 = new(StringComparer.Ordinal)
    {
        // Type names
        ["ggpihadkneh"] = CatalogType25696,
        ["jjpjbijlcgl"] = "IJIJIIIJJJJIJJIJIIIIJJJJIIIIIIIJJJIIIJIJJIIIIJI",
        ["nnfmkefpbdi"] = "JJIJJIJIJIIIJIIIJJJJJJIIJJJIIJIIJJJJJJIJJJJIIII",
        ["chjdjiohcbo"] = "IJJJJJJIJJIJJJIJIJIJIIJIIIJJIIIIIJJJIJIJIJIJJII",
        [TokenRpcTypeCanonical] = "IIJJIJJJJJIIIIIJJJJIIIIJIIIJJJIIIJIJJJIIJJJJIJJ",
        // Asset loader static class (14 non-accessor methods matching 4.0.25034 signature multiset)
        ["pgohfpicjjd"] = "JIIJIIIIIIIIIIIJJJIIIIJJJJJIIJIJJIIJJIIJIIIJJJJ",
        // Chat message type and its level/time enums
        ["clllmakjgcg"] = "IJIJIJJJIJJIJIIIIJJJIJIIJIJJIIJIIIJIIJIJJJJJIII",
        ["khlnaplhjbe"] = "JIJIIIIIJIJJIIJJJIIIJIJJJJIJIIIJIJIIIIJIIIJJJIJ",
        ["donpgkimldc"] = "IIIJJIJIJJIIIJIIIJIIJJJIJIIIJIIIIJIIIIJIJIJJIII",

        // Item catalog dictionary / rebuild / localization chain
        ["eionfooedch"] = "IJJIIJIJJJIIJIJJIJJIIJJJJJIJIJJJJIIJIIJIIJIJJ",
        ["nkjkfcopapo"] = "IIIIJIIIJIJJIJIIJJIIJJIIIIJIJIJJIIIIIIIJJJIJJJJ",
        ["hdnfafhbdnn"] = "_IJIJIJJIJIJJIIJIJIIIIJIIIIJIJIJJIIIIIJIJJJJJJJJ_k__BackingField",
        ["nbkhfhenbag"] = "JIIJJJIIJJIIIIIJIIJJIIJIJIJJIJJIJIJIIIIIJJJJJIJ",

        // Item config fields (systemId, numericId, brand, category, model/asset, family, listing key)
        ["chfafilgifj"] = "JIJIIJIIIIJJIJJJJJJJIIIJJIJIIJJJIIJJIJJIIJIJJIJ",
        ["iofbjlaadfg"] = "IJIJJIIJIJJIJIJJIJIJIIJJJIJIJJJJJJIJIJJIJJIIIJJ",
        ["lleaklpfafc"] = "JJJIIIIIIIIJIIJIJIJJIJIIJJJIIJIIJJIJJJIJIJJJIIJ",
        ["mgkfaekpnoj"] = "IJIJIJJJIJIIIJJIIIJIIIJJIJJIJIIJIIIJIIIIIIJJIJJ",
        ["mnaoppceedb"] = "IIIIJJIIJJJIIIJJIJJIJIJIIJIIJIJIIIIJIIIIIIIJJIJ",
        ["icjbboidfga"] = "IJIIJIIIIJIJIJIIJIJJJJJIJJJJJIIIIJJIJIIJIIJIIJJ",
        ["hbeoppcmhgg"] = "JJJJJJJIJJJIIIIIJJJJIJJJIIJIIJIIIJJIJIJJJJIJJJJ",
        ["nhjofmmmngl"] = "IIJIIIJIJIJIJIIJJIIJIIJJIJIIJIJIIIJJIIJJJIIJJII",

        // Asset loader methods: sync(string,string)->T, async(string,string,cb), async(meta,cb) generic/non-generic pair.
        // Note: legacy generic loader method "gccllnckgck" is intentionally NOT mapped (see InstallAssetOverride).
        ["lcoiijaoppd"] = "IJJIJJJIJIJJJJJJJJJIIJIJIJIIJJIIJIJJJJIIJJIJJIJ",
        ["jjflnmdjdeh"] = "IJJIJJJJIJIJIJIJIJJIIIJJJJJIJJJJIJJIJIIIIIJIIJI",
        ["nnpnjehminp"] = "JIIJJJIJJJIJIJIIIJJIIIIJJJJJJIIIJJJIIJIJIIIIJIJ",

        // FishAssetCollection singleton property and RUIAsyncTextureWidget key/texture properties
        ["ehjeienekge"] = "JJIIIJIJJJJIJIIIIJIIJIIJJIIIJJIJJJJJJIJIIJIIIJI",
        ["gegnmcbngjg"] = "JIIJIIIIIJJIJIJJIJJIJJJJIIJIJIIJJIJJIJJJJIJIIIJ",
        ["dhjnaahddhd"] = "IJJJIIJJJJIJIIJIJIJIIIJJIJIJIIJJIJIJJIIJJJJIIII",

        // Local chat message factory (7-overload group containing unique (level, string, time) overload)
        // and the enum member names used with Enum.Parse (level=2, time=0).
        ["abnpfjldhld"] = "JIJIJJJJIJJIIJJIJIIIIIIIJJJIIIJIIJIJIIIJIIJIIJJ",
        ["nnfagicdine"] = "IIJJJIIJIJJJJJJIIIJJJJIJJIJJJJIJJIIJIIJIJJJIJJI",
        ["npjbloigmen"] = "IJJJIJJJJIIJIJJIIJJJIIJIIIJIJJJJJJIJIJIIIJIJIIJ",

        // Scene catalog string arrays and predicate methods
        ["difbojhlonk"] = "JIIIJJIIIJIJJJJIIJIJJJJJIIJJJJJJIJIIIJIJIJIIJJI",
        ["lnoceaahppi"] = "JJJJJIJJJJJIJIIJJIJJIIJJIIJJIJIIJJIIJJIJJJJIIII",
        ["oekoihiijjj"] = "JJJJJIIJIJJIIIIJIIIJJIJJIJJJIJIJIJIIIIJJJIIJJJJ",
        ["hpkjgmkmkdf"] = "JJJJIIJJIJIIIIIIIJIIJIIIJIJIJJIIIJIIJJIIJIJJJIJ",
        ["aeeldfdmmhb"] = "IIJIIIIIIJIIIJJIIJIIJIJJIJIJIIJJIIJIJJIIIJIJIJI",
        ["mfmfphahkne"] = "JIIJJJJIIIJIIJJJIJIJJJIIJJJJIJJIIIIIIIJJIJIJJJJ",
    };

    internal static string Map(string name) => MapCore(Is25696Profile, name);

    internal static string MapCore(bool is25696, string name)
    {
        if (!is25696 || string.IsNullOrEmpty(name))
            return name;
        return Map25696.TryGetValue(name, out var mapped) ? mapped : name;
    }

    internal static bool IsTokenCaptureMethod(Type rpcType, MethodInfo method, bool? profile25696Override = null)
    {
        if (!method.IsStatic || method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal))
            return false;
        var parameters = method.GetParameters();
        if (parameters.Length < 3 || parameters[2].ParameterType != typeof(string))
            return false;
        var is25696 = profile25696Override ?? Is25696Profile;
        if (!is25696)
            return string.Equals(method.Name, "dcekhfpjehi", StringComparison.Ordinal);

        // 4.0.25696: require both the verified obfuscated method name and the exact signature
        // (Il2CppStringArray, int, string, string, bool, ...) returning rpcType. Prefix reads argument 2.
        return method.ReturnType == rpcType
            && TokenMethodNames25696.Contains(method.Name)
            && parameters.Length == 6
            && parameters[0].ParameterType.Name == "Il2CppStringArray"
            && parameters[1].ParameterType == typeof(int)
            && parameters[3].ParameterType == typeof(string)
            && parameters[4].ParameterType == typeof(bool);
    }

    internal static IEnumerable<string> TokenCaptureMethodNames25696 => TokenMethodNames25696;
}
