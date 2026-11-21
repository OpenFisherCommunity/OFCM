using System.Reflection;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ReflectionPlayerStateReader
{
    public const string OwnerTypeName = "nnfmkefpbdi";
    public const string PlayerStateOwnerProperty = "dkbkbgdpfkk";
    public const string PlayerStateProperty = "dpccpdkjhjm";
    public const string EnergyProperty = "odbiihjlfop";
    public const string SatietyProperty = "odmpgbjjlnc";
    public const string ComfortProperty = "pfmkddjjegc";
    public const string LuckPenaltyProperty = "clccbkjffpd";

    private static readonly long RetryTicks = TimeSpan.FromSeconds(2).Ticks;

    private readonly object _discoveryGate = new();
    private readonly Action<Exception>? _onFailure;
    private Accessor? _accessor;
    private long _nextDiscoveryAttemptTicks;
    private int _failureLogged;

    public ReflectionPlayerStateReader(Action<Exception>? onFailure = null)
    {
        _onFailure = onFailure;
    }

    public bool IsAvailable => GetAccessor() is not null;

    public bool TryRead(out PlayerStateSnapshot? snapshot)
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

            var discovered = Accessor.Discover();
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
        private readonly PropertyInfo _ownerProperty;
        private readonly PropertyInfo _stateProperty;
        private readonly PropertyInfo _energyProperty;
        private readonly PropertyInfo _satietyProperty;
        private readonly PropertyInfo _comfortProperty;
        private readonly PropertyInfo? _luckPenaltyProperty;

        private Accessor(
            PropertyInfo ownerProperty,
            PropertyInfo stateProperty,
            PropertyInfo energyProperty,
            PropertyInfo satietyProperty,
            PropertyInfo comfortProperty,
            PropertyInfo? luckPenaltyProperty)
        {
            _ownerProperty = ownerProperty;
            _stateProperty = stateProperty;
            _energyProperty = energyProperty;
            _satietyProperty = satietyProperty;
            _comfortProperty = comfortProperty;
            _luckPenaltyProperty = luckPenaltyProperty;
        }

        public static Accessor? Discover()
        {
            try
            {
                var ownerType = ReflectionTypeFinder.Find(OwnerTypeName, "Assembly-CSharp");
                var ownerProperty = ownerType?.GetProperty(
                    PlayerStateOwnerProperty,
                    BindingFlags.Public | BindingFlags.Static);
                if (ownerType is null || ownerProperty is null)
                {
                    return null;
                }

                var playerStateOwnerType = ownerProperty.PropertyType;
                var stateProperty = playerStateOwnerType.GetProperty(
                    PlayerStateProperty,
                    BindingFlags.Public | BindingFlags.Instance);
                if (stateProperty is null)
                {
                    return null;
                }

                var stateType = stateProperty.PropertyType;
                var energy = stateType.GetProperty(EnergyProperty, BindingFlags.Public | BindingFlags.Instance);
                var satiety = stateType.GetProperty(SatietyProperty, BindingFlags.Public | BindingFlags.Instance);
                var comfort = stateType.GetProperty(ComfortProperty, BindingFlags.Public | BindingFlags.Instance);
                var luckPenalty = stateType.GetProperty(LuckPenaltyProperty, BindingFlags.Public | BindingFlags.Instance);
                if (energy is null || satiety is null || comfort is null)
                {
                    return null;
                }

                return new Accessor(ownerProperty, stateProperty, energy, satiety, comfort, luckPenalty);
            }
            catch
            {
                return null;
            }
        }

        public bool TryRead(out PlayerStateSnapshot? snapshot)
        {
            var owner = _ownerProperty.GetValue(null);
            if (owner is null)
            {
                snapshot = null;
                return false;
            }

            var state = _stateProperty.GetValue(owner);
            if (state is null)
            {
                snapshot = null;
                return false;
            }

            var energy = Convert.ToSingle(_energyProperty.GetValue(state));
            var satiety = Convert.ToSingle(_satietyProperty.GetValue(state));
            var comfort = Convert.ToSingle(_comfortProperty.GetValue(state));
            float? luck = null;
            if (_luckPenaltyProperty is not null)
            {
                var luckPenalty = Convert.ToSingle(_luckPenaltyProperty.GetValue(state));
                luck = Math.Clamp(1f - luckPenalty, 0f, 1f);
            }

            snapshot = new PlayerStateSnapshot(
                energy,
                satiety,
                comfort,
                luck,
                DateTimeOffset.UtcNow);
            return true;
        }
    }
}
