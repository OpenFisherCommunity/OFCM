using HarmonyLib;
using System.Reflection;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.MapTeleportSample;

// 角色传送：调用玩家实体 Fisher 的放置 API oaihfdcbafc(Vector3, Vector3)。
// 反编译实现（RF4.Client.FishingScene/Fisher.cs）：把 fisher 根 transform 的
// 父节点移到目标世界坐标并复位本地坐标，随后 bbbipabfdcl 同步钓组状态并重置
// 动画——与游戏切图后放置玩家的行为完全一致，不会被逐帧驱动覆盖。
//
// 全部经 context.Interop 反射完成，mod 不需要编译期引用 Unity/游戏程序集。
// 只能在 Unity 主线程调用（聊天命令同步段、Harmony postfix）。
// interop 生成的基础值类型（Vector2/Vector3/Quaternion）把 x/y/z 等成员暴露
// 为公开字段而非属性——读取必须先查字段再查属性，否则恒得 0。
internal static class Il2CppMemberReader
{
    public static double ReadNumber(object source, string memberName)
    {
        var type = source.GetType();
        var field = type.GetField(memberName);
        if (field is not null)
        {
            return Convert.ToDouble(field.GetValue(source));
        }
        var property = type.GetProperty(memberName);
        return property is not null ? Convert.ToDouble(property.GetValue(source)) : 0;
    }
}

public static class PlayerPositionWriter
{
    private const string FisherType = "RF4.Client.FishingScene.Fisher";

    public static bool TryWrite(IModContext context, double x, double y, double z, out string error)
    {
        return Write(context, x, y, z, out error);
    }

    public static bool TryWriteXZ(IModContext context, double x, double z, out string error)
    {
        return Write(context, x, null, z, out error);
    }

    // 读取 Fisher 当前世界坐标（书签保存用）。失败返回 null。
    public static (double X, double Y, double Z)? ReadCurrentPosition(IModContext context, out string error)
    {
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            error = "interop 不可用（游戏 API 未就绪）";
            return null;
        }
        var fisher = interop.FindObject(FisherType) ??
                     interop.FindObjects(FisherType).FirstOrDefault();
        if (fisher is null)
        {
            error = "未找到 Fisher 玩家实体（需在钓鱼场景中）";
            return null;
        }
        try
        {
            // hakkalidinh = Fisher 的位置属性（get/set cicmhgacljm.position），
            // 是游戏自己的"当前鱼者世界坐标"；Fisher 根容器 transform 恒为原点。
            if (interop.TryGetMember(fisher, "hakkalidinh", out var position) && position is not null)
            {
                error = string.Empty;
                return (
                    Il2CppMemberReader.ReadNumber(position, "x"),
                    Il2CppMemberReader.ReadNumber(position, "y"),
                    Il2CppMemberReader.ReadNumber(position, "z"));
            }
            error = "Fisher.hakkalidinh 读取失败";
            return null;
        }
        catch (Exception ex)
        {
            error = $"读取位置异常: {ex.Message}";
            return null;
        }
    }

    // 目标点地形高度：Terrain.activeTerrain.SampleHeight(worldPos) + 地形原点 Y。
    // 地图上大部分区域是水面——水面下方的"地面"是湖底，传进去会触发游戏的
    // 落水/出界强制回收。调用方应把 groundY 与当前角色高度比较，过低的拒绝。
    public static bool TrySampleGroundHeight(
        IModContext context, double x, double z, out double groundY, out string error)
    {
        groundY = double.NaN;
        try
        {
            var terrainType = AccessTools.TypeByName("UnityEngine.Terrain");
            var active = terrainType?.GetProperty("activeTerrain")?.GetValue(null);
            if (active is null)
            {
                error = "场景没有 UnityEngine.Terrain";
                return false;
            }
            var vector3Type = AccessTools.TypeByName("UnityEngine.Vector3");
            var worldPos = NewVector(vector3Type, (float)x, 0f, (float)z);
            var localHeight = active.GetType().InvokeMember(
                "SampleHeight",
                BindingFlags.InvokeMethod | BindingFlags.Instance | BindingFlags.Public,
                binder: null, target: active,
                args: new[] { worldPos });
            var terrainPosition = active.GetType().GetProperty("position")?.GetValue(active);
            var terrainBaseY = terrainPosition is null ? 0 : Il2CppMemberReader.ReadNumber(terrainPosition, "y");
            groundY = terrainBaseY + Convert.ToDouble(localHeight);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"地形采样失败: {ex.Message}";
            return false;
        }
    }

    private static object NewVector(Type vectorType, float x, float y, float z)
    {
        var ctor = vectorType.GetConstructor(new[] { typeof(float), typeof(float), typeof(float) });
        if (ctor is not null)
        {
            return ctor.Invoke(new object[] { x, y, z });
        }
        var vector = Activator.CreateInstance(vectorType) ?? throw new InvalidOperationException($"无法创建 {vectorType.Name}");
        foreach (var (name, value) in new[] { ("x", x), ("y", y), ("z", z) })
        {
            vectorType.GetField(name)?.SetValue(vector, value);
        }
        return vector;
    }

    private static bool Write(IModContext context, double x, double? y, double z, out string error)
    {
        var interop = context.Interop;
        if (!interop.IsAvailable)
        {
            error = "interop 不可用（游戏 API 未就绪）";
            return false;
        }
        var fisher = interop.FindObject(FisherType) ??
                     interop.FindObjects(FisherType).FirstOrDefault();
        if (fisher is null)
        {
            error = "未找到 Fisher 玩家实体（需在钓鱼场景中）";
            return false;
        }

        // y 缺省时取 Fisher transform 当前高度；朝向保持当前 yaw。
        double resolvedY = y ?? 0;
        double yaw = 0;
        try
        {
            if (interop.TryGetMember(fisher, "transform", out var transform) && transform is not null)
            {
                var transformType = transform.GetType();
                var position = transformType.GetProperty("position")?.GetValue(transform);
                if (y is null && position is not null)
                {
                    resolvedY = Il2CppMemberReader.ReadNumber(position, "y");
                }
                var rotation = transformType.GetProperty("rotation")?.GetValue(transform);
                var eulers = rotation?.GetType().GetProperty("eulerAngles")?.GetValue(rotation);
                yaw = eulers is null ? 0 : Il2CppMemberReader.ReadNumber(eulers, "y");
            }
        }
        catch
        {
            if (y is null)
            {
                resolvedY = 0;
            }
        }

        var vectorType = HarmonyLib.AccessTools.TypeByName("UnityEngine.Vector3");
        if (vectorType is null)
        {
            error = "未找到 UnityEngine.Vector3";
            return false;
        }
        var position2 = NewVector3(vectorType, x, resolvedY, z);
        var euler2 = NewVector3(vectorType, 0, yaw, 0);

        try
        {
            interop.Invoke(fisher, "oaihfdcbafc", position2, euler2);
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Fisher.oaihfdcbafc 调用失败: {ex.Message}";
            context.Logger.Warn($"{error}\n{ex}");
            return false;
        }
    }

    private static object NewVector3(Type vectorType, double x, double y, double z)
    {
        // interop 生成的 Vector3 构造函数参数是 float，且默认绑定器不做
        // double→float 收窄——显式取 (float, float, float) 构造；取不到时
        // 退化为默认实例 + 逐字段写入。
        var ctor = vectorType.GetConstructor(new[] { typeof(float), typeof(float), typeof(float) });
        if (ctor is not null)
        {
            return ctor.Invoke(new object[] { (float)x, (float)y, (float)z });
        }
        var vector = Activator.CreateInstance(vectorType) ?? throw new InvalidOperationException($"无法创建 {vectorType.Name}");
        foreach (var (name, value) in new[]
                 {
                     ("x", (float)x), ("y", (float)y), ("z", (float)z)
                 })
        {
            var field = vectorType.GetField(name) ??
                        throw new InvalidOperationException($"Vector3.{name} 字段不可写");
            field.SetValue(vector, value);
        }
        return vector;
    }
}
