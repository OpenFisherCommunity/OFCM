using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using Rf4.Ofcm.Api;
using Rf4.Ofcm.Core;

namespace Rf4.Ofcm.BepInEx;

internal sealed class BepInExChatCommandBridge : IDisposable
{
    private const string ChatWidgetTypeName = "RF4.Client.UI.HUD.RUIChatWidget";
    private static BepInExChatCommandBridge? _active;

    private readonly OfcmHost _host;
    private readonly ManualLogSource _log;
    private readonly Harmony _harmony = new("community.ofcm.chat");
    private bool _installed;

    public BepInExChatCommandBridge(OfcmHost host, ManualLogSource log)
    {
        _host = host;
        _log = log;
    }

    public bool Install()
    {
        try
        {
            var type = FindType(ChatWidgetTypeName);
            var method = type?.GetMethod(
                "SubmitMessage",
                BindingFlags.Public | BindingFlags.Instance,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (method is null)
            {
                _log.LogWarning($"Chat command bridge could not find {ChatWidgetTypeName}.SubmitMessage().");
                return false;
            }

            _active = this;
            var prefix = typeof(BepInExChatCommandBridge).GetMethod(
                nameof(PrefixSubmitMessage),
                BindingFlags.NonPublic | BindingFlags.Static);
            if (prefix is null)
            {
                return false;
            }

            _harmony.Patch(method, prefix: new HarmonyMethod(prefix));
            _installed = true;
            _log.LogInfo("Chat command bridge installed. Use !ofcm or /ofcm for OFCM commands.");
            return true;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Chat command bridge installation failed: {exception}");
            return false;
        }
    }

    public void Dispose()
    {
        if (_installed)
        {
            _harmony.UnpatchSelf();
            _installed = false;
        }

        if (ReferenceEquals(_active, this))
        {
            _active = null;
        }
    }

    private static bool PrefixSubmitMessage(object __instance)
    {
        return _active?.HandleSubmit(__instance) ?? true;
    }

    private bool HandleSubmit(object widget)
    {
        try
        {
            var input = GetMember(widget, "m_input");
            if (input is null)
            {
                return true;
            }

            var text = GetInputText(input);
            if (string.IsNullOrWhiteSpace(text) || text.Trim()[0] is not ('/' or '!'))
            {
                return true;
            }

            if (!_host.TryExecuteChatCommand(text, out var context, out var result) ||
                context is null || result is null)
            {
                return true;
            }

            ClearInput(input);
            if (!string.IsNullOrWhiteSpace(result.Response))
            {
                TryShowLocalMessage(_log, result.Response!);
            }

            _log.LogInfo(
                $"Chat command '{context.CommandName}' handled by " +
                $"{result.GetType().Name} suppress={result.SuppressMessage}.");
            return result.SuppressMessage;
        }
        catch (Exception exception)
        {
            _log.LogWarning($"Chat command handling failed: {exception}");
            return true;
        }
    }

    private static string? GetInputText(object input)
    {
        foreach (var name in new[] { "mValue", "value", "mText", "text" })
        {
            var value = GetMember(input, name);
            if (value is string text)
            {
                return text;
            }
        }

        return null;
    }

    private static void ClearInput(object input)
    {
        var set = input.GetType().GetMethod(
            "Set",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
            binder: null,
            types: new[] { typeof(string) },
            modifiers: null);
        if (set is not null)
        {
            set.Invoke(input, new object[] { string.Empty });
            return;
        }

        foreach (var name in new[] { "mValue", "value", "mText", "text" })
        {
            var field = input.GetType().GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field is not null && field.FieldType == typeof(string) && !field.IsInitOnly)
            {
                field.SetValue(input, string.Empty);
                return;
            }
        }
    }

    internal static void TryShowLocalMessage(ManualLogSource log, string message)
    {
        try
        {
            var messageType = FindType(OfcmGameSymbols.Map("clllmakjgcg"));
            var levelType = FindType(OfcmGameSymbols.Map("khlnaplhjbe"));
            var timeType = FindType(OfcmGameSymbols.Map("donpgkimldc"));
            if (messageType is null || levelType is null || timeType is null)
            {
                log.LogInfo(message);
                return;
            }

            var method = messageType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(candidate =>
                {
                    var parameters = candidate.GetParameters();
                    return candidate.Name == OfcmGameSymbols.Map("abnpfjldhld") &&
                           parameters.Length == 3 &&
                           parameters[0].ParameterType == levelType &&
                           parameters[1].ParameterType == typeof(string) &&
                           parameters[2].ParameterType == timeType;
                });
            if (method is null)
            {
                log.LogInfo(message);
                return;
            }

            var level = Enum.Parse(levelType, OfcmGameSymbols.Map("nnfagicdine"));
            var time = Enum.Parse(timeType, OfcmGameSymbols.Map("npjbloigmen"));
            method.Invoke(null, new[] { level, message, time });
        }
        catch (Exception exception)
        {
            log.LogInfo(message);
            log.LogDebug($"Local OFCM message fallback: {exception.Message}");
        }
    }

    private static object? GetMember(object instance, string name)
    {
        var type = instance.GetType();
        var property = type.GetProperty(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property is not null && property.GetIndexParameters().Length == 0)
        {
            return property.GetValue(instance);
        }

        var field = type.GetField(
            name,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return field?.GetValue(instance);
    }

    private static Type? FindType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                var type = assembly.GetType(fullName, throwOnError: false, ignoreCase: false);
                if (type is not null)
                {
                    return type;
                }
            }
            catch
            {
                // Ignore dynamic or partially loaded assemblies.
            }
        }

        return null;
    }
}
