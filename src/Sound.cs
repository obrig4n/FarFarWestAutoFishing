using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

internal sealed class BiteDetector
{
    public const int SAMPLE_RATE = 48000;
    private const int WINDOW = 960;
    private const int STRIDE = 480;
    private const int FFT_SIZE = 1024;
    private const int FFT_BITS = 10;
    private const int HISTORY = 6;
    private const int MATCH_TEMPLATES = 5;
    private const double MINIMUM_LEVEL = 0.003;
    private const double FEATURE_SCALE = 150;
    private static readonly int[] _bands = [3, 5, 8, 12, 18, 26, 38, 54, 76, 108, 155, 220];
    private readonly float[] _templates = MemoryMarshal.Cast<byte, float>(Resources.Read("bite")).ToArray();
    private readonly float[] _samples = new float[WINDOW];
    private readonly float[] _hann = Enumerable.Range(0, WINDOW)
        .Select(index => (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * index / (WINDOW - 1)))).ToArray();
    private readonly Complex[] _frequency = new Complex[FFT_SIZE];
    private readonly double[] _features = new double[HISTORY * (_bands.Length - 1)];
    private int _write;
    private int _received;
    private double _background = MINIMUM_LEVEL;

    public double Add(float sample)
    {
        _samples[_write] = sample;
        _write = (_write + 1) % WINDOW;
        _received++;

        if (_received < WINDOW || _received % STRIDE != 0)
        {
            return 0;
        }

        double squares = 0;
        for (int i = 0; i < WINDOW; i++)
        {
            float value = _samples[(_write + i) % WINDOW];
            _frequency[i].X = value * _hann[i];
            _frequency[i].Y = 0;
            squares += value * value;
        }

        Array.Clear(_frequency, WINDOW, FFT_SIZE - WINDOW);
        FastFourierTransform.FFT(true, FFT_BITS, _frequency);
        int bands = _bands.Length - 1;
        Array.Copy(_features, bands, _features, 0, _features.Length - bands);

        for (int i = 0; i < bands; i++)
        {
            double sum = 0;
            for (int bin = _bands[i]; bin < _bands[i + 1]; bin++)
            {
                Complex cell = _frequency[bin];
                sum += cell.X * cell.X + cell.Y * cell.Y;
            }

            double magnitude = Math.Sqrt(sum / (_bands[i + 1] - _bands[i])) * FFT_SIZE / WINDOW;
            _features[_features.Length - bands + i] = Math.Log(1 + FEATURE_SCALE * magnitude);
        }

        double level = Math.Sqrt(squares / WINDOW);
        double previousBackground = _background;
        _background += 0.016 * (Math.Min(level, 2 * _background) - _background);

        if (level < Math.Max(MINIMUM_LEVEL, previousBackground * 1.65) || _received < WINDOW + STRIDE * HISTORY)
        {
            return 0;
        }

        double average = _features.Average();
        double energy = 0;
        double best = 0;
        foreach (double value in _features)
        {
            energy += (value - average) * (value - average);
        }

        if (energy <= 0)
        {
            return 0;
        }

        for (int i = 0; i < MATCH_TEMPLATES; i++)
        {
            double dot = 0;
            for (int j = 0; j < _features.Length; j++)
            {
                dot += (_features[j] - average) * _templates[i * _features.Length + j];
            }

            best = Math.Max(best, dot);
        }

        return best / Math.Sqrt(energy);
    }
}

internal sealed class Loopback : IDisposable
{
    private readonly DesktopAudioCapture _capture;
    private readonly BiteDetector _detector = new();
    private SoundEvent? _last;
    private Exception? _error;

    public Loopback()
    {
        using MMDeviceEnumerator devices = new();
        using MMDevice output = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        _capture = new DesktopAudioCapture(output)
        {
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(BiteDetector.SAMPLE_RATE, 2)
        };
        _capture.DataAvailable += OnData;
        _capture.RecordingStopped += OnStopped;

        try
        {
            _capture.StartRecording();
        }
        catch
        {
            _capture.Dispose();
            throw;
        }
    }

    public SoundEvent? Last => Volatile.Read(ref _last);
    public Exception? Error => Volatile.Read(ref _error);

    public void Dispose()
    {
        _capture.Dispose();
    }

    private void OnData(object? sender, WaveInEventArgs args)
    {
        ReadOnlySpan<float> samples = MemoryMarshal.Cast<byte, float>(args.Buffer.AsSpan(0, args.BytesRecorded));
        double best = 0;

        for (int i = 0; i + 1 < samples.Length; i += 2)
        {
            best = Math.Max(best, _detector.Add((samples[i] + samples[i + 1]) * 0.5f));
        }

        if (best >= FishingCycle.MINIMUM_SOUND_MATCH)
        {
            SoundEvent signal = new(Clock.Milliseconds, best);
            SoundEvent? previous = Last;

            if (previous is null || signal.At - previous.At > 140 || signal.Score >= previous.Score)
            {
                Volatile.Write(ref _last, signal);
            }
        }
    }

    private void OnStopped(object? sender, StoppedEventArgs args)
    {
        if (args.Exception is not null)
        {
            Volatile.Write(ref _error, args.Exception);
        }
    }

    private sealed class DesktopAudioCapture : WasapiCapture
    {
        public DesktopAudioCapture(MMDevice output) : base(output, false, 24)
        {
        }

        protected override AudioClientStreamFlags GetAudioClientStreamFlags()
        {
            return base.GetAudioClientStreamFlags() | AudioClientStreamFlags.Loopback;
        }
    }
}

internal sealed record SoundEvent(long At, double Score);
