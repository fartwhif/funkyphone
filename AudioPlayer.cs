using System.Collections.Concurrent;
using System.Diagnostics;

namespace FunkyPhone
{
    internal class AudioPlayer
    {
        public int rate = 8000;
        public string threadNam = "";
        public bool AddSilence { get; set; } = true;

        private CancellationToken quitter;
        public AudioPlayer(CancellationToken quitter, int _rate, string threadNam)
        {
            rate = _rate;
            this.quitter = quitter;
            this.threadNam = threadNam;
        }
        public ConcurrentQueue<byte> audioBuffer = new ConcurrentQueue<byte>();
        public delegate void AudioPlaybackDelegate(byte[] samples);
        public event AudioPlaybackDelegate OnAudioPlayback;
        private List<byte> chunk = new List<byte>();
        private TimeSpan PrevDuration = TimeSpan.Zero;
        private Stopwatch sincePrev = Stopwatch.StartNew();
        public void Run()
        {
            Thread t = new Thread(Run2);
            t.Name = threadNam;
            t.IsBackground = true;
            t.Start();
        }
        public void Enqueue(byte[] samples)
        {
            foreach (var by in samples)
            {
                audioBuffer.Enqueue(by);
            }
        }
        private void Run2()
        {
            const int chunkSiz = 1600;
            int missCount = 0;
            while (!quitter.IsCancellationRequested)
            {
                if (sincePrev.Elapsed >= PrevDuration)
                {
                    bool noAudio = true;
                    while (!quitter.IsCancellationRequested && audioBuffer.TryDequeue(out byte buf))
                    {
                        chunk.Add(buf);
                        if (chunk.Count >= chunkSiz)
                        {
                            PrevDuration = GetAudioDuration(chunk.Count);
                            OnAudioPlayback?.Invoke(chunk.ToArray());
                            chunk.Clear();
                            sincePrev.Restart();
                            noAudio = false;
                            break;
                        }
                    }
                    if (noAudio)
                    {
                        if (chunk.Count > 0)
                        {
                            //flush
                            if (chunk.Count % 2 != 0)
                            {
                                chunk.Add(0);
                            }
                            PrevDuration = GetAudioDuration(chunk.Count);
                            OnAudioPlayback?.Invoke(chunk.ToArray());
                            chunk.Clear();
                            sincePrev.Restart();
                            noAudio = false;
                        }
                        else if (AddSilence)
                        {
                            PrevDuration = GetAudioDuration(Silence.Length);
                            OnAudioPlayback?.Invoke(Silence);
                            sincePrev.Restart();
                        }
                    }
                }
            }
        }
        private static readonly byte[] Silence = new byte[16];
        private TimeSpan GetAudioDuration(int len)
        {
            var sampleBits = 2;
            var bps = rate * sampleBits;
            var seconds = (double)len / (double)bps;
            return TimeSpan.FromSeconds(seconds);
        }
    }
}
