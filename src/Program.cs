using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal static class Program
{
    private const int FRAME_INTERVAL = 16;
    private const string TOGGLE = "Ctrl+Shift+F9";
    private static volatile bool _exiting;

    [STAThread]
    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        if (args is ["--replay", string video, string audio])
        {
            return Replay(video, audio);
        }

        if (OperatingSystem.IsWindows() == false)
        {
            Console.Error.WriteLine("WestFishing работает на Windows.");
            return 1;
        }

        Windows.SetProcessDpiAwarenessContext(new nint(-4));
        using Mutex instance = new(true, @"Local\WestFishing.SingleInstance", out bool firstInstance);
        if (firstInstance == false)
        {
            Console.Error.WriteLine("WestFishing уже запущен. Закрой предыдущее окно программы.");
            Console.ReadLine();
            return 1;
        }

        Console.CancelKeyPress += OnExit;
        Console.Title = "WestFishing — Far Far West";
        Console.WriteLine($"WestFishing 1.8 | {TOGGLE} — включить/остановить | Ctrl+C — выход");
        Console.WriteLine($"Возьми удочку, наведи её на воду и нажми {TOGGLE} в окне игры.");
        Console.WriteLine("Для первого запуска выбери оконный режим без рамки и русский интерфейс.");

        try
        {
            using ToggleHotkey hotkey = new();
            Run(hotkey);
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Ошибка: {exception.Message}");
            Console.Error.WriteLine("Проверь, что игра выводит звук на устройство воспроизведения Windows по умолчанию.");
            Console.Error.WriteLine("Enter — закрыть.");
            Console.ReadLine();
            return 1;
        }
        finally
        {
            Console.CancelKeyPress -= OnExit;
            instance.ReleaseMutex();
        }
    }

    private static void Run(ToggleHotkey hotkey)
    {
        while (_exiting == false)
        {
            if (hotkey.TakePress())
            {
                uint gameProcessId = Windows.GetProcessId(Windows.GetForegroundWindow());
                if (Windows.IsGame(gameProcessId))
                {
                    bool started = false;
                    try
                    {
                        using GameCapture capture = new();
                        using Loopback audio = new();
                        started = true;
                        Console.WriteLine("Авторыбалка включена.");
                        StatusSound.Queue(true);
                        RunSession(gameProcessId, capture, audio, hotkey);
                    }
                    catch (Exception exception)
                    {
                        Console.Error.WriteLine($"Авторыбалка остановлена: {exception.Message}");
                    }
                    finally
                    {
                        if (started)
                        {
                            StatusSound.Queue(false);
                        }
                    }

                }
                else
                {
                    Console.WriteLine($"Нажми {TOGGLE} в активном окне Far Far West.");
                }
            }

            Thread.Sleep(10);
        }
    }

    private static void RunSession(uint gameProcessId, GameCapture capture, Loopback audio, ToggleHotkey hotkey)
    {
        long nextFrame = Clock.Milliseconds;
        FishingCycle cycle = new(nextFrame);
        GameFocus focus = new(gameProcessId);
        MouseTracker mouse = new();
        bool tracking = false;
        bool firstCastCanReposition = true;
        nint window = 0;
        Func<FishingAction, bool> tryClick = action =>
        {
            bool reposition = firstCastCanReposition && action == FishingAction.Cast;
            bool clicked = Windows.TryClick(window, gameProcessId, action == FishingAction.Collect, reposition);
            if (clicked)
            {
                firstCastCanReposition = false;
            }

            return clicked;
        };

        while (_exiting == false)
        {
            if (hotkey.TakePress())
            {
                Console.WriteLine("Авторыбалка выключена.");
                return;
            }

            if (audio.Error is Exception error)
            {
                throw new InvalidOperationException("Прервался захват звука. Проверь устройство воспроизведения Windows.", error);
            }

            long now = Clock.Milliseconds;
            if (now < nextFrame)
            {
                Thread.Sleep(1);
                continue;
            }

            nextFrame = now + FRAME_INTERVAL;
            nint foreground = Windows.GetForegroundWindow();
            uint foregroundProcessId = Windows.GetProcessId(foreground);
            ClientArea area = default;
            bool hasGameWindow = foregroundProcessId == gameProcessId && Windows.TryGetClientArea(foreground, out area);
            GameFocusStatus focusStatus = focus.Observe(foregroundProcessId, hasGameWindow, now);

            if (focusStatus == GameFocusStatus.Lost)
            {
                Console.WriteLine("Игра потеряла фокус. Авторыбалка выключена.");
                return;
            }

            if (focusStatus == GameFocusStatus.Waiting)
            {
                continue;
            }

            if (window != foreground)
            {
                window = foreground;
                mouse.Reset();
            }

            ReadOnlySpan<byte> pixels = capture.Read(area);
            if (Windows.IsForeground(window) == false)
            {
                continue;
            }

            FishingStep step = cycle.Advance(pixels, now, audio.Last, tryClick);
            switch (step.Action)
            {
                case FishingAction.Cast:
                    mouse.Reset();
                    tracking = false;
                    Console.WriteLine("Заброс. Жду поклёвку.");
                    break;

                case FishingAction.Hook:
                    Console.WriteLine("Поклёвка. Подсекаю.");
                    break;

                case FishingAction.Track:
                    firstCastCanReposition = false;
                    if (tracking == false)
                    {
                        tracking = true;
                        Console.WriteLine("Вываживаю.");
                    }

                    mouse.Track(window, area, step.Ring, step.Cursor, now);
                    break;

                case FishingAction.Collect:
                    mouse.Reset();
                    Console.WriteLine("ПКМ. Жду, пока игра уберёт улов.");
                    break;

                case FishingAction.Escaped:
                    mouse.Reset();
                    Console.WriteLine("Рыба ускользнула. Перезабрасываю через секунду.");
                    break;

                case FishingAction.Timeout:
                    Console.WriteLine($"Время ожидания истекло. Возьми удочку и нажми {TOGGLE}.");
                    return;
            }
        }
    }

    private static void OnExit(object? sender, ConsoleCancelEventArgs args)
    {
        args.Cancel = true;
        _exiting = true;
    }

    private static int Replay(string video, string audio)
    {
        using FileStream frames = File.OpenRead(video);
        float[] samples = MemoryMarshal.Cast<byte, float>(File.ReadAllBytes(audio)).ToArray();
        byte[] frame = new byte[Vision.FRAME_BYTES];
        BiteDetector detector = new();
        FishingCycle cycle = new(0);
        SoundEvent? last = null;
        List<FishingAction> actions = [];
        int audioOffset = 0;
        int frameNumber = 0;
        int trackedFrames = 0;
        int cursorFrames = 0;
        double maxSound = 0;

        while (frames.ReadAtLeast(frame, frame.Length, throwOnEndOfStream: false) == frame.Length)
        {
            long now = frameNumber++ * 1001L / 30;
            int sampleLimit = (int)Math.Min(samples.Length, now * BiteDetector.SAMPLE_RATE / 1000);

            while (audioOffset < sampleLimit)
            {
                double score = detector.Add(samples[audioOffset++]);
                maxSound = Math.Max(score, maxSound);
                if (score >= FishingCycle.MINIMUM_SOUND_MATCH)
                {
                    long at = audioOffset * 1000L / BiteDetector.SAMPLE_RATE;
                    if (last is null || at - last.At > 140 || score >= last.Score)
                    {
                        last = new SoundEvent(at, score);
                    }
                }
            }

            FishingStep step = cycle.Advance(frame, now, last);
            if (step.Action == FishingAction.Track)
            {
                trackedFrames += step.Ring.HasValue ? 1 : 0;
                if (step.Cursor.HasValue)
                {
                    cursorFrames++;
                }
            }
            else if (step.Action != FishingAction.None)
            {
                Console.WriteLine($"{now / 1000.0:F3}s {step.Action} (sound score {last?.Score:F3})");
                actions.Add(step.Action);
                if (step.Action == FishingAction.Timeout)
                {
                    break;
                }
            }
        }

        Console.WriteLine($"Ring frames: {trackedFrames}; cursor frames: {cursorFrames}; strongest audio match: {maxSound:F3}");
        FishingAction[] expected = [FishingAction.Cast, FishingAction.Hook, FishingAction.Collect, FishingAction.Cast];
        return actions.SequenceEqual(expected) && trackedFrames >= 60 && cursorFrames >= 45 ? 0 : 1;
    }
}

internal static class Clock
{
    private static readonly long _started = Stopwatch.GetTimestamp();

    public static long Milliseconds => (long)Stopwatch.GetElapsedTime(_started).TotalMilliseconds;
}
