using SIPSorcery.Media;
using SIPSorcery.SIP.App;

namespace FunkyPhone
{
    internal class PhoneCall
    {
        public CancellationTokenSource ctsQuitter { get; set; } = new CancellationTokenSource();
        public AudioEncoder enc { get; set; }
        public SIPUserAgent userAgent { get; set; }
        public SIPServerUserAgent uas { get; set; }
        public MyAudioEndPoint winAudioEP { get; set; }
        public VoIPMediaSession voipMediaSession { get; set; }

        public string CallerName { get; set; } = string.Empty;
        public string CallerNumber { get; set; } = string.Empty;
        public List<ConversationItem> UnsortedTranscript { get; set; } = new List<ConversationItem>();

        public List<byte> CallerAudio { get; set; } = new List<byte>();
        public List<byte> AssistantAudio { get; set; } = new List<byte>();
        public List<byte> Audio { get; set; } = new List<byte>();

        public List<ConversationItem> Transcript
        {
            get
            {
                List<ConversationItem> compiled = new List<ConversationItem>();
                if (UnsortedTranscript.Count == 0)
                {
                    return compiled;
                }

                var _frst = UnsortedTranscript.Where(k => string.IsNullOrWhiteSpace(k.PrevId));
                if (_frst.Count() != 1)
                {
                    return compiled;
                }

                compiled.Add(_frst.First());

                while (true)
                {
                    var nxt = UnsortedTranscript.FirstOrDefault(k => k.PrevId == compiled[compiled.Count - 1].Id);
                    if (nxt == null)
                    {
                        break;
                    }
                    compiled.Add(nxt);
                }
                return compiled;
            }
        }

        public void FinishConversationItem(string id)
        {
            UnsortedTranscript.First(k => k.Id == id).Finished = DateTime.Now;
            var transcript = Transcript;
            List<ConversationItem> pending = new List<ConversationItem>();
            var g = true;
            for (int i = 0; i < transcript.Count; i++)
            {
                var item = transcript[i];

                if (item.Notified)
                {
                    continue;
                }
                if (!item.Finished.HasValue)
                {
                    break;
                }
                pending.Add(item);
            }
            foreach (var item in pending)
            {
                item.Notified = true;
                OnConversationItemClosed?.Invoke(item);
            }
        }
        public delegate void ConversationItemClosedDelegate(ConversationItem item);
        public event ConversationItemClosedDelegate OnConversationItemClosed;

        public void Archive(string dpArchiveFolder, DateTime timestamp)
        {
            using var leg1AudioFile = File.OpenWrite(Path.Combine(dpArchiveFolder, $"{timestamp.ToString("s").Replace(":", ".")} Caller, {CallerName} - {CallerNumber}.wav"));
            using var leg2AudioFile = File.OpenWrite(Path.Combine(dpArchiveFolder, $"{timestamp.ToString("s").Replace(":", ".")} Assistant.wav"));
            using var mixedAudioFile = File.OpenWrite(Path.Combine(dpArchiveFolder, $"{timestamp.ToString("s").Replace(":", ".")}.wav"));

            leg1AudioFile.WritePCMToWavFile(CallerAudio.ToArray());
            leg2AudioFile.WritePCMToWavFile(AssistantAudio.ToArray());
            mixedAudioFile.WritePCMToWavFile(Audio.ToArray());

            File.WriteAllLines(Path.Combine(dpArchiveFolder, $"{timestamp.ToString("s").Replace(":", ".")} {CallerName} - {CallerNumber}.txt"), Transcript.Select(k => k.ToString()).ToArray());
        }
    }
}
