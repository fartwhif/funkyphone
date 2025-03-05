using NAudio.Wave;
using NAudio.Wave.Compression;

using OpenAI.RealtimeConversation;

using SafeConfig;
using SIPSorcery.SIP;
using System.Text;

namespace FunkyPhone
{
    internal static class ExtensionMethods
    {
        public static string Fmt(this SIPUserField user)
        {
            return user.ToString();
            var pms = "";
            if (user.Parameters.Count > 0)
            {
                if (user.Parameters.Count != 1 || user.Parameters.GetKeys().First() != "tag")
                {
                    pms = user.Parameters.ToString();
                }
            }
            return $"\"{user.Name}\" <{user.URI}>{pms}";
        }
        public static string GetCfgValue(this ConfigManager cm, string key, string defaultValue, string pmpt, bool reset)
        {
            var val = cm.Get<string>(key);
            if (string.IsNullOrWhiteSpace(val) || reset)
            {
                val = Prompt(pmpt, defaultValue);
                if (string.IsNullOrWhiteSpace(val))
                {
                    throw new ArgumentOutOfRangeException($"The user must supply the {key}");
                }
                else
                {
                    cm.WithCurrentUserScope()
                        .Set(key, val)
                        .AtFolder(Constants.basePath)
                        .Save();
                }
            }
            return val;
        }

        public static string Prompt(string pmpt, string defaultVal)
        {
            if (string.IsNullOrWhiteSpace(defaultVal))
            {
                Console.WriteLine($"{pmpt}");
            }
            else
            {
                Console.WriteLine($"{pmpt} [enter] for {defaultVal}");
            }
            var response = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(response))
            {
                if (!string.IsNullOrWhiteSpace(defaultVal))
                {
                    response = defaultVal;
                }
            }
            return response;
        }

        public static byte[] ResamplePCM(this byte[] audioBuf, int rateIn, int rateOut)
        {
            List<byte> allConverted = new List<byte>();
            AcmStream pcmStream = new AcmStream(new WaveFormat(rateIn, 16, 1), new WaveFormat(rateOut, 16, 1));
            int convertedOverall = 0;
            while (convertedOverall < audioBuf.Length)
            {
                var g = audioBuf.Length - convertedOverall;
                var z = Math.Min(g, pcmStream.SourceBuffer.Length);

                Buffer.BlockCopy(audioBuf, 0, pcmStream.SourceBuffer, 0, z);

                var converted = pcmStream.Convert(z, out int SourceBytesConverted);
                byte[] convertedBytesArray = new byte[converted];
                Buffer.BlockCopy(pcmStream.DestBuffer, 0, convertedBytesArray, 0, converted);
                allConverted.AddRange(convertedBytesArray);

                convertedOverall += SourceBytesConverted;
            }

            return allConverted.ToArray();
        }
        public static string PartsToString(this IReadOnlyList<ConversationContentPart> parts)
        {
            List<string> pieces = new List<string>();
            var transcripts = parts.ToList().Where(k => !string.IsNullOrWhiteSpace(k.AudioTranscript)).Select(k => k.AudioTranscript).ToList();
            foreach (var transcript in transcripts)
            {
                if (!string.IsNullOrWhiteSpace(transcript))
                {
                    pieces.Add(transcript.Trim());
                }
            }
            var texts = parts.ToList().Where(k => !string.IsNullOrWhiteSpace(k.Text)).Select(k => k.Text).ToList();
            foreach (var text in texts)
            {
                if (!string.IsNullOrWhiteSpace(text))
                {
                    pieces.Add(text.Trim());
                }
            }
            var r = pieces.DefaultIfEmpty<string>().Aggregate((a, b) => $"{a}\r\n{b}") ?? string.Empty;
            return r.Trim();
        }


        public static void WritePCMToWavFile(this FileStream fs, byte[] samples)
        {
            //>sox -b 16 -e signed-integer -r 8000 "2024-11-23T10.57.07 Assistant.raw" snd.wav

            //according to http://soundfile.sapp.org/doc/WaveFormat/

            int BitsPerSample = 16;
            int numsamples = samples.Length / (BitsPerSample / 8);
            int numchannels = 1;
            int samplerate = 8000;
            var blockAlign = numchannels * (BitsPerSample / 8);
            var ByteRate = samplerate * numchannels * (BitsPerSample / 8);
            var AudioFormat = 1;
            var Subchunk1Size = 16;
            var Subchunk2Size = numsamples * numchannels * BitsPerSample / 8;
            var chunkSize = 4 + (8 + Subchunk1Size) + (8 + Subchunk2Size);

            BinaryWriter wr = new BinaryWriter(fs);
            wr.Write(Encoding.ASCII.GetBytes("RIFF"));
            wr.Write((int)chunkSize);
            wr.Write(Encoding.ASCII.GetBytes("WAVE"));
            wr.Write(Encoding.ASCII.GetBytes("fmt "));
            wr.Write((int)Subchunk1Size);
            wr.Write((short)AudioFormat);
            wr.Write((short)numchannels);
            wr.Write((int)(samplerate));
            wr.Write((int)(ByteRate));
            wr.Write((short)(blockAlign));
            wr.Write((short)(BitsPerSample));
            wr.Write(Encoding.ASCII.GetBytes("data"));
            wr.Write((int)Subchunk2Size);
            wr.Write(samples);
        }
    }
}
