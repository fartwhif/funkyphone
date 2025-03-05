using DnsClient.Internal;

using Humanizer;

using Microsoft.Extensions.Logging;

using OpenAI.RealtimeConversation;

using SafeConfig;

using SIPSorcery;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorcery.SIP;
using SIPSorcery.SIP.App;

using System.ClientModel;
using System.Net;
using TinyJson;

using ILogger = Microsoft.Extensions.Logging.ILogger;
using LogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace FunkyPhone;

internal class Program
{
    static string SIP_SERVER = "";
    static string SIP_USERNAME = "";
    static string SIP_PASSWORD = "";
    static string OPENAI_API_KEY = "";
    static string OPENAI_MODEL = "";
    static string OPENAI_INSTRUCTIONS = "";
    static string ARCHIVE_FOLDER = "";

    private static ILogger logger = LogFactory.CreateLogger<Program>();

    static SIPTransport sipTransport = null;

    private static async Task Main(string[] args)
    {
        var loggerFactory = LoggerFactory.Create(
            builder => builder
                        // add console as logging target
                        .AddConsole()
                        // add debug output as logging target
                        //.AddDebug()
                        // set minimum level to log
                        .SetMinimumLevel(LogLevel.Information)
        );
        LogFactory.Set(loggerFactory);
        DoConfig(false);


        sipTransport = new SIPTransport();

        Thread t = new Thread(AcceptCalls);
        t.Start();
        Thread.Sleep(1000);
        Register();

        while (true)
        {
            Thread.Sleep(100);
        }
    }
    private static void DoConfig(bool reset)
    {
        var cm = new ConfigManager()
            .AtFolder(Constants.basePath)
            .Load();

        SIP_SERVER = cm.GetCfgValue("SIP_SERVER", Constants.DEFAULT_SIP_SERVER, "input your SIP server IP address (example: 192.168.1.234 )", reset);
        SIP_USERNAME = cm.GetCfgValue("SIP_USERNAME", Constants.DEFAULT_SIP_USERNAME, "input your SIP username (example: 3 )", reset);
        SIP_PASSWORD = cm.GetCfgValue("SIP_PASSWORD", Constants.DEFAULT_SIP_PASSWORD, "input your SIP password", reset);
        OPENAI_API_KEY = cm.GetCfgValue("OPENAI_API_KEY", Constants.DEFAULT_OPENAI_API_KEY, "input your OpenAI API key", reset);
        OPENAI_MODEL = cm.GetCfgValue("OPENAI_MODEL", Constants.DEFAULT_OPENAI_MODEL, "input the OpenAI model to use", reset);
        OPENAI_INSTRUCTIONS = cm.GetCfgValue("OPENAI_INSTRUCTIONS", Constants.DEFAULT_OPENAI_INSTRUCTIONS, "input the instructions for the OpenAI assistant", reset);
        ARCHIVE_FOLDER = cm.GetCfgValue("ARCHIVE_FOLDER", Constants.DEFAULT_ARCHIVE_FOLDER, "input your archive folder path ( example: C:\\calls )", reset);
    }
    private static void Register()
    {
        int EXPIRY = 120;
        var regUserAgent = new SIPRegistrationUserAgent(sipTransport, SIP_USERNAME, SIP_PASSWORD, SIP_SERVER, EXPIRY);
        regUserAgent.RegistrationFailed += (SIPURI arg1, SIPResponse arg2, string arg3) => logger.LogError($"{arg1.ToString()}: {arg3}");
        regUserAgent.RegistrationTemporaryFailure += (SIPURI arg1, SIPResponse arg2, string arg3) => logger.LogWarning($"{arg1.ToString()}: {arg3}");
        regUserAgent.RegistrationRemoved += (SIPURI arg1, SIPResponse arg2) => logger.LogWarning($"{arg1.ToString()} registration failed.");
        regUserAgent.RegistrationSuccessful += (SIPURI arg1, SIPResponse arg2) => logger.LogInformation($"{arg1.ToString()} registration succeeded.");
        regUserAgent.Start();
    }
    private static void AcceptCalls()
    {
        //var sipTransport = new SIPTransport();
        sipTransport.AddSIPChannel(new SIPUDPChannel(new IPEndPoint(IPAddress.Any, 5060)));
        var userAgent = new SIPUserAgent(sipTransport, null, true);

        userAgent.ClientCallRinging += (ISIPClientUserAgent uac, SIPSorcery.SIP.SIPResponse sipResponse) =>
        {
            logger.LogDebug("ringing!");
        };
        userAgent.ClientCallTrying += (ISIPClientUserAgent uac, SIPSorcery.SIP.SIPResponse sipResponse) =>
        {
            logger.LogDebug("trying!");
        };
        userAgent.ClientCallFailed += (ISIPClientUserAgent uac, string errorMessage, SIPSorcery.SIP.SIPResponse sipResponse) =>
        {
            logger.LogDebug($"failed! {errorMessage}");
        };
        userAgent.ClientCallAnswered += (ISIPClientUserAgent uac, SIPSorcery.SIP.SIPResponse sipResponse) =>
        {
            logger.LogDebug("answered!");
        };


        List<PhoneCall> sessions = new List<PhoneCall>();

        userAgent.OnIncomingCall += async (ua, req) =>
        {
            logger.LogInformation($"Incoming call from {req.RemoteSIPEndPoint}.");
            var uas = userAgent.AcceptCall(req);

            var p = new AudioEncoder(true);

            //WindowsAudioEndPoint audioEP = new WindowsAudioEndPoint(p);

            MyAudioEndPoint audioEP = new MyAudioEndPoint(p);

            VoIPMediaSession voipMediaSession = new VoIPMediaSession(audioEP.ToMediaEndPoints());
            voipMediaSession.AcceptRtpFromAny = false;

            var mysession = new PhoneCall() { enc = p, userAgent = ua, uas = uas, voipMediaSession = voipMediaSession, winAudioEP = audioEP };

            sessions.Add(mysession);

            Thread t = new Thread(HandlePhoneCall);
            t.Name = "Call Handler";
            t.Start(mysession);
        };

        while (true)
        {
            Thread.Sleep(100);
        }

        sipTransport.Shutdown();
    }

    private static void HandlePhoneCall(object j)
    {
        DateTime callInitiated = DateTime.Now;
        PhoneCall session = (PhoneCall)j;
        session.OnConversationItemClosed += Session_OnConversationItemClosed;
        try
        {
            var task = HandlePhoneCall(session, session.ctsQuitter);
            task.ConfigureAwait(false);
            task.Wait(session.ctsQuitter.Token);
        }
        catch (OperationCanceledException oce) { }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Exception");
        }
        session.Archive(ARCHIVE_FOLDER, callInitiated);
        session.OnConversationItemClosed -= Session_OnConversationItemClosed;
    }

    private static void Session_OnConversationItemClosed(ConversationItem item)
    {
        logger.LogInformation(item.ToString());
    }

    private static async Task<RealtimeConversationSession?> NewAssistantAsync(CancellationTokenSource ctsQuitter)
    {
        ApiKeyCredential akc = new ApiKeyCredential(OPENAI_API_KEY);
        var client = new RealtimeConversationClient(OPENAI_MODEL, akc);

        var opt = new ConversationSessionOptions();
        opt.InputAudioFormat = ConversationAudioFormat.Pcm16;
        opt.OutputAudioFormat = ConversationAudioFormat.Pcm16;
        opt.Instructions = OPENAI_INSTRUCTIONS;
        // if InputTranscriptionOptionsis null then there won't be any ConversationInputTranscriptionFinishedUpdate updates
        opt.InputTranscriptionOptions = new ConversationInputTranscriptionOptions()
        {
            Model = ConversationTranscriptionModel.Whisper1
        };
        var conversation = await client.StartConversationSessionAsync(ctsQuitter.Token);
        conversation.ConfigureSession(opt, ctsQuitter.Token);
        conversation.StartResponse(ctsQuitter.Token);
        return conversation;
    }
    private static async Task HandlePhoneCall(PhoneCall session, CancellationTokenSource ctsQuitter)
    {
        if (Intercept(session))
        {
            await HandlePhoneCall2(session, ctsQuitter);
        }
    }
    private static async Task HandlePhoneCall2(PhoneCall session, CancellationTokenSource ctsQuitter)
    {

        using RealtimeConversationSession? conversation = await NewAssistantAsync(ctsQuitter);

        AudioPlayer plr_toCaller = new AudioPlayer(ctsQuitter.Token, 8000, "plr_toCaller");
        plr_toCaller.OnAudioPlayback += (byte[] samples) =>
        {
            if (session.voipMediaSession.AudioStreamList[0].DestinationEndPoint != null)
            {
                session.AssistantAudio.AddRange(samples);
                session.winAudioEP.SendPCMAudio(samples);
            }
        };
        AudioPlayer plr_toAI = new AudioPlayer(ctsQuitter.Token, 8000, "plr_toAI");
        plr_toAI.OnAudioPlayback += async (byte[] samples) =>
        {
            try
            {
                session.CallerAudio.AddRange(samples);
                var PCMSample2 = samples.ResamplePCM(8000, 24000);
                using MemoryStream ms = new MemoryStream(PCMSample2);
                await conversation.SendInputAudioAsync(ms, ctsQuitter.Token);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Exception");
            }
        };
        AudioMixer mixer = new AudioMixer(ctsQuitter.Token, 8000, "mixer", plr_toCaller, plr_toAI);
        mixer.OnMixedAudioPlayback += (byte[] samples) => { session.Audio.AddRange(samples); };
        plr_toCaller.Run();
        plr_toAI.Run();
        mixer.Run();


        ManualResetEvent mre = new ManualResetEvent(false);


        bool streamingIn = true;
        bool converTest1 = true;



        session.uas.NoRingTimeout += (ISIPServerUserAgent uas) => { throw new NotImplementedException(); };
        session.uas.OnDialogueCreated += (SIPDialogue obj) =>
        {
            session.CallerName = obj.RemoteUserField.Name;
            session.CallerNumber = obj.RemoteUserField.URI.User;
            logger.LogInformation($"dialog created for: {obj.RemoteUserField.Name} - {obj.RemoteUserField.URI.User}");
        };
        session.uas.CallCancelled += (ua, req) => { throw new NotImplementedException(); };
        session.voipMediaSession.OnRtcpBye += (string byeMsg) => { logger.LogDebug(byeMsg); };
        session.voipMediaSession.OnRtpClosed += (string closedMsg) =>
        {
            logger.LogInformation($"RTP Closed: {closedMsg}");
            ctsQuitter.Cancel();
        };
        session.voipMediaSession.OnTimeout += (SDPMediaTypesEnum smte) => { logger.LogDebug(smte.ToString()); };

        session.voipMediaSession.OnStarted += () =>
        {
            logger.LogDebug("media session started");

            new Thread(() =>
            {
                Thread.Sleep(100);
                byte[] blank = new byte[160];
                session.voipMediaSession.AudioStream.SendAudio((uint)blank.Length, blank);//without this OnPCMAudioFromRTP data seems to be nonsensical, something about encoding maybe?
            }).Start();
            session.winAudioEP.OnPCMAudioFromRTP += async (byte[] PCMSample) =>
            {
                if (!streamingIn && !converTest1)
                {
                    plr_toAI.Enqueue(PCMSample);
                }
            };
            mre.Set();
        };


        var res = await session.userAgent.Answer(session.uas, session.voipMediaSession);

        mre.WaitOne();
        while (!ctsQuitter.IsCancellationRequested)
        {
            Thread.Sleep(100);
            await foreach (var item in conversation.ReceiveUpdatesAsync(ctsQuitter.Token))
            {
                var typNam = item.GetType().Name;
                if (item is ConversationItemStreamingPartDeltaUpdate)
                {
                    var _item = item as ConversationItemStreamingPartDeltaUpdate;
                    if (_item.AudioBytes != null)
                    {
                        var audioBuf = _item.AudioBytes.ToArray();
                        var audioBuf2 = audioBuf.ResamplePCM(24000, 8000);
                        plr_toCaller.Enqueue(audioBuf2);
                    }
                }
                else if (item is ConversationItemStreamingStartedUpdate)
                {
                    logger.LogDebug(typNam);
                    streamingIn = true;

                }
                else if (item is ConversationItemStreamingFinishedUpdate)
                {
                    logger.LogDebug(typNam);
                    var _item = item as ConversationItemStreamingFinishedUpdate;
                    logger.LogDebug($"OI: {_item.OutputIndex} E: {_item.EventId} I: {_item.ItemId} RID: {_item.ResponseId}");
                    var tItem = session.UnsortedTranscript.FirstOrDefault(k => k.Id == _item.ItemId);
                    tItem.Transcript = _item.MessageContentParts.PartsToString();
                    session.FinishConversationItem(_item.ItemId);
                    streamingIn = false;
                }
                else if (item is ConversationItemStreamingAudioTranscriptionFinishedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationItemStreamingAudioTranscriptionFinishedUpdate;
                }
                else if (item is ConversationItemCreatedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationItemCreatedUpdate;

                    session.UnsortedTranscript.Add(new ConversationItem()
                    {
                        Party = _item.MessageRole,
                        Created = DateTime.Now,
                        Id = _item.ItemId,
                        PrevId = _item.PreviousItemId,
                    });
                    logger.LogDebug($"K: {_item.Kind} MR: {_item.MessageRole} PI: {_item.PreviousItemId} E: {_item.EventId} I: {_item.ItemId}");
                }
                else if (item is ConversationRateLimitsUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationRateLimitsUpdate;
                    var tokens = _item.AllDetails.First(k => k.Name == "tokens");
                    var requests = _item.AllDetails.First(k => k.Name == "requests");
                    logger.LogDebug($"Requests: {requests.RemainingCount:N0} / {requests.MaximumCount:N0} Reset: {requests.TimeUntilReset.Humanize()},  Tokens: {tokens.RemainingCount:N0} / {tokens.MaximumCount:N0} Reset: {tokens.TimeUntilReset.Humanize()}");
                }
                else if (item is ConversationSessionStartedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationSessionStartedUpdate;
                }
                else if (item is ConversationSessionConfiguredUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationSessionConfiguredUpdate;
                }
                else if (item is ConversationInputTranscriptionFinishedUpdate)
                {
                    //this is the caller's side of the transcription
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationInputTranscriptionFinishedUpdate;
                    logger.LogDebug($"CI: {_item.ContentIndex} E: {_item.EventId} I: {_item.ItemId}");
                    var tItem = session.UnsortedTranscript.FirstOrDefault(k => k.Id == _item.ItemId);
                    tItem.Transcript = _item.Transcript.Trim();
                    session.FinishConversationItem(_item.ItemId);
                }
                else if (item is ConversationInputSpeechStartedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationInputSpeechStartedUpdate;
                }
                else if (item is ConversationInputSpeechFinishedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationInputSpeechFinishedUpdate;
                }
                else if (item is ConversationInputAudioCommittedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationInputAudioCommittedUpdate;
                }
                else if (item is ConversationResponseStartedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationResponseStartedUpdate;
                }
                else if (item is ConversationItemStreamingPartFinishedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationItemStreamingPartFinishedUpdate;
                }
                else if (item is ConversationInputTranscriptionFailedUpdate)
                {
                    logger.LogDebug($"{typNam}");
                    var _item = item as ConversationInputTranscriptionFailedUpdate;
                    logger.LogDebug(_item.ToJson());
                }
                else if (item is ConversationItemStreamingAudioFinishedUpdate)
                {
                    logger.LogDebug(typNam);
                    var _item = item as ConversationItemStreamingAudioFinishedUpdate;
                }
                else if (item is ConversationResponseFinishedUpdate)
                {
                    logger.LogDebug(typNam);
                    var _item = item as ConversationResponseFinishedUpdate;
                    if (_item.Status.HasValue && _item.Status.Value == ConversationStatus.Failed)
                    {
                        var hasAdd = (_item.StatusDetails != null && _item.StatusDetails.SerializedAdditionalRawData != null && _item.StatusDetails.SerializedAdditionalRawData.Count > 0);

                        if (hasAdd)
                        {
                            foreach (var g in _item.StatusDetails.SerializedAdditionalRawData)
                            {
                                if (g.Value is BinaryData)
                                {
                                    BinaryData t = g.Value as BinaryData;
                                    if (t != null)
                                    {
                                        logger.LogDebug($"{g.Key}: {t.ToString()}");
                                    }
                                }
                            }
                        }
                    }
                    converTest1 = false;
                }
                else
                {
                    logger.LogWarning("unhandled: " + typNam);
                }
            }
        }
        session.uas.Hangup(session.uas.IsHungup);
    }
    static bool Intercept(PhoneCall call)
    {
        bool cancelled = false;
        var from = call.uas.ClientTransaction.TransactionRequestFrom;
        logger.LogInformation($"Call From {from.Fmt()}");
        logger.LogInformation($"Press ESC to ignore call, any other key to answer it");

        void onCallCancelled(ISIPServerUserAgent uas, SIPRequest req)
        {
            call.uas.CallCancelled -= onCallCancelled;
            logger.LogInformation($"Call From {from.Fmt()} cancelled");
            cancelled = true;
        }
        call.uas.CallCancelled += onCallCancelled;

        //flush input buffer
        while (Console.KeyAvailable)
        {
            ConsoleKeyInfo key = Console.ReadKey(true);
        }
        while (true)
        {
            if (cancelled)
            {
                return false;
            }
            if (Console.KeyAvailable)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);
                switch (key.Key)
                {
                    case ConsoleKey.Escape:
                        logger.LogInformation("Ignoring Call");
                        return false;
                    default:
                        logger.LogInformation("Answering Call");
                        return true;
                }
            }
            Thread.Sleep(100);
        }
    }
}