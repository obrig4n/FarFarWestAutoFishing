internal enum GameFocusStatus
{
    Active,
    Waiting,
    Lost
}

internal sealed class GameFocus
{
    private const long TRANSITION_LIMIT = 700;
    private readonly uint _gameProcessId;
    private long? _lostAt;

    public GameFocus(uint gameProcessId)
    {
        _gameProcessId = gameProcessId;
    }

    public GameFocusStatus Observe(uint foregroundProcessId, bool hasGameWindow, long now)
    {
        if (foregroundProcessId == _gameProcessId && hasGameWindow)
        {
            _lostAt = null;
            return GameFocusStatus.Active;
        }

        _lostAt ??= now;
        return now - _lostAt.Value < TRANSITION_LIMIT ? GameFocusStatus.Waiting : GameFocusStatus.Lost;
    }
}
