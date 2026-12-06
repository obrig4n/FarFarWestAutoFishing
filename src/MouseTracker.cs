using System.Numerics;

internal sealed class MouseTracker
{
    private const int DEAD_ZONE = 3;
    private const int PREDICT_MS = 22;
    private const int MEASUREMENT_TIMEOUT = 100;
    private const int MAX_UNCONFIRMED_JUMP = 52;
    private const int JUMP_CONFIRMATION_RADIUS = 24;
    private const int MODE_MISMATCH_LIMIT = 4;
    private const int CURSOR_TOLERANCE = 28;
    private readonly RelativeMotion _motion = new();
    private Vector2? _lastMeasurement;
    private Vector2? _pendingTarget;
    private Vector2 _center;
    private Vector2 _velocity;
    private Vector2? _lastPointerObservation;
    private Vector2? _pendingCursor;
    private long _lastMeasurementAt;
    private long _lastPointerAt;
    private bool _triedDirectRecovery;
    private int _mismatches;
    private bool _relative;

    public void Reset()
    {
        _lastMeasurement = null;
        _pendingTarget = null;
        _lastMeasurementAt = 0;
        _center = default;
        _velocity = default;
        _lastPointerObservation = null;
        _pendingCursor = null;
        _lastPointerAt = 0;
        _motion.Reset();
        _triedDirectRecovery = false;
        _mismatches = 0;
        _relative = false;
    }

    public void Track(nint window, ClientArea area, FishRing? ring, Pixel? cursor, long now)
    {
        if (ring is not FishRing measurement)
        {
            _pendingTarget = null;
            return;
        }

        if (UpdateTarget(new Vector2(measurement.Center.X, measurement.Center.Y), now) == false)
        {
            return;
        }

        Vector2 expected = _center + Limit(_velocity * PREDICT_MS, 18);
        Pixel target = area.ToDesktop(new Pixel((int)MathF.Round(expected.X), (int)MathF.Round(expected.Y)));
        Vector2 targetVector = new(target.X, target.Y);
        Pixel? system = Windows.TryGetMouse();
        Vector2? observed = null;

        if (cursor is Pixel position)
        {
            Pixel desktop = area.ToDesktop(position);
            Vector2 point = new(desktop.X, desktop.Y);
            if (AcceptCursor(point, area, now))
            {
                observed = point;
                ObservePointer(point, system, targetVector, measurement.IsRed, now);
                _triedDirectRecovery = false;
            }
        }
        else
        {
            _pendingCursor = null;
        }

        if (_relative == false)
        {
            if (system is not Pixel current || Math.Abs(target.X - current.X) > DEAD_ZONE || Math.Abs(target.Y - current.Y) > DEAD_ZONE)
            {
                Windows.PlaceMouse(window, target);
            }

            return;
        }

        if (observed is Vector2 pointer)
        {
            Pixel step = _motion.Next(pointer, targetVector, now);
            if (step != default)
            {
                Windows.Move(window, step.X, step.Y);
            }
            else if (_motion.IsUnresponsive)
            {
                _motion.Reset();
                _mismatches = 0;
                _relative = false;
                Windows.RestoreCursorPosition(window, target);
            }
        }
        else if (measurement.IsRed && _triedDirectRecovery == false && now - _lastPointerAt > MEASUREMENT_TIMEOUT)
        {
            Windows.RestoreCursorPosition(window, target);
            _motion.Reset();
            _triedDirectRecovery = true;
        }
    }

    private bool AcceptCursor(Vector2 point, ClientArea area, long now)
    {
        if (_relative && _lastPointerObservation is Vector2 previous && now - _lastPointerAt <= MEASUREMENT_TIMEOUT)
        {
            float scale = Math.Max((float)area.Width / Vision.WIDTH, (float)area.Height / Vision.HEIGHT);
            Vector2 predicted = previous + _motion.ExpectedShift;
            if (ConfirmJump(point, predicted, scale, ref _pendingCursor) == false)
            {
                return false;
            }
        }

        _pendingCursor = null;
        return true;
    }

    private bool UpdateTarget(Vector2 measurement, long now)
    {
        long elapsed = now - _lastMeasurementAt;
        if (_lastMeasurement is Vector2 previous)
        {
            Vector2 predicted = previous + _velocity * Math.Min(elapsed, MEASUREMENT_TIMEOUT);
            if (ConfirmJump(measurement, predicted, 1, ref _pendingTarget) == false)
            {
                return false;
            }

            if (elapsed > 0 && elapsed <= MEASUREMENT_TIMEOUT
                && Vector2.DistanceSquared(measurement, predicted) <= MAX_UNCONFIRMED_JUMP * MAX_UNCONFIRMED_JUMP)
            {
                Vector2 speed = Limit((measurement - previous) / elapsed, 0.65f);
                _velocity = Vector2.Lerp(_velocity, speed, 0.43f);
                _center = Vector2.Lerp(_center + _velocity * elapsed, measurement, 0.75f);
            }
            else
            {
                _center = measurement;
                _velocity = default;
            }
        }
        else
        {
            _center = measurement;
        }

        _pendingTarget = null;
        _lastMeasurement = measurement;
        _lastMeasurementAt = now;
        return true;
    }

    private void ObservePointer(Vector2 observed, Pixel? system, Vector2 target, bool isRed, long now)
    {
        if (_relative == false && system is Pixel systemCursor)
        {
            Vector2 desktop = new(systemCursor.X, systemCursor.Y);
            bool missed = isRed && Vector2.DistanceSquared(desktop, observed) > CURSOR_TOLERANCE * CURSOR_TOLERANCE
                && Vector2.DistanceSquared(desktop, target) < CURSOR_TOLERANCE * CURSOR_TOLERANCE;
            _mismatches = missed ? _mismatches + 1 : 0;
            _relative = _mismatches >= MODE_MISMATCH_LIMIT;
        }
        _lastPointerObservation = observed;
        _lastPointerAt = now;
    }

    private static bool ConfirmJump(Vector2 point, Vector2 expected, float scale, ref Vector2? pending)
    {
        float jumpLimit = MAX_UNCONFIRMED_JUMP * scale;
        float confirmationRadius = JUMP_CONFIRMATION_RADIUS * scale;
        if (Vector2.DistanceSquared(point, expected) <= jumpLimit * jumpLimit
            || (pending is Vector2 candidate && Vector2.DistanceSquared(point, candidate) <= confirmationRadius * confirmationRadius))
        {
            return true;
        }

        pending = point;
        return false;
    }

    private static Vector2 Limit(Vector2 vector, float limit)
    {
        float square = vector.LengthSquared();
        return square <= limit * limit ? vector : vector * (limit / MathF.Sqrt(square));
    }
}
