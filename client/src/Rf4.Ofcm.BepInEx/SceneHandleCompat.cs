using System.Linq.Expressions;
using System.Reflection;
using UnityEngine.SceneManagement;

namespace Rf4.Ofcm.BepInEx;

/// <summary>
/// Reads Scene.handle as an int across Unity 2022 (int handle) and Unity 6 (SceneHandle.m_Value.m_Data)
/// without referencing version-specific handle structs at compile time.
/// </summary>
internal static class SceneHandleCompat
{
    private static readonly Func<Scene, int> Getter = BuildGetter();

    internal static int Get(Scene scene) => Getter(scene);

    private static Func<Scene, int> BuildGetter()
    {
        var property = typeof(Scene).GetProperty("handle", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(typeof(Scene).FullName, "handle");
        var sceneParam = Expression.Parameter(typeof(Scene), "scene");
        var handleExpr = Expression.Property(sceneParam, property);
        if (property.PropertyType == typeof(int))
            return Expression.Lambda<Func<Scene, int>>(handleExpr, sceneParam).Compile();

        var entityField = property.PropertyType.GetField("m_Value", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(property.PropertyType.FullName, "m_Value");
        var dataField = entityField.FieldType.GetField("m_Data", BindingFlags.Public | BindingFlags.Instance)
            ?? throw new MissingMemberException(entityField.FieldType.FullName, "m_Data");
        return Expression.Lambda<Func<Scene, int>>(
            Expression.Field(Expression.Field(handleExpr, entityField), dataField), sceneParam).Compile();
    }
}
