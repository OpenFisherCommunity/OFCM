using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 本地玩家位置写入。全部经 context.Interop 反射完成，mod 不需要编译期引用
// Unity/游戏程序集：
//   玩家对象 → .transform（成员探测）→ .position（反射属性写入，Vector3 反射构造）。
//
// 只能在 Unity 主线程调用（聊天命令同步段、Harmony prefix、SceneChangedEvent
// 处理器都是主线程）。settings.playerTypeName 可钉死玩家类型全名；未设置时按
// 候选类型探测。
public static class PlayerPositionWriter
{
    private static readonly string[] DefaultPlayerTypeHints = { "player", "character", "avatar" };

    public static bool TryWrite(IModContext context, double x, double y, double z, out string error)
    {
        return Write(context, x, y, z, out error);
    }

    public static bool TryWriteXZ(IModContext context, double x, double z, out string error)
    {
        return Write(context, x, null, z, out error);
    }

    public static RawGameObjectRef? FindLocalPlayer(IModContext context)
    {
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            return null;
        }
        if (context.Settings.TryGetValue("playerTypeName", out var configured) &&
            !string.IsNullOrWhiteSpace(configured))
        {
            return interop.FindObject(configured.Trim());
        }
        foreach (var typeName in EnumerateCandidatePlayerTypes(context))
        {
            var found = interop.FindObject(typeName);
            if (found is not null)
            {
                context.Logger.Info($"Local player resolved via type probe: {typeName}");
                return found;
            }
        }
        return null;
    }

    // 候选类型：RF4.Client 命名空间里名字含 player/character/avatar 的类型。
    // 混淆名不含语义时这里会落空——这正是 settings.playerTypeName 存在的原因。
    public static IEnumerable<string> EnumerateCandidatePlayerTypes(IModContext context)
    {
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            yield break;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var hint in DefaultPlayerTypeHints)
        {
            foreach (var descriptor in interop.FindTypes(hint, 60))
            {
                var fullName = descriptor.FullName;
                if (!fullName.StartsWith("RF4.Client.", StringComparison.Ordinal) ||
                    fullName.Contains("UI", StringComparison.Ordinal) ||
                    fullName.Contains("HUD", StringComparison.Ordinal) ||
                    !seen.Add(fullName))
                {
                    continue;
                }
                yield return fullName;
            }
        }
    }

    private static bool Write(IModContext context, double x, double? y, double z, out string error)
    {
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            error = "interop 不可用（游戏 API 未就绪）";
            return false;
        }
        var player = FindLocalPlayer(context);
        if (player is null)
        {
            error = "未找到本地玩家对象（用 !tp-probe 探测后在 settings.playerTypeName 钉名）";
            return false;
        }
        if (!interop.TryGetMember(player, "transform", out var transform) || transform is null)
        {
            error = "玩家对象缺少 transform 成员";
            return false;
        }
        try
        {
            var transformType = transform.GetType();
            var positionProperty = transformType.GetProperty("position") ??
                                   transformType.GetProperty("localPosition");
            if (positionProperty is null || positionProperty.GetSetMethod() is null)
            {
                error = "transform.position 不可写";
                return false;
            }
            double resolvedY = y ?? 0;
            if (y is null)
            {
                var current = positionProperty.GetGetMethod()?.Invoke(transform, null);
                resolvedY = current is null
                    ? 0
                    : Convert.ToDouble(current.GetType().GetProperty("y")?.GetValue(current));
            }
            var vectorType = positionProperty.PropertyType;
            var vector = Activator.CreateInstance(vectorType, x, resolvedY, z);
            positionProperty.SetValue(transform, vector);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"位置写入异常: {ex.Message}";
            return false;
        }
    }
}
