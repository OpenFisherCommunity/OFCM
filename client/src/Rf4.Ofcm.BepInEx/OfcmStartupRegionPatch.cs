using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Rf4.Ofcm.BepInEx;

// 双击 rf4_x64.exe（不带参数）时游戏没有 -region，区域初始化会抛异常并直接退出。
// 游戏直到 GameScene.Start 里才解析命令行，那时 BepInEx 插件已加载，
// 所以在 il2cpp 的 Environment.GetCommandLineArgs 上补齐缺少的 -region。
internal static class OfcmStartupRegionPatch
{
    internal const string RegionArgument = "-region";

    internal static string Region { get; set; } = "CN";

    [HarmonyPostfix]
    internal static void GetCommandLineArgsPostfix(ref Il2CppStringArray __result)
    {
        var region = Region;
        if (__result is null || string.IsNullOrWhiteSpace(region))
        {
            return;
        }

        var length = (int)__result.Length;
        var args = new string[length];
        for (var index = 0; index < length; index++)
        {
            args[index] = __result[index];
        }

        if (HasRegion(args))
        {
            return;
        }

        var extended = new string[length + 2];
        Array.Copy(args, extended, length);
        extended[length] = RegionArgument;
        extended[length + 1] = region;
        __result = new Il2CppStringArray(extended);
    }

    private static bool HasRegion(string[] args)
    {
        foreach (var argument in args)
        {
            if (argument is null)
            {
                continue;
            }

            if (argument.Equals(RegionArgument, StringComparison.OrdinalIgnoreCase) ||
                argument.StartsWith(RegionArgument + "=", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
