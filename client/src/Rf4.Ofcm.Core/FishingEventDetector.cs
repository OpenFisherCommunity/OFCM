using Rf4.Ofcm.Api;

namespace Rf4.Ofcm.Core;

public enum FishingSignalKind
{
    PhaseChanged,
    Bite,
    FightStarted,
    RoundEnded
}

public sealed class FishingSignal
{
    public FishingSignal(
        FishingSignalKind kind,
        FishingPhase previousPhase,
        RigStateSnapshot? rig,
        float? peakLoad = null,
        float? peakLoadRatio = null,
        TimeSpan duration = default)
    {
        Kind = kind;
        PreviousPhase = previousPhase;
        Rig = rig;
        PeakLoad = peakLoad;
        PeakLoadRatio = peakLoadRatio;
        Duration = duration;
        CapturedAt = rig?.CapturedAt ?? DateTimeOffset.UtcNow;
    }

    public FishingSignalKind Kind { get; }
    public FishingPhase PreviousPhase { get; }
    public RigStateSnapshot? Rig { get; }
    public FishingPhase Phase => Rig?.Phase ?? FishingPhase.Unknown;
    public float? PeakLoad { get; }
    public float? PeakLoadRatio { get; }
    public TimeSpan Duration { get; }
    public DateTimeOffset CapturedAt { get; }
}

/// <summary>
/// Converts read-only FishingSet observations into ordered, semantic fishing signals.
/// The detector deliberately does not guess a catch outcome; settlement authority remains server-side.
/// </summary>
public sealed class FishingEventDetector
{
    private bool _hasObservation;
    private FishingPhase _phase = FishingPhase.Unknown;
    private bool _fightStarted;
    private DateTimeOffset? _fightStartedAt;
    private float? _peakLoad;
    private float? _peakLoadRatio;

    public FishingPhase Phase => _phase;

    public IReadOnlyList<FishingSignal> Observe(RigStateSnapshot? rig)
    {
        var signals = new List<FishingSignal>();
        var previous = _phase;

        if (rig is null)
        {
            if (_hasObservation && previous != FishingPhase.Unknown)
            {
                signals.Add(new FishingSignal(
                    FishingSignalKind.PhaseChanged,
                    previous,
                    null));
                AddRoundEnded(signals, previous, null);
            }

            _hasObservation = true;
            _phase = FishingPhase.Unknown;
            ResetFight();
            return signals;
        }

        _phase = rig.Phase;
        var phaseChanged = !_hasObservation || previous != _phase;
        if (phaseChanged)
        {
            signals.Add(new FishingSignal(
                FishingSignalKind.PhaseChanged,
                previous,
                rig));
        }

        if (_phase == FishingPhase.Fighting)
        {
            if (previous != FishingPhase.Fighting)
            {
                _fightStartedAt = rig.CapturedAt;
                _fightStarted = false;
                _peakLoad = null;
                _peakLoadRatio = null;
                signals.Add(new FishingSignal(FishingSignalKind.Bite, previous, rig));
            }
            else if (!_hasObservation)
            {
                signals.Add(new FishingSignal(FishingSignalKind.Bite, previous, rig));
            }

            UpdatePeak(rig);
            if (!_fightStarted && HasLoad(rig))
            {
                _fightStarted = true;
                signals.Add(new FishingSignal(FishingSignalKind.FightStarted, previous, rig));
            }
        }
        else if (_hasObservation && previous == FishingPhase.Fighting)
        {
            AddRoundEnded(signals, previous, rig);
            ResetFight();
        }

        _hasObservation = true;
        return signals;
    }

    private void AddRoundEnded(
        ICollection<FishingSignal> signals,
        FishingPhase previous,
        RigStateSnapshot? rig)
    {
        var endedAt = rig?.CapturedAt ?? DateTimeOffset.UtcNow;
        var duration = _fightStartedAt.HasValue && endedAt >= _fightStartedAt.Value
            ? endedAt - _fightStartedAt.Value
            : TimeSpan.Zero;
        signals.Add(new FishingSignal(
            FishingSignalKind.RoundEnded,
            previous,
            rig,
            _peakLoad,
            _peakLoadRatio,
            duration));
    }

    private void UpdatePeak(RigStateSnapshot rig)
    {
        if (rig.CurrentLoad.HasValue &&
            (!_peakLoad.HasValue || rig.CurrentLoad.Value > _peakLoad.Value))
        {
            _peakLoad = rig.CurrentLoad;
        }

        var ratio = GetLoadRatio(rig);
        if (ratio.HasValue && (!_peakLoadRatio.HasValue || ratio.Value > _peakLoadRatio.Value))
        {
            _peakLoadRatio = ratio;
        }
    }

    private static bool HasLoad(RigStateSnapshot rig)
    {
        var ratio = GetLoadRatio(rig);
        return (rig.CurrentLoad.HasValue && rig.CurrentLoad.Value > 0.000001f) ||
               (ratio.HasValue && ratio.Value > 0.000001f);
    }

    private static float? GetLoadRatio(RigStateSnapshot rig)
    {
        if (rig.LoadRatio.HasValue)
        {
            return Math.Clamp(rig.LoadRatio.Value, 0f, 1f);
        }

        if (rig.CurrentLoad.HasValue && rig.Capacity.HasValue && rig.Capacity.Value > 0f)
        {
            return Math.Clamp(rig.CurrentLoad.Value / rig.Capacity.Value, 0f, 1f);
        }

        return null;
    }

    private void ResetFight()
    {
        _fightStarted = false;
        _fightStartedAt = null;
        _peakLoad = null;
        _peakLoadRatio = null;
    }
}
