using System.Reflection;
using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public sealed class ReflectionPlayerProfileReader
{
    public const string OwnerTypeName = "nnfmkefpbdi";
    public const string ProfileOwnerProperty = "dkbkbgdpfkk";
    public const string PlayerGuidProperty = "nldijppcekm";
    public const string NicknameProperty = "bfgognhplgk";
    public const string AvatarProperty = "dojionhocjg";
    public const string CurrentMapProperty = "bjcafkfpjkp";

    private static readonly long RetryTicks = TimeSpan.FromSeconds(2).Ticks;

    private readonly object _discoveryGate = new();
    private readonly Action<Exception>? _onFailure;
    private Accessor? _accessor;
    private long _nextDiscoveryAttemptTicks;
    private int _failureLogged;

    public ReflectionPlayerProfileReader(Action<Exception>? onFailure = null)
    {
        _onFailure = onFailure;
    }

    public bool IsAvailable => GetAccessor() is not null;

    public bool TryRead(out PlayerProfileSnapshot? snapshot)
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
        private readonly PropertyInfo _playerGuidProperty;
        private readonly PropertyInfo _nicknameProperty;
        private readonly PropertyInfo _avatarProperty;
        private readonly PropertyInfo _currentMapProperty;

        private Accessor(
            PropertyInfo ownerProperty,
            PropertyInfo playerGuidProperty,
            PropertyInfo nicknameProperty,
            PropertyInfo avatarProperty,
            PropertyInfo currentMapProperty)
        {
            _ownerProperty = ownerProperty;
            _playerGuidProperty = playerGuidProperty;
            _nicknameProperty = nicknameProperty;
            _avatarProperty = avatarProperty;
            _currentMapProperty = currentMapProperty;
        }

        public static Accessor? Discover()
        {
            try
            {
                var ownerType = ReflectionTypeFinder.Find(OwnerTypeName, "Assembly-CSharp");
                var profileOwnerProperty = ownerType?.GetProperty(
                    ProfileOwnerProperty,
                    BindingFlags.Public | BindingFlags.Static);
                if (ownerType is null || profileOwnerProperty is null)
                {
                    return null;
                }

                var profileType = profileOwnerProperty.PropertyType;
                var playerGuid = profileType.GetProperty(
                    PlayerGuidProperty,
                    BindingFlags.Public | BindingFlags.Instance);
                var nickname = profileType.GetProperty(
                    NicknameProperty,
                    BindingFlags.Public | BindingFlags.Instance);
                var avatar = profileType.GetProperty(
                    AvatarProperty,
                    BindingFlags.Public | BindingFlags.Instance);
                var currentMap = profileType.GetProperty(
                    CurrentMapProperty,
                    BindingFlags.Public | BindingFlags.Instance);
                if (playerGuid is null || nickname is null || avatar is null || currentMap is null)
                {
                    return null;
                }

                return new Accessor(profileOwnerProperty, playerGuid, nickname, avatar, currentMap);
            }
            catch
            {
                return null;
            }
        }

        public bool TryRead(out PlayerProfileSnapshot? snapshot)
        {
            var owner = _ownerProperty.GetValue(null);
            if (owner is null)
            {
                snapshot = null;
                return false;
            }

            var guid = ReadGuid(_playerGuidProperty.GetValue(owner));
            if (guid == Guid.Empty)
            {
                snapshot = null;
                return false;
            }

            snapshot = new PlayerProfileSnapshot(
                guid.ToString(),
                _nicknameProperty.GetValue(owner) as string,
                _avatarProperty.GetValue(owner) as string,
                _currentMapProperty.GetValue(owner) as string,
                DateTimeOffset.UtcNow);
            return true;
        }

        private static Guid ReadGuid(object? value)
        {
            if (value is Guid guid)
            {
                return guid;
            }

            if (value?.GetType().FullName == "Il2CppSystem.Guid" &&
                Guid.TryParseExact(value.ToString(), "D", out var projected))
            {
                return projected;
            }

            return Guid.Empty;
        }
    }
}
