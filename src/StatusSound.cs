using System.Runtime.InteropServices;

internal static class StatusSound
{
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_MEMORY = 0x0004;
    private static readonly byte[] _started = Resources.Read("start-tone");
    private static readonly byte[] _stopped = Resources.Read("stop-tone");

    public static void Queue(bool started)
    {
        ThreadPool.QueueUserWorkItem(static (bool state) =>
        {
            if (PlaySound(state ? _started : _stopped, 0, SND_MEMORY | SND_NODEFAULT) == false)
            {
                Console.Error.WriteLine("Windows не смогла воспроизвести сигнал.");
            }
        }, started, preferLocal: false);
    }

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound([In] byte[] wave, nint module, uint flags);
}
