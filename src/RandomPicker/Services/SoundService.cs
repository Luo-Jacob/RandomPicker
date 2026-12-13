using System.Reflection;
using System.Runtime.InteropServices;

namespace RandomPicker.Services;

/// <summary>轻量音效与语音播报：后台线程播放内存合成 PCM WAV，避免阻塞 UI 线程；并兼容 IL 裁剪。</summary>
public static class SoundService
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndMemory = 0x0004;

    private static readonly byte[] TickWav = BuildTickWav();
    private static readonly byte[] LandWav = BuildLandWav();
    private static readonly GCHandle TickHandle = GCHandle.Alloc(TickWav, GCHandleType.Pinned);
    private static readonly GCHandle LandHandle = GCHandle.Alloc(LandWav, GCHandleType.Pinned);

    private static readonly AutoResetEvent AudioSignal = new(false);
    private static int _pendingSound; // 0 = none, 1 = tick, 2 = land
    private static long _lastTickMs;
    private static long _lastLandMs;

    static SoundService()
    {
        if (!OperatingSystem.IsWindows()) return;
        var thread = new Thread(AudioWorker)
        {
            IsBackground = true,
            Name = "RandomPicker.Audio"
        };
        thread.Start();
    }

    [DllImport("winmm.dll", SetLastError = true)]
    private static extern bool PlaySound(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    public static void PlayTick()
    {
        if (!OperatingSystem.IsWindows()) return;
        long now = Environment.TickCount64;
        if (now - Volatile.Read(ref _lastTickMs) < 48 || now - Volatile.Read(ref _lastLandMs) < 150)
            return;

        Volatile.Write(ref _lastTickMs, now);
        Interlocked.CompareExchange(ref _pendingSound, 1, 0);
        AudioSignal.Set();
    }

    public static void PlayLand()
    {
        if (!OperatingSystem.IsWindows()) return;
        Volatile.Write(ref _lastLandMs, Environment.TickCount64);
        Interlocked.Exchange(ref _pendingSound, 2);
        AudioSignal.Set();
    }

    public static void SpeakResults(IReadOnlyList<string> ids)
    {
        if (!OperatingSystem.IsWindows() || ids.Count == 0) return;
        string text = "请 " + string.Join("，", ids);

        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                var sapiType = Type.GetTypeFromProgID("SAPI.SpVoice");
                if (sapiType is null) return;
                object? voice = Activator.CreateInstance(sapiType);
                if (voice is null) return;
                // SVSFlagsAsync (1) | SVSFPurgeBeforeSpeak (2) = 3
                sapiType.InvokeMember("Speak", BindingFlags.InvokeMethod, null, voice, [text, 3]);
            }
            catch
            {
                // 系统未启用 TTS 或无音频设备时静默降级
            }
        });
    }

    private static void AudioWorker()
    {
        while (true)
        {
            AudioSignal.WaitOne();
            int kind = Interlocked.Exchange(ref _pendingSound, 0);
            if (kind == 0) continue;

            try
            {
                IntPtr ptr = kind == 2
                    ? LandHandle.AddrOfPinnedObject()
                    : TickHandle.AddrOfPinnedObject();
                PlaySound(ptr, IntPtr.Zero, SndMemory | SndAsync | SndNoDefault);
            }
            catch
            {
                // 忽略无声卡/沙盒限制
            }
        }
    }

    private static byte[] BuildTickWav()
    {
        const int sampleRate = 44100;
        int samples = (int)(sampleRate * 0.018);
        return EncodeWav(sampleRate, samples, i =>
        {
            double t = (double)i / sampleRate;
            double env = Math.Exp(-t * 220.0);
            return Math.Sin(2 * Math.PI * 920.0 * t) * env * 0.22;
        });
    }

    private static byte[] BuildLandWav()
    {
        const int sampleRate = 44100;
        int samples = (int)(sampleRate * 0.24);
        int split = (int)(sampleRate * 0.085);
        return EncodeWav(sampleRate, samples, i =>
        {
            double t = (double)i / sampleRate;
            if (i < split)
            {
                double env = Math.Exp(-t * 22.0);
                return (Math.Sin(2 * Math.PI * 1046.5 * t) * 0.7 + Math.Sin(2 * Math.PI * 2093.0 * t) * 0.15) * env * 0.30;
            }
            double t2 = (double)(i - split) / sampleRate;
            double env2 = Math.Exp(-t2 * 14.0);
            return (Math.Sin(2 * Math.PI * 1318.5 * t2) * 0.75 + Math.Sin(2 * Math.PI * 2637.0 * t2) * 0.15) * env2 * 0.34;
        });
    }

    private static byte[] EncodeWav(int sampleRate, int sampleCount, Func<int, double> generator)
    {
        using var ms = new MemoryStream(44 + sampleCount * 2);
        using var bw = new BinaryWriter(ms);

        bw.Write("RIFF"u8);
        bw.Write(36 + sampleCount * 2);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(sampleRate);
        bw.Write(sampleRate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write("data"u8);
        bw.Write(sampleCount * 2);

        for (int i = 0; i < sampleCount; i++)
        {
            double val = Math.Clamp(generator(i), -1.0, 1.0);
            bw.Write((short)(val * short.MaxValue));
        }
        return ms.ToArray();
    }
}
