using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ModernKey.Core
{
    /// <summary>
    /// Bộ phát hiệu ứng âm thanh phím cơ Cyberpunk độ trễ siêu thấp (&lt;2ms) sử dụng native Windows Multimedia API (winmm.dll)
    /// Tự động sinh âm thanh PCM trong bộ nhớ mà không cần tệp tin WAV bên ngoài.
    /// </summary>
    public static class SoundManager
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool Beep(uint dwFreq, uint dwDuration);

        private static readonly object _beepLock = new object();
        private static System.Threading.Tasks.Task _beepChain = System.Threading.Tasks.Task.CompletedTask;

        /// <summary>
        /// Phát âm beep bằng cách sinh PCM trong bộ nhớ và phát tuần tự qua WinMM API (SND_SYNC trên background thread
        /// để đảm bảo buffer không bị GC unpin và các nốt liên tiếp không đè nhau).
        /// </summary>
        public static void PlayBeep(int frequency, int durationMs)
        {
            if (frequency <= 0 || durationMs <= 0) return;

            byte[] wavBytes = CreateSineBeepWav(frequency, durationMs);
            lock (_beepLock)
            {
                _beepChain = _beepChain.ContinueWith(_ =>
                {
                    try
                    {
                        if (!PlaySound(wavBytes, IntPtr.Zero, SND_SYNC | SND_MEMORY | SND_NODEFAULT))
                        {
                            Beep((uint)frequency, (uint)durationMs);
                        }
                    }
                    catch
                    {
                        try { Beep((uint)frequency, (uint)durationMs); } catch { }
                    }
                });
            }
        }

        private static byte[] CreateSineBeepWav(int frequency, int durationMs)
        {
            const int sampleRate = 44100;
            int numSamples = Math.Max(1, (sampleRate * durationMs) / 1000);
            int fadeSamples = Math.Min(numSamples / 4, (sampleRate * 4) / 1000);

            using (var ms = new MemoryStream(44 + numSamples * 2))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + numSamples * 2);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });

                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);

                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(numSamples * 2);

                for (int i = 0; i < numSamples; i++)
                {
                    double env = 1.0;
                    if (fadeSamples > 0)
                    {
                        if (i < fadeSamples) env = (double)i / fadeSamples;
                        else if (i >= numSamples - fadeSamples) env = (double)(numSamples - 1 - i) / fadeSamples;
                    }
                    double t = (double)i / sampleRate;
                    double wave = Math.Sin(2.0 * Math.PI * frequency * t) * env;
                    bw.Write((short)(wave * 24000.0));
                }

                bw.Flush();
                return ms.ToArray();
            }
        }

        [DllImport("winmm.dll", SetLastError = true)]
        private static extern bool PlaySound(byte[] ptrToSound, IntPtr hmod, uint fdwSound);

        private const uint SND_SYNC = 0x0000;
        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;
        private const uint SND_MEMORY = 0x0004;

        private static byte[] _switchClickWav;
        private static readonly object _lock = new object();
        private static bool _initialized = false;

        public static void Initialize()
        {
            if (_initialized) return;
            lock (_lock)
            {
                if (_initialized) return;
                _switchClickWav = GenerateCyberpunkClickWav();
                _initialized = true;
            }
        }

        public static void PlayKeyClick()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (!_initialized) Initialize();
                    if (_switchClickWav != null)
                    {
                        PlaySound(_switchClickWav, IntPtr.Zero, SND_ASYNC | SND_MEMORY | SND_NODEFAULT);
                    }
                }
                catch { }
            });
        }

        public static void Cleanup()
        {
            _switchClickWav = null;
            _initialized = false;
        }

        /// <summary>
        /// Tạo âm thanh click cơ học Cyberpunk ngắn gọn (khoảng 30ms) dưới định dạng WAV 16-bit Mono 44.1kHz chuẩn.
        /// </summary>
        private static byte[] GenerateCyberpunkClickWav()
        {
            int sampleRate = 44100;
            int durationMs = 30;
            int numSamples = (sampleRate * durationMs) / 1000;

            short[] samples = new short[numSamples];
            Random rand = new Random(1337);

            for (int i = 0; i < numSamples; i++)
            {
                double t = (double)i / sampleRate;
                // Decay envelope dạng hàm mũ giảm dần
                double env = Math.Exp(-t * 180.0);

                // Tần số click cơ học đanh rõ: 2200Hz + sóng hài 4400Hz + click đốm trắng
                double freq1 = 2200.0;
                double freq2 = 4400.0;
                double wave = Math.Sin(2.0 * Math.PI * freq1 * t) * 0.65 +
                              Math.Sin(2.0 * Math.PI * freq2 * t) * 0.25 +
                              (rand.NextDouble() * 2.0 - 1.0) * 0.1;

                short val = (short)(wave * env * 28000.0);
                samples[i] = val;
            }

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                int subChunk2Size = numSamples * 2; // 16-bit mono = 2 bytes per sample
                int chunkSize = 36 + subChunk2Size;

                // RIFF header
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(chunkSize);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });

                // fmt subchunk
                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16); // Subchunk1Size for PCM
                bw.Write((short)1); // AudioFormat PCM = 1
                bw.Write((short)1); // NumChannels = 1
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2); // ByteRate = SampleRate * NumChannels * BitsPerSample/8
                bw.Write((short)2); // BlockAlign = NumChannels * BitsPerSample/8
                bw.Write((short)16); // BitsPerSample = 16

                // data subchunk
                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(subChunk2Size);

                for (int i = 0; i < numSamples; i++)
                {
                    bw.Write(samples[i]);
                }

                bw.Flush();
                return ms.ToArray();
            }
        }
    }
}
