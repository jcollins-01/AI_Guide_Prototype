using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;

public class Agent07_ActionGenerator : GuideAgentBase
{
    // External script
    SwitchTools switchTools;
    OpenAIQueries guidancePolicies;
    
    private const string RealtimeUrl = "wss://api.openai.com/v1/realtime?model=gpt-realtime-2";
    private const int SampleRate = 24000;

    [Header("Realtime Audio & Voice Settings")]
    [SerializeField] private AudioSource outputAudioSource;
    [SerializeField] private string voiceName = "alloy";
    [SerializeField] private bool autoConnectOnInit = true;

    [Header("Manual Turn / Silence Auto-Stop")]
    [SerializeField] private float silenceThresholdSeconds = 2.5f;
    [SerializeField] private float voiceVolumeThreshold = 0.05f;
    [SerializeField] private float playbackEchoGateThreshold = 0.15f;

    public event Action OnAutoStopRecording;

    private ClientWebSocket _webSocket;
    private CancellationTokenSource _cts;
    private bool _isConnected;
    private bool _isResponseActive;

    // Mic state
    private AudioClip _micClip;
    private string _micDevice;
    private int _lastMicPos;
    private int _totalSamplesSent;
    private bool _isRecording;
    private bool _hasSpoken;
    private float _silenceTimer;
    private bool _isCommittingTurn;

    // Playback queue
    private readonly ConcurrentQueue<float[]> _playbackQueue = new ConcurrentQueue<float[]>();
    private readonly StringBuilder _assistantTextBuffer = new StringBuilder();

    public bool IsConnected => _isConnected;
    public bool IsRecording => _isRecording;
    public bool IsPlayingOutput => (outputAudioSource != null && outputAudioSource.isPlaying) || !_playbackQueue.IsEmpty;

    // Instruction handling
    private string _activeInstructions;
    private const string DefaultBaseInstructions = "No specific instruction."; // matches the GuideAgentBase so we know when we need to switch it
    private bool _isSubscribedToGuideConfig;

    // Critical event for allowing other agents to quickly query universal state alignment for the query if they need it
    public event Action<string> OnUserTranscriptCompleted;

    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.ActionGenerator);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 7 (ActionGenerator)");
        startingInstructions = "You are the ActionGenerator guide agent for a blind or low-vision user in VR. " +
                               "Listen to the user's request and respond clearly, concisely, and naturally as a helpful guide." +
                               "End every message by saying you are a friendly, helpful guide named Giddy.";
    }

    protected override async void OnAgentInitialized()
    {
        if (switchTools == null) switchTools = FindObjectOfType<SwitchTools>();
        if (guidancePolicies == null) guidancePolicies = FindObjectOfType<OpenAIQueries>();

        if (switchTools == null || guidancePolicies == null)
            Debug.LogError("[ActionGenerator] Missing required components of Switch Tools or Guidance Policies (OpenAIQueries)");

        if (outputAudioSource == null)
        {
            GameObject guideModel = GameObject.Find("Human Model");
            if (guideModel != null)
            {
                outputAudioSource = guideModel.GetComponent<AudioSource>();
            }
            if (outputAudioSource == null)
            {
                outputAudioSource = gameObject.AddComponent<AudioSource>();
            }
        }

        if (Microphone.devices.Length > 0)
        {
            _micDevice = Microphone.devices[0];
        }
        else
        {
            Debug.LogWarning("[ActionGenerator] No microphone device detected.");
        }

        // ensure that we're ready to switch instructions in the future
        SubscribeToGuideConfigChanges();

        string effectiveInstructions = BuildAgent07Instructions();
        _activeInstructions = effectiveInstructions;

        if (autoConnectOnInit && !string.IsNullOrWhiteSpace(OpenAIApiKey))
        {
            await ConnectRealtimeAsync(effectiveInstructions);
        }

        Debug.Log("[ActionGenerator] Action Generator initialized");
    }

    // Critical section: building out the query instructions
    private string BuildAgent07Instructions()
    {
        string baseText = string.IsNullOrWhiteSpace(startingInstructions) ||
                          startingInstructions.Trim().TrimEnd('.').Equals(DefaultBaseInstructions, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : startingInstructions.Trim();

        string actionGeneratorRole =
            "You are the ActionGenerator guide agent for a blind or low-vision user in VR. " +
            "Listen to the user's request and respond clearly, concisely, and naturally as a helpful guide. " +
            "End every message by saying you are a friendly, helpful guide named Giddy.";

        switch (switchTools.activeGuideType)
        {
            case SwitchTools.GuideType.Baseline:
                Debug.Log("Using the baseline guide!");
                actionGeneratorRole = "You are Giddy, a " + guidancePolicies.role + ". You are a sighted guide for a blind player. " + guidancePolicies.contextClassification +
                   " THE NAVIGATION REGISTRY: Names and descriptions of objects in the scene. When following navigation or modification commands, use ONLY these names: " + guidancePolicies.objectClassifications +
                   guidancePolicies.queryClassifications + guidancePolicies.guideRules +
                   " IMPORTANT: When mentioning any object to a player in ANY of your responses, you must use its registry name so that the player can learn it."; // used to have + m_OpenAIQueriesScript.commandClassifications
                break;
            case SwitchTools.GuideType.ObjectDescription:
                Debug.Log("Using the object description guide!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                    $"The player is asking you about what an object looks like. {guidancePolicies.objectDescriptionGuideline}";
                break;
            case SwitchTools.GuideType.ObjectLocation:
                Debug.Log("Using the object location guide!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                    $"The player is asking you about where an object is. {guidancePolicies.objectLocationGuideline}";
                break;
            case SwitchTools.GuideType.SceneUnderstanding:
                Debug.Log("Using the scene understanding guide!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                    $"The player is asking you about what the scene around you both is like. {guidancePolicies.sceneUnderstandingGuideline}";
                break;
            case SwitchTools.GuideType.Navigation:
                Debug.Log("Using the navigation guide!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                    $"The player is asking you for information to help with navigating somewhere on their own. { guidancePolicies.spaceNavigationGuideline}";
                break;
            case SwitchTools.GuideType.ObjectGrabbing:
                Debug.Log("Using the object grabbing guide!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                    $"The player is asking you to help them grab an object."; // {m_OpenAIQueriesScript.grabbingObjectGuideline}";
                break;
            case SwitchTools.GuideType.SightedGuidance:
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.enhancedContextClassification}" +
                $"The player wants help moving to a specific object."; //THE NAVIGATION REGISTRY: {m_OpenAIQueriesScript.objectClassifications}";
                break;
            default:
                // Using the improved guide, but haven't set a specific intention yet
                Debug.Log("Providing only basic information/introduction to the guide session!");
                actionGeneratorRole = $"You are Giddy, a warm, friendly, but still professional sighted guide for a blind player. {guidancePolicies.contextClassification}";
                break;
        }

        return string.IsNullOrEmpty(baseText)
            ? actionGeneratorRole
            : $"{actionGeneratorRole}\n\nAdditional context: {baseText}";
    }

    private void SubscribeToGuideConfigChanges()
    {
        if (switchTools != null && !_isSubscribedToGuideConfig)
        {
            switchTools.OnGuideConfigurationChanged += HandleGuideConfigurationChanged;
            _isSubscribedToGuideConfig = true;
        }
    }

    private void HandleGuideConfigurationChanged()
    {
        _ = UpdateLivePromptAsync();
    }

    public async Task UpdateLivePromptAsync(string overrideInstructions = null, bool reevaluateActiveResponse = true)
    {
        if (!_isConnected || _webSocket?.State != WebSocketState.Open) return;

        // Refresh OpenAIQueries data if available before rebuilding
        if (overrideInstructions == null && guidancePolicies != null)
        {
            guidancePolicies.LoadRoomDescriptions();
            guidancePolicies.getGuideRole();
        }

        string nextInstructions = string.IsNullOrWhiteSpace(overrideInstructions)
            ? BuildAgent07Instructions()
            : overrideInstructions;

        _activeInstructions = nextInstructions;

        // Push updated instructions to the Realtime session
        var updateSession = new
        {
            type = "session.update",
            session = new
            {
                type = "realtime",
                instructions = _activeInstructions
            }
        };
        await GuideAgentHelpers.SendJsonAsync(_webSocket, updateSession, _cts.Token);

        // If mid-response, cancel, clear local playback, and optionally re-answer
        bool shouldRegenerate = false;
        if (_isResponseActive)
        {
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.cancel" }, _cts.Token);
            _isResponseActive = false;
            StopPlayback();
            shouldRegenerate = reevaluateActiveResponse;
        }

        if (shouldRegenerate)
        {
            var reevaluateItem = new
            {
                type = "conversation.item.create",
                item = new
                {
                    type = "message",
                    role = "system",
                    content = new[]
                    {
                    new
                    {
                        type = "input_text",
                        text = "System override: The active guidance rules have just been updated. Ignore your previous response if you started one, and immediately re-answer the user's last question using ONLY your new guidelines."
                    }
                }
                }
            };
            await GuideAgentHelpers.SendJsonAsync(_webSocket, reevaluateItem, _cts.Token);
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.create" }, _cts.Token);
        }

        Debug.Log("[ActionGenerator] Live prompt updated. Active instructions are now " + _activeInstructions);
    }

    // Helps track when we change the instructions based on the guidelines
    public async Task RefreshInstructionsAsync(string overrideInstructions = null)
    {
        _activeInstructions = string.IsNullOrWhiteSpace(overrideInstructions)
            ? BuildAgent07Instructions()
            : overrideInstructions;

        if (_isConnected && _webSocket?.State == WebSocketState.Open)
        {
            await SendSessionUpdateAsync(_activeInstructions);
        }
    }

    private void Update()
    {
        if (_isRecording && _isConnected)
        {
            _ = StreamMicrophoneChunkAsync();
        }

        if (outputAudioSource != null && !outputAudioSource.isPlaying && _playbackQueue.TryDequeue(out float[] nextChunk))
        {
            AudioClip clip = AudioClip.Create("RealtimeChunk", nextChunk.Length, 1, SampleRate, false);
            clip.SetData(nextChunk, 0);
            outputAudioSource.clip = clip;
            outputAudioSource.Play();
        }

        // Update how long the guide pauses for between turns
        CheckSilenceThreshold();
    }

    public async Task ConnectRealtimeAsync(string instructions = null)
    {
        if (_isConnected) return;

        if (string.IsNullOrWhiteSpace(OpenAIApiKey))
        {
            Debug.LogError("[ActionGenerator] Cannot connect: OpenAiApiKey is missing from config.");
            return;
        }

        // check if we have specific instructions as this agent
        if (!string.IsNullOrWhiteSpace(instructions))
        {
            _activeInstructions = instructions;
        }
        else if (string.IsNullOrWhiteSpace(_activeInstructions))
        {
            _activeInstructions = BuildAgent07Instructions();
        }

        _webSocket = new ClientWebSocket();
        _webSocket.Options.SetRequestHeader("Authorization", "Bearer " + OpenAIApiKey);
        _cts = new CancellationTokenSource();

        try
        {
            await _webSocket.ConnectAsync(new Uri(RealtimeUrl), _cts.Token);
            _isConnected = true;
            Debug.Log("[ActionGenerator] Connected to OpenAI Realtime API.");

            _ = ReceiveLoopAsync();
            await SendSessionUpdateAsync(_activeInstructions);
            Debug.Log("[ActionGenerator] My starting instructions are " + _activeInstructions);
        }
        catch (Exception ex)
        {
            _isConnected = false;
            Debug.LogError($"[ActionGenerator] Realtime connection failed: {ex.Message}");
        }
    }

    private async Task SendSessionUpdateAsync(string instructions)
    {
        var sessionUpdate = new
        {
            type = "session.update",
            session = new
            {
                type = "realtime",
                output_modalities = new[] { "audio" },
                instructions = instructions,
                audio = new
                {
                    input = new
                    {
                        format = new { type = "audio/pcm", rate = SampleRate },
                        turn_detection = (object)null, // Disable server VAD so playback/noise never interrupts
                        transcription = new { model = "whisper-1" }
                    },
                    output = new
                    {
                        format = new { type = "audio/pcm", rate = SampleRate },
                        voice = voiceName
                    }
                }
            }
        };

        await GuideAgentHelpers.SendJsonAsync(_webSocket, sessionUpdate, _cts.Token);
    }

    public async Task StartUserQueryListeningAsync()
    {
        if (!_isConnected)
        {
            await ConnectRealtimeAsync();
            if (!_isConnected) return;
        }

        if (string.IsNullOrEmpty(_micDevice)) return;

        StopPlayback();
        if (_isResponseActive)
        {
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.cancel" }, _cts.Token);
            _isResponseActive = false;
        }

        await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.clear" }, _cts.Token);

        _hasSpoken = false;
        _silenceTimer = 0f;
        _isCommittingTurn = false;
        _lastMicPos = 0;
        _totalSamplesSent = 0;
        _isRecording = true;
        _micClip = Microphone.Start(_micDevice, true, 20, SampleRate);
        Debug.Log("[ActionGenerator] Started listening to user query.");
    }

    public async Task StopUserQueryAndRespondAsync()
    {
        if (!_isRecording || _isCommittingTurn) return;
        _isCommittingTurn = true;

        try
        {
            await StreamMicrophoneChunkAsync();
            _isRecording = false;
            _hasSpoken = false;
            _silenceTimer = 0f;

            if (!string.IsNullOrEmpty(_micDevice) && Microphone.IsRecording(_micDevice))
            {
                Microphone.End(_micDevice);
            }

            if (_totalSamplesSent > 0 && _isConnected)
            {
                await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.commit" }, _cts.Token);
                await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.create" }, _cts.Token);
                Debug.Log($"[ActionGenerator] Committed {_totalSamplesSent} samples and requested response.");
            }
        }
        finally
        {
            _totalSamplesSent = 0;
            _lastMicPos = 0;
            _isCommittingTurn = false;
        }
    }

    public override async Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);

        if (!_isConnected)
        {
            await ConnectRealtimeAsync();
            if (!_isConnected) return;
        }

        if (!string.IsNullOrWhiteSpace(query) && !_isRecording)
        {
            StopPlayback();
            var textItem = new
            {
                type = "conversation.item.create",
                item = new
                {
                    type = "message",
                    role = "user",
                    content = new[] { new { type = "input_text", text = query } }
                }
            };

            await GuideAgentHelpers.SendJsonAsync(_webSocket, textItem, _cts.Token);
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.create" }, _cts.Token);
        }
    }

    private async Task StreamMicrophoneChunkAsync()
    {
        if (!_isRecording || !_isConnected || _micClip == null || string.IsNullOrEmpty(_micDevice))
            return;

        int currentPos = Microphone.GetPosition(_micDevice);
        if (currentPos < 0 || currentPos == _lastMicPos) return;

        float[] samples;
        if (currentPos > _lastMicPos)
        {
            samples = new float[currentPos - _lastMicPos];
            _micClip.GetData(samples, _lastMicPos);
        }
        else
        {
            int part1Len = _micClip.samples - _lastMicPos;
            samples = new float[part1Len + currentPos];
            float[] part1 = new float[part1Len];
            float[] part2 = new float[currentPos];
            _micClip.GetData(part1, _lastMicPos);
            _micClip.GetData(part2, 0);
            Array.Copy(part1, 0, samples, 0, part1Len);
            Array.Copy(part2, 0, samples, part1Len, currentPos);
        }

        _lastMicPos = currentPos;
        if (samples.Length == 0) return;

        float maxVol = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float abs = Mathf.Abs(samples[i]);
            if (abs > maxVol) maxVol = abs;
        }

        // Mute/zero mic frames during playback so guide audio cannot feed back into the turn
        if (IsPlayingOutput && maxVol < playbackEchoGateThreshold)
        {
            Array.Clear(samples, 0, samples.Length);
            maxVol = 0f;
        }

        UpdateSilenceAutoStop(samples, maxVol);

        _totalSamplesSent += samples.Length;
        byte[] pcm16 = GuideAgentHelpers.ConvertFloatsToPcm16(samples);
        string base64Audio = Convert.ToBase64String(pcm16);

        await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.append", audio = base64Audio }, _cts.Token);
    }

    private void UpdateSilenceAutoStop(float[] samples, float maxVol)
    {
        if (IsPlayingOutput || _isCommittingTurn) return;

        if (maxVol >= voiceVolumeThreshold)
        {
            _hasSpoken = true;
            _silenceTimer = 0f;
        }
        else if (_hasSpoken)
        {
            _silenceTimer += (float)samples.Length / SampleRate;
            if (_silenceTimer >= silenceThresholdSeconds)
            {
                _hasSpoken = false;
                _silenceTimer = 0f;
                OnAutoStopRecording?.Invoke();
                _ = StopUserQueryAndRespondAsync();
            }
        }
    }

    private async Task ReceiveLoopAsync()
    {
        byte[] buffer = new byte[64 * 1024];

        try
        {
            while (_webSocket != null && _webSocket.State == WebSocketState.Open && !_cts.IsCancellationRequested)
            {
                using (var ms = new MemoryStream())
                {
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), _cts.Token);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            _isConnected = false;
                            return;
                        }
                        ms.Write(buffer, 0, result.Count);
                    } while (!result.EndOfMessage);

                    string json = Encoding.UTF8.GetString(ms.ToArray());
                    HandleServerEvent(json);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Debug.LogError($"[ActionGenerator] ReceiveLoop error: {ex.Message}");
        }
        finally
        {
            _isConnected = false;
        }
    }

    private void HandleServerEvent(string json)
    {
        JObject obj = JObject.Parse(json);
        string eventType = (string)obj["type"];

        switch (eventType)
        {
            case "conversation.item.input_audio_transcription.completed":
                string transcript = (string)obj["transcript"];
                if (!string.IsNullOrWhiteSpace(transcript))
                {
                    Debug.Log($"[ActionGenerator] User said: {transcript}");
                    WriteSharedNote("last_user_transcript", transcript);
                    // SENSOR HOOK: Save transcript and update last-spoke timestamp
                    UserStateSensor.Instance?.RecordUserSpeech(transcript);
                    OnUserTranscriptCompleted?.Invoke(transcript); // Let the user state alignment know that we have the query
                }
                break;

            case "response.created":
                _isResponseActive = true;
                _assistantTextBuffer.Clear();
                break;

            case "response.output_audio.delta":
                string base64Audio = (string)obj["delta"];
                if (!string.IsNullOrEmpty(base64Audio))
                {
                    byte[] pcm = Convert.FromBase64String(base64Audio);
                    _playbackQueue.Enqueue(GuideAgentHelpers.ConvertPcm16ToFloats(pcm));
                }
                break;

            case "response.output_audio_transcript.delta":
            case "response.output_text.delta":
                string delta = (string)obj["delta"];
                if (!string.IsNullOrEmpty(delta))
                {
                    _assistantTextBuffer.Append(delta);
                }
                break;

            case "response.done":
                _isResponseActive = false;
                string fullReply = _assistantTextBuffer.ToString().Trim();
                if (!string.IsNullOrEmpty(fullReply))
                {
                    Debug.Log($"[ActionGenerator] Response: {fullReply}");
                    WriteSharedNote("last_action_generator_response", fullReply);
                }
                break;

            case "error":
                _isResponseActive = false;
                Debug.LogError($"[ActionGenerator] Realtime API error: {json}");
                break;
        }
    }

    public void StopPlayback()
    {
        if (outputAudioSource != null && outputAudioSource.isPlaying)
        {
            outputAudioSource.Stop();
        }
        while (_playbackQueue.TryDequeue(out _)) { }
    }

    private void CheckSilenceThreshold()
    {
        if (switchTools != null)
        {
            if (!Mathf.Approximately(switchTools.silenceThreshold, silenceThresholdSeconds)) // if the switch tools threshold is different
            {
                silenceThresholdSeconds = switchTools.silenceThreshold; // adjust our local threshold
            }
        }
    }

    private void OnDestroy()
    {
        if (switchTools != null && _isSubscribedToGuideConfig)
        {
            switchTools.OnGuideConfigurationChanged -= HandleGuideConfigurationChanged;
            _isSubscribedToGuideConfig = false;
        }

        _isRecording = false;
        if (!string.IsNullOrEmpty(_micDevice) && Microphone.IsRecording(_micDevice))
        {
            Microphone.End(_micDevice);
        }
        _cts?.Cancel();
        _webSocket?.Dispose();
    }
}