using System.Numerics;

internal sealed class RelativeMotion
{
    private const int PROBE = 7;
    private const int MAX_STEP = 38;
    private const int DEAD_ZONE = 4;
    private const int MIN_RESPONSE_TIME = 18;
    private const int RESPONSE_TIMEOUT = 85;
    private const int MAX_UNANSWERED = 3;
    private const float MIN_GAIN = 0.14f;
    private const float MAX_GAIN = 8f;
    private float _horizontalGain;
    private float _verticalGain;
    private Pixel _pending;
    private Vector2 _origin;
    private long _sentAt;
    private int _unanswered;

    public Vector2 ExpectedShift => new(_pending.X * _horizontalGain, _pending.Y * _verticalGain);
    public bool IsUnresponsive => _unanswered >= MAX_UNANSWERED;

    public void Reset()
    {
        _horizontalGain = 0;
        _verticalGain = 0;
        _pending = default;
        _origin = default;
        _sentAt = 0;
        _unanswered = 0;
    }

    public Pixel Next(Vector2 observed, Vector2 target, long now)
    {
        if (_pending != default && HasSettled(observed, now) == false)
        {
            return default;
        }

        if (IsUnresponsive)
        {
            return default;
        }

        Vector2 error = target - observed;
        if (error.LengthSquared() <= DEAD_ZONE * DEAD_ZONE)
        {
            return default;
        }

        Pixel step;
        if (_horizontalGain == 0 && Math.Abs(error.X) > DEAD_ZONE
            && (_verticalGain != 0 || Math.Abs(error.X) >= Math.Abs(error.Y)))
        {
            step = new Pixel(Math.Sign(error.X) * PROBE, 0);
        }
        else if (_verticalGain == 0 && Math.Abs(error.Y) > DEAD_ZONE)
        {
            step = new Pixel(0, Math.Sign(error.Y) * PROBE);
        }
        else if (_horizontalGain == 0 && Math.Abs(error.X) > DEAD_ZONE)
        {
            step = new Pixel(Math.Sign(error.X) * PROBE, 0);
        }
        else
        {
            step = new Pixel(GetStep(error.X, _horizontalGain), GetStep(error.Y, _verticalGain));
        }

        _origin = observed;
        _pending = step;
        _sentAt = now;
        return step;
    }

    private bool HasSettled(Vector2 observed, long now)
    {
        long elapsed = now - _sentAt;
        if (elapsed < MIN_RESPONSE_TIME)
        {
            return false;
        }

        Vector2 displacement = observed - _origin;
        bool horizontal = TryMeasure(displacement.X, _pending.X, ref _horizontalGain);
        bool vertical = TryMeasure(displacement.Y, _pending.Y, ref _verticalGain);

        if (horizontal == false && vertical == false)
        {
            if (elapsed < RESPONSE_TIMEOUT)
            {
                return false;
            }

            _unanswered++;
        }
        else
        {
            _unanswered = 0;
        }

        _pending = default;
        return true;
    }

    private static bool TryMeasure(float displacement, int command, ref float gain)
    {
        if (command == 0 || Math.Abs(displacement) < 2)
        {
            return false;
        }

        float measured = displacement / command;
        if (Math.Abs(measured) < MIN_GAIN || Math.Abs(measured) > MAX_GAIN)
        {
            return false;
        }

        if (gain == 0 || Math.Sign(measured) != Math.Sign(gain))
        {
            gain = measured;
        }
        else
        {
            gain = float.Lerp(gain, measured, 0.38f);
        }

        return true;
    }

    private static int GetStep(float error, float gain)
    {
        if (gain == 0 || Math.Abs(error) <= DEAD_ZONE)
        {
            return 0;
        }

        return Math.Clamp((int)MathF.Round(error * 0.70f / gain), -MAX_STEP, MAX_STEP);
    }
}
