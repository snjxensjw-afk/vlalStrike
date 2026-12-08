namespace VlalStrike.Server;

/// <summary>
/// Per-player evidence window for wall-occluded shots. A single prefire or
/// short burst is common legitimate play, so trust is affected only after
/// repeated shots at the same rewound enemy within a bounded time window.
/// </summary>
public struct OccludedShotEvidence
{
    public const int RequiredShots = 4;
    public const float WindowSeconds = 12f;

    private int _targetId;
    private int _count;
    private float _startedAt;

    public bool Register(int targetId, float now)
    {
        if (targetId <= 0 || !float.IsFinite(now)) return false;

        if (_targetId != targetId || _count == 0 || now < _startedAt ||
            now - _startedAt > WindowSeconds)
        {
            _targetId = targetId;
            _count = 0;
            _startedAt = now;
        }

        _count++;
        if (_count < RequiredShots) return false;

        _count = 0;
        _startedAt = now;
        return true;
    }
}
