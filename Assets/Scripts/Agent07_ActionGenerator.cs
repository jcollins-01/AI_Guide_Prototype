using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

public class Agent07_ActionGenerator : GuideAgentBase
{
    private const string RealtimeUrl = "wss://api.openai.com/v1/realtime?model=gpt-realtime-2";
    private const int SampleRate = 24000;

    [Header("Realtime Audio & Voice Settings")]
    [SerializeField] private AudioSource outputAudioSource;
    [SerializeField] private string voiceName = "alloy";
    [SerializeField] private bool autoConnectOnInit = true;

    private ClientWebSocket _webSocket;
    private CancellationTokenSource _cts;
    private bool _isConnected;

    // Mic state
    private AudioClip _micClip;
    private string _micDevice;
    private int _lastMicPos;
    private int _totalSamplesSent;
    private bool _isRecording;

    // Playback queue
    private readonly ConcurrentQueue<float[]> _playbackQueue = new ConcurrentQueue<float[]>();
    private readonly StringBuilder _assistantTextBuffer = new StringBuilder();

    public bool IsConnected => _isConnected;
    public bool IsRecording => _isRecording;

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

        if (autoConnectOnInit && !string.IsNullOrWhiteSpace(OpenAIApiKey))
        {
            await ConnectRealtimeAsync();
        }

        Debug.Log("[ActionGenerator] Action Generator initialized");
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
    }

    public async Task ConnectRealtimeAsync()
    {
        if (_isConnected) return;

        if (string.IsNullOrWhiteSpace(OpenAIApiKey))
        {
            Debug.LogError("[ActionGenerator] Cannot connect: OpenAiApiKey is missing from config.");
            return;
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
            await SendSessionUpdateAsync(startingInstructions);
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

        //await SendJsonAsync(sessionUpdate);
        await GuideAgentHelpers.SendJsonAsync(_webSocket, sessionUpdate, _cts.Token);
    }

    /// <summary>
    /// Called when AIGuide initiates a user query so Agent 7 begins listening.
    /// </summary>
    public async Task StartUserQueryListeningAsync()
    {
        if (!_isConnected)
        {
            await ConnectRealtimeAsync();
            if (!_isConnected) return;
        }

        if (string.IsNullOrEmpty(_micDevice)) return;

        StopPlayback();
        //await SendJsonAsync(new { type = "input_audio_buffer.clear" });
        await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.clear" }, _cts.Token);

        _lastMicPos = 0;
        _totalSamplesSent = 0;
        _isRecording = true;
        _micClip = Microphone.Start(_micDevice, true, 20, SampleRate);
        Debug.Log("[ActionGenerator] Started listening to user query.");
    }

    /// <summary>
    /// Called when AIGuide finishes capturing user speech so Agent 7 commits audio and requests a response.
    /// </summary>
    public async Task StopUserQueryAndRespondAsync()
    {
        if (!_isRecording) return;

        await StreamMicrophoneChunkAsync();
        _isRecording = false;

        if (!string.IsNullOrEmpty(_micDevice) && Microphone.IsRecording(_micDevice))
        {
            Microphone.End(_micDevice);
        }

        if (_totalSamplesSent > 0 && _isConnected)
        {
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.commit" }, _cts.Token);
            await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "response.create" }, _cts.Token);
            //await SendJsonAsync(new { type = "input_audio_buffer.commit" });
            //await SendJsonAsync(new { type = "response.create" });
            Debug.Log($"[ActionGenerator] Committed {_totalSamplesSent} samples and requested response.");
        }

        _totalSamplesSent = 0;
        _lastMicPos = 0;
    }

    public override async Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);

        if (!_isConnected)
        {
            await ConnectRealtimeAsync();
            if (!_isConnected) return;
        }

        // If a text query is passed directly from AIGuide/Master rather than mic audio
        if (!string.IsNullOrWhiteSpace(query) && !_isRecording)
        {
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
            //await SendJsonAsync(textItem);
            //await SendJsonAsync(new { type = "response.create" });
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

        _totalSamplesSent += samples.Length;
        byte[] pcm16 = GuideAgentHelpers.ConvertFloatsToPcm16(samples);
        //byte[] pcm16 = ConvertFloatsToPcm16(samples);
        string base64Audio = Convert.ToBase64String(pcm16);

        await GuideAgentHelpers.SendJsonAsync(_webSocket, new { type = "input_audio_buffer.append", audio = base64Audio }, _cts.Token);
        //await SendJsonAsync(new { type = "input_audio_buffer.append", audio = base64Audio });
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
                }
                break;

            case "response.created":
                _assistantTextBuffer.Clear();
                break;

            case "response.output_audio.delta":
                string base64Audio = (string)obj["delta"];
                if (!string.IsNullOrEmpty(base64Audio))
                {
                    byte[] pcm = Convert.FromBase64String(base64Audio);
                    _playbackQueue.Enqueue(GuideAgentHelpers.ConvertPcm16ToFloats(pcm));
                    //_playbackQueue.Enqueue(ConvertPcm16ToFloats(pcm));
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
                string fullReply = _assistantTextBuffer.ToString().Trim();
                if (!string.IsNullOrEmpty(fullReply))
                {
                    Debug.Log($"[ActionGenerator] Response: {fullReply}");
                    WriteSharedNote("last_action_generator_response", fullReply);
                }
                break;

            case "error":
                Debug.LogError($"[ActionGenerator] Realtime API error: {json}");
                break;
        }
    }

    /*private async Task SendJsonAsync(object payload)
    {
        if (_webSocket == null || _webSocket.State != WebSocketState.Open) return;
        string json = JsonConvert.SerializeObject(payload);
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await _webSocket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
    }*/

    public void StopPlayback()
    {
        if (outputAudioSource != null && outputAudioSource.isPlaying)
        {
            outputAudioSource.Stop();
        }
        while (_playbackQueue.TryDequeue(out _)) { }
    }

    /*private static byte[] ConvertFloatsToPcm16(float[] samples)
    {
        byte[] bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            float clamped = Mathf.Clamp(samples[i], -1f, 1f);
            short val = (short)(clamped * 32767f);
            bytes[i * 2] = (byte)(val & 0xff);
            bytes[i * 2 + 1] = (byte)((val >> 8) & 0xff);
        }
        return bytes;
    }

    private static float[] ConvertPcm16ToFloats(byte[] pcmBytes)
    {
        int sampleCount = pcmBytes.Length / 2;
        float[] floats = new float[sampleCount];
        for (int i = 0; i < sampleCount; i++)
        {
            short val = BitConverter.ToInt16(pcmBytes, i * 2);
            floats[i] = val / 32768f;
        }
        return floats;
    }*/

    private void OnDestroy()
    {
        _isRecording = false;
        if (!string.IsNullOrEmpty(_micDevice) && Microphone.IsRecording(_micDevice))
        {
            Microphone.End(_micDevice);
        }
        _cts?.Cancel();
        _webSocket?.Dispose();
    }
}