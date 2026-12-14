using System.Reflection;

namespace Rf4.Ofcm.BepInEx;

internal sealed class ItemTemplateCopier
{
    // Different managed wrappers may point at the same native config or array.
    internal readonly record struct View(nint Pointer, object Value, int? ArrayLength = null);

    private readonly Func<object, View> _read;
    private readonly Dictionary<nint, object> _copies = new();

    private ItemTemplateCopier(Func<object, View> read) => _read = read;

    internal static int Copy(object source, object target, Func<object, View> read)
    {
        var template = read(source);
        if (template.Value.GetType() != target.GetType())
        {
            throw new InvalidCastException($"Expected {target.GetType()}, got {template.Value.GetType()}.");
        }

        var copier = new ItemTemplateCopier(read);
        copier._copies.Add(template.Pointer, target);
        return copier.CopyMembers(template.Value, target);
    }

    private int CopyMembers(object source, object target)
    {
        var copied = 0;
        var type = source.GetType();
        // Stop at the interop base class: its members describe the wrapper, not the item.
        for (var current = type; current?.Assembly == type.Assembly; current = current.BaseType)
        {
            foreach (var property in current.GetProperties(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
                {
                    continue;
                }

                try
                {
                    property.SetValue(target, CopyValue(property.GetValue(source)));
                    copied++;
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException(
                        $"Could not copy {current.Name}.{property.Name}: {exception.Message}", exception);
                }
            }
        }

        return copied;
    }

    private object? CopyValue(object? value)
    {
        if (value is null or string || value.GetType().IsValueType)
        {
            return value;
        }

        var view = _read(value);
        if (_copies.TryGetValue(view.Pointer, out var existing))
        {
            return existing;
        }

        var type = view.Value.GetType();
        if (view.ArrayLength is int length)
        {
            // IL2CPP arrays have a long length constructor and an int indexer.
            var array = Activator.CreateInstance(type, (long)length) ??
                        throw new InvalidOperationException($"Cannot allocate {type}.");
            var indexer = type.GetProperty("Item", new[] { typeof(int) }) ??
                          throw new MissingMemberException(type.FullName, "Item");
            _copies.Add(view.Pointer, array);
            for (var i = 0; i < length; i++)
            {
                var index = new object[] { i };
                indexer.SetValue(array, CopyValue(indexer.GetValue(view.Value, index)), index);
            }

            return array;
        }

        var copy = Activator.CreateInstance(type, nonPublic: true) ??
                   throw new InvalidOperationException($"Cannot create {type}.");
        _copies.Add(view.Pointer, copy);
        CopyMembers(view.Value, copy);
        return copy;
    }
}
