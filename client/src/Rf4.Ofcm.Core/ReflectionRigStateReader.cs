using System.Collections.Concurrent;
using System.Reflection;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ReflectionRigStateReader
{
    public const string IndicatorTypeName = "RUILoadIndicator";
    public const string StateMemberName = "state";
    public const string PhaseFieldName = "opmmalbglpl";
    public const string CurrentLoadProperty = "fackmclpcoh";
    public const string CapacityProperty = "ongpajdanel";
    public const string LoadRatioProperty = "mfejlichkdj";
    public const string IsActiveProperty = "kcfbnmeplil";

    private const float MaxSaneLoad = 1_000_000f;
    private static readonly long RetryTicks = TimeSpan.FromSeconds(2).Ticks;

    private readonly object _discoveryGate = new();
    private readonly Action<Exception>? _onFailure;
    private readonly Func<object, string?>? _typeNameResolver;
    private Accessor? _accessor;
    private long _nextDiscoveryAttemptTicks;
    private int _failureLogged;

    public ReflectionRigStateReader(
        Action<Exception>? onFailure = null,
        Func<object, string?>? typeNameResolver = null)
    {
        _onFailure = onFailure;
        _typeNameResolver = typeNameResolver;
    }

    public bool IsAvailable => GetAccessor() is not null;

    public bool SupportsFishingPhase => GetAccessor() is not null;

    public bool TryRead(out RigStateSnapshot? snapshot)
    {
        var accessor = GetAccessor();
        if (accessor is null)
        {
            snapshot = null;
            return false;
        }

        try
        {
            return accessor.TryRead(out snapshot);
        }
        catch (Exception exception)
        {
            if (Interlocked.Exchange(ref _failureLogged, 1) == 0)
            {
                _onFailure?.Invoke(exception);
            }

            snapshot = null;
            return false;
        }
    }

    private Accessor? GetAccessor()
    {
        var existing = Volatile.Read(ref _accessor);
        if (existing is not null)
        {
            return existing;
        }

        lock (_discoveryGate)
        {
            existing = _accessor;
            if (existing is not null)
            {
                return existing;
            }

            var now = DateTime.UtcNow.Ticks;
            if (now < _nextDiscoveryAttemptTicks)
            {
                return null;
            }

            var discovered = Accessor.Discover(_typeNameResolver);
            if (discovered is null)
            {
                _nextDiscoveryAttemptTicks = now + RetryTicks;
                return null;
            }

            Volatile.Write(ref _accessor, discovered);
            return discovered;
        }
    }

    private sealed class Accessor
    {
        private readonly Type _indicatorType;
        private readonly PropertyInfo? _stateProperty;
        private readonly FieldInfo? _stateField;
        private readonly MethodInfo _findObjectOfType;
        private readonly Type _typeParameterType;
        private readonly MethodInfo? _typeFactory;
        private readonly Func<object, string?>? _typeNameResolver;
        private readonly ConcurrentDictionary<Type, RuntimeAccessor> _runtimeAccessors = new();

        private Accessor(
            Type indicatorType,
            PropertyInfo? stateProperty,
            FieldInfo? stateField,
            MethodInfo findObjectOfType,
            Type typeParameterType,
            MethodInfo? typeFactory,
            Func<object, string?>? typeNameResolver)
        {
            _indicatorType = indicatorType;
            _stateProperty = stateProperty;
            _stateField = stateField;
            _findObjectOfType = findObjectOfType;
            _typeParameterType = typeParameterType;
            _typeFactory = typeFactory;
            _typeNameResolver = typeNameResolver;
        }

        public static Accessor? Discover(Func<object, string?>? typeNameResolver = null)
        {
            try
            {
                var indicatorType = ReflectionTypeFinder.Find(
                    "RF4.Client.UI.HUD." + IndicatorTypeName,
                    "Assembly-CSharp") ??
                    ReflectionTypeFinder.Find(IndicatorTypeName, "Assembly-CSharp");
                var stateProperty = indicatorType?.GetProperty(
                    StateMemberName,
                    BindingFlags.Public | BindingFlags.Instance);
                var stateField = indicatorType?.GetField(
                    StateMemberName,
                    BindingFlags.Public | BindingFlags.Instance);
                var unityObjectType = ReflectionTypeFinder.Find(
                    "UnityEngine.Object",
                    "UnityEngine.CoreModule");
                var findObjectOfType = unityObjectType?
                    .GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                    {
                        var parameters = method.GetParameters();
                        return string.Equals(method.Name, "FindObjectOfType", StringComparison.Ordinal) &&
                               parameters.Length == 1 &&
                               method.ReturnType == unityObjectType;
                    });

                if (indicatorType is null ||
                    (stateProperty is null && stateField is null) ||
                    findObjectOfType is null)
                {
                    return null;
                }

                var typeParameterType = findObjectOfType.GetParameters()[0].ParameterType;
                MethodInfo? typeFactory = null;
                if (typeParameterType != typeof(Type))
                {
                    typeFactory = typeParameterType.GetMethod(
                        "GetTypeFromHandle",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static |
                        BindingFlags.FlattenHierarchy,
                        binder: null,
                        types: new[] { typeof(RuntimeTypeHandle) },
                        modifiers: null);

                    if (typeFactory is null)
                    {
                        return null;
                    }
                }

                return new Accessor(
                    indicatorType,
                    stateProperty,
                    stateField,
                    findObjectOfType,
                    typeParameterType,
                    typeFactory,
                    typeNameResolver);
            }
            catch
            {
                return null;
            }
        }

        public bool TryRead(out RigStateSnapshot? snapshot)
        {
            var typeArgument = CreateTypeArgument();
            var indicator = _findObjectOfType.Invoke(null, new[] { typeArgument });
            if (indicator is null)
            {
                snapshot = null;
                return false;
            }

            var state = _stateProperty is not null
                ? _stateProperty.GetValue(indicator)
                : _stateField!.GetValue(indicator);
            if (state is null)
            {
                snapshot = null;
                return false;
            }

            var runtimeAccessor = _runtimeAccessors.GetOrAdd(
                state.GetType(),
                RuntimeAccessor.Discover);
            snapshot = runtimeAccessor.Read(state, _typeNameResolver);
            return true;
        }

        private object CreateTypeArgument()
        {
            if (_typeParameterType == typeof(Type))
            {
                return _indicatorType;
            }

            return _typeFactory!.Invoke(null, new object[] { _indicatorType.TypeHandle })!;
        }
    }

    private sealed class RuntimeAccessor
    {
        private readonly FieldInfo? _phaseField;
        private readonly PropertyInfo? _currentLoadProperty;
        private readonly PropertyInfo? _capacityProperty;
        private readonly PropertyInfo? _loadRatioProperty;
        private readonly PropertyInfo? _isActiveProperty;

        private RuntimeAccessor(
            FieldInfo? phaseField,
            PropertyInfo? currentLoadProperty,
            PropertyInfo? capacityProperty,
            PropertyInfo? loadRatioProperty,
            PropertyInfo? isActiveProperty)
        {
            _phaseField = phaseField;
            _currentLoadProperty = currentLoadProperty;
            _capacityProperty = capacityProperty;
            _loadRatioProperty = loadRatioProperty;
            _isActiveProperty = isActiveProperty;
        }

        public static RuntimeAccessor Discover(Type type) =>
            new(
                FindField(type, PhaseFieldName),
                FindProperty(type, CurrentLoadProperty),
                FindProperty(type, CapacityProperty),
                FindProperty(type, LoadRatioProperty),
                FindProperty(type, IsActiveProperty));

        public RigStateSnapshot Read(object state, Func<object, string?>? typeNameResolver)
        {
            var phase = ReadPhase(state);
            var currentLoad = ReadFloat(_currentLoadProperty, state, allowZero: true);
            var capacity = ReadFloat(_capacityProperty, state, allowZero: false);
            var loadRatio = ReadRatio(_loadRatioProperty, state, currentLoad, capacity);
            var isActive = ReadBool(_isActiveProperty, state) ??
                           (phase is FishingPhase.Waiting or FishingPhase.Fighting);

            var typeName = typeNameResolver?.Invoke(state);
            return new RigStateSnapshot(
                string.IsNullOrWhiteSpace(typeName) ? state.GetType().Name : typeName,
                currentLoad,
                capacity,
                componentIds: null,
                capturedAt: DateTimeOffset.UtcNow,
                loadRatio,
                phase,
                isActive);
        }

        private FishingPhase ReadPhase(object state)
        {
            if (_phaseField is null)
            {
                return FishingPhase.Unknown;
            }

            try
            {
                var raw = _phaseField.GetValue(state);
                if (raw is null)
                {
                    return FishingPhase.Unknown;
                }

                return Convert.ToInt32(raw) switch
                {
                    0 => FishingPhase.Idle,
                    1 => FishingPhase.Prepared,
                    2 => FishingPhase.Waiting,
                    3 => FishingPhase.Fighting,
                    _ => FishingPhase.Unknown
                };
            }
            catch
            {
                return FishingPhase.Unknown;
            }
        }

        private static float? ReadFloat(PropertyInfo? property, object state, bool allowZero)
        {
            if (property is null)
            {
                return null;
            }

            try
            {
                var raw = property.GetValue(state);
                if (raw is null)
                {
                    return null;
                }

                var value = Convert.ToSingle(raw);
                if (!float.IsFinite(value) || Math.Abs(value) > MaxSaneLoad)
                {
                    return null;
                }

                if (value < 0f || (!allowZero && value <= 0f))
                {
                    return null;
                }

                return value;
            }
            catch
            {
                return null;
            }
        }

        private static float? ReadRatio(
            PropertyInfo? property,
            object state,
            float? currentLoad,
            float? capacity)
        {
            var value = ReadFloat(property, state, allowZero: true);
            if (value.HasValue)
            {
                return Math.Clamp(value.Value, 0f, 1f);
            }

            if (currentLoad.HasValue && capacity.HasValue && capacity.Value > 0f)
            {
                return Math.Clamp(currentLoad.Value / capacity.Value, 0f, 1f);
            }

            return null;
        }

        private static bool? ReadBool(PropertyInfo? property, object state)
        {
            if (property is null)
            {
                return null;
            }

            try
            {
                var raw = property.GetValue(state);
                return raw is bool value ? value : null;
            }
            catch
            {
                return null;
            }
        }

        private static FieldInfo? FindField(Type type, string name)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                var field = current.GetField(
                    name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                    BindingFlags.DeclaredOnly);
                if (field is not null)
                {
                    return field;
                }
            }

            return null;
        }

        private static PropertyInfo? FindProperty(Type type, string name)
        {
            for (var current = type; current is not null; current = current.BaseType)
            {
                var property = current.GetProperty(
                    name,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                    BindingFlags.DeclaredOnly);
                if (property is not null)
                {
                    return property;
                }
            }

            return null;
        }
    }
}
