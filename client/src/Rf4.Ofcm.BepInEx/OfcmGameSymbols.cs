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
    private static readonly Lazy<bool> Profile25696 = new(Detect25696Profile);

    internal static bool Is25696Profile => Profile25696.Value;

    private static readonly Dictionary<string, string> Map25696 = new(StringComparer.Ordinal)
    {
        // Type names
        ["ggpihadkneh"] = CatalogType25696,
        ["jjpjbijlcgl"] = "IJIJIIIJJJJIJJIJIIIIJJJJIIIIIIIJJJIIIJIJJIIIIJI",
        ["nnfmkefpbdi"] = "JJIJJIJIJIIIJIIIJJJJJJIIJJJIIJIIJJJJJJIJJJJIIII",
        ["chjdjiohcbo"] = "IJJJJJJIJJIJJJIJIJIJIIJIIIJJIIIIIJJJIJIJIJIJJII",
        ["kdnajnloahj"] = "IIJJIJJJJJIIIIIJJJJIIIIJIIIJJJIIIJIJJJIIJJJJIJJ",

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

        // Scene catalog string arrays and predicate methods
        ["difbojhlonk"] = "JIIIJJIIIJIJJJJIIJIJJJJJIIJJJJJJIJIIIJIJIJIIJJI",
        ["lnoceaahppi"] = "JJJJJIJJJJJIJIIJJIJJIIJJIIJJIJIIJJIIJJIJJJJIIII",
        ["oekoihiijjj"] = "JJJJJIIJIJJIIIIJIIIJJIJJIJJJIJIJIJIIIIJJJIIJJJJ",
        ["hpkjgmkmkdf"] = "JJJJIIJJIJIIIIIIIJIIJIIIJIJIJJIIIJIIJJIIJIJJJIJ",
        ["aeeldfdmmhb"] = "IIJIIIIIIJIIIJJIIJIIJIJJIJIJIIJJIIJIJJIIIJIJIJI",
        ["mfmfphahkne"] = "JIIJJJJIIIJIIJJJIJIJJJIIJJJJIJJIIIIIIIJJIJIJJJJ",
    };

    private static bool Detect25696Profile()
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

    internal static string Map(string name) => MapCore(Is25696Profile, name);

    internal static string MapCore(bool is25696, string name)
    {
        if (!is25696 || string.IsNullOrEmpty(name))
            return name;
        return Map25696.TryGetValue(name, out var mapped) ? mapped : name;
    }

    internal static bool IsTokenCaptureMethod(Type rpcType, MethodInfo method)
    {
        if (!method.IsStatic || method.Name.StartsWith("get_", StringComparison.Ordinal) || method.Name.StartsWith("set_", StringComparison.Ordinal))
            return false;
        var parameters = method.GetParameters();
        if (parameters.Length < 3 || parameters[2].ParameterType != typeof(string))
            return false;
        if (!Is25696Profile)
            return string.Equals(method.Name, "dcekhfpjehi", StringComparison.Ordinal);
        // 25696 RPC methods were renamed; match sync token methods returning their own request type.
        return method.ReturnType == rpcType && parameters[0].ParameterType.Name.Contains("StringArray", StringComparison.Ordinal);
    }
}
