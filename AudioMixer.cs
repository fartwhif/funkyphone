using System.Collections.Concurrent;

namespace FunkyPhone
{
    internal class AudioMixer
    {
        public int rate = 8000;
        public string threadNam = "";

        public AudioMixer(CancellationToken quitter, int _rate, string threadNam, AudioPlayer p1, AudioPlayer p2)
        {
            p1.OnAudioPlayback += P1_OnAudioPlayback;
            p2.OnAudioPlayback += P2_OnAudioPlayback;
            rate = _rate;
            this.quitter = quitter;
            this.threadNam = threadNam;
        }

        private void P2_OnAudioPlayback(byte[] samples)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                b2.Enqueue(samples[i]);
            }
        }
        private void P1_OnAudioPlayback(byte[] samples)
        {
            for (int i = 0; i < samples.Length; i++)
            {
                b1.Enqueue(samples[i]);
            }
        }
        private CancellationToken quitter;
        public ConcurrentQueue<byte> b1 = new ConcurrentQueue<byte>();
        public ConcurrentQueue<byte> b2 = new ConcurrentQueue<byte>();
        public delegate void AudioPlaybackDelegate(byte[] samples);
        public event AudioPlaybackDelegate OnMixedAudioPlayback;
        public void Run()
        {
            Thread t = new Thread(Run2);
            t.Name = threadNam;
            t.IsBackground = true;
            t.Start();
        }
        private List<byte> chunk1 = new List<byte>();
        private List<byte> chunk2 = new List<byte>();
        private void Run2()
        {
            const int chunkSiz = 160;
            while (!quitter.IsCancellationRequested)
            {
                while (chunk1.Count < chunkSiz && !quitter.IsCancellationRequested && b1.TryDequeue(out byte buf))
                {
                    chunk1.Add(buf);
                    if (chunk1.Count >= chunkSiz)
                    {
                        break;
                    }
                }
                while (chunk2.Count < chunkSiz && !quitter.IsCancellationRequested && b2.TryDequeue(out byte buf))
                {
                    chunk2.Add(buf);
                    if (chunk2.Count >= chunkSiz)
                    {
                        break;
                    }
                }
                if (chunk1.Count > 0 && chunk1.Count % 2 == 0 && chunk1.Count == chunk2.Count)
                {
                    List<short> shMixed = new List<short>();
                    for (int i = 0; i < chunk1.Count; i = i + 2)
                    {
                        short _s1 = BitConverter.ToInt16(new byte[2] { chunk1[i], chunk1[i + 1] }, 0);
                        short _s2 = BitConverter.ToInt16(new byte[2] { chunk2[i], chunk2[i + 1] }, 0);
                        int wide = (int)_s1 + (int)_s2;
                        if (wide > short.MaxValue)
                        {
                            wide = short.MaxValue;
                        }
                        else if (wide < short.MinValue)
                        {
                            wide = short.MinValue;
                        }
                        shMixed.Add((short)wide);
                    }
                    List<byte> byMixed = new List<byte>();
                    for (int i = 0; i < shMixed.Count; i++)
                    {
                        byMixed.AddRange(BitConverter.GetBytes(shMixed[i]));
                    }
                    OnMixedAudioPlayback?.Invoke(byMixed.ToArray());
                    chunk1.Clear();
                    chunk2.Clear();
                }
            }
        }
    }
}
