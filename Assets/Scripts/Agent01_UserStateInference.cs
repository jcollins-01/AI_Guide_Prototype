using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

[Serializable]
public class UserStateInferenceOutput
{
    public string activityOrAction;
    public string cognitiveState;
    public string visualPerspective;
    public string confidence;
    public string briefRationale;
    public float sourceTimestamp;

    public string ToStructuredText()
    {
        return
            $"USER_STATE_INFERENCE [t={sourceTimestamp:F2}s | confidence={confidence}]\n" +
            $"Activity/Action: {activityOrAction}\n" +
            $"Cognitive State: {cognitiveState}\n" +
            $"Visual Perspective: {visualPerspective}\n" +
            $"Rationale: {briefRationale}";
    }
}

public class Agent01_UserStateInference : GuideAgentBase
{
    private const string ChatCompletionsUrl = "https://api.openai.com/v1/chat/completions";

    private static readonly HttpClient SharedHttpClient = new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    [Header("State Source & Inference Settings")]
    [SerializeField] private UniversalStateAlignment stateAlignment;
    [SerializeField] private string modelName = "gpt-4o-mini";
    [SerializeField] private float movementWindowSeconds = 8f;
    [SerializeField] private int maxDialogueTurns = 6;
    [SerializeField] private bool refreshAlignmentOnInfer = false;
    [SerializeField] private bool broadcastInferenceToAgents = true;
    [SerializeField] private GuideAgentSlot? targetAgentSlot = null; // null = broadcast to all agents

    [Header("Blackboard Keys")]
    [SerializeField] private string summaryNoteKey = "user_state_inference";
    [SerializeField] private string jsonNoteKey = "user_state_inference_json";

    public UserStateInferenceOutput LatestInference { get; private set; }
    public string LatestInferenceText { get; private set; } = string.Empty;
    public bool IsInferring { get; private set; }

    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.UserStateInference);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 1 (UserStateInference)");
        startingInstructions =
            "You are a silent internal user-state inference module for a blind/low-vision VR guide system. " +
            "You NEVER speak to the user. Given ONLY movement, gaze, and speech/query telemetry, infer:\n" +
            "1. activityOrAction: what the user is currently doing (e.g., searching, stalled/stuck, reaching to grab, walking deliberately, inspecting).\n" +
            "2. cognitiveState: likely affect/cognition (e.g., confused, frustrated, tired, focused, pleased, uncertain).\n" +
            "3. visualPerspective: what the user's head/gaze is oriented toward or likely to perceive next (use only gaze raycast/direction/distance cues; do not invent scene objects).\n" +
            "4. confidence: low, medium, or high.\n" +
            "5. briefRationale: one short sentence citing the movement, gaze, or query signals.";
    }

    protected override void OnAgentInitialized()
    {
        ResolveAlignment();
    }

    public override void ReceiveSharedState(SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        if (blackboard != null && blackboard.latestAlignedFrame != null && stateAlignment == null)
        {
            ResolveAlignment();
        }
    }

    /// <summary>
    /// Internal state-inference entry point. Does NOT expect a direct user query;
    /// pulls only movement, gaze, and speech/query data from UniversalStateAlignment.
    /// </summary>
    public async Task<UserStateInferenceOutput> InferUserStateAsync(bool refreshFrame = false)
    {
        if (IsInferring) return LatestInference;

        ResolveAlignment();
        if (stateAlignment == null)
        {
            Debug.LogWarning("[UserStateInference] UniversalStateAlignment not found.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(OpenAIApiKey))
        {
            Debug.LogError("[UserStateInference] Missing OpenAIApiKey from shared config.");
            return null;
        }

        IsInferring = true;
        try
        {
            AlignedStateFrame frame = stateAlignment.GetLatestFrame(refreshFrame || refreshAlignmentOnInfer);
            if (frame == null)
            {
                Debug.LogWarning("[UserStateInference] No AlignedStateFrame available.");
                return null;
            }

            List<MovementHistoryPoint> history = stateAlignment.GetMovementHistory(movementWindowSeconds);
            float pathLength = stateAlignment.GetPathLength(movementWindowSeconds, useBody: true);
            string telemetryPayload = BuildUserOnlyPayload(frame, history, pathLength);

            string rawJson = await RequestStructuredInferenceAsync(telemetryPayload);
            if (string.IsNullOrWhiteSpace(rawJson)) return null;

            UserStateInferenceOutput parsed = JsonConvert.DeserializeObject<UserStateInferenceOutput>(rawJson);
            if (parsed == null) return null;

            parsed.sourceTimestamp = frame.alignedTimestamp;
            LatestInference = parsed;
            LatestInferenceText = parsed.ToStructuredText();

            WriteSharedNote(summaryNoteKey, LatestInferenceText);
            if (Master != null)
            {
                Master.Blackboard.SetNote(jsonNoteKey, JsonConvert.SerializeObject(parsed));
            }

            if (broadcastInferenceToAgents)
            {
                SendToAgent(targetAgentSlot, summaryNoteKey, LatestInferenceText);
            }

            return parsed;
        }
        catch (Exception ex)
        {
            Debug.LogError($"[UserStateInference] Inference failed: {ex.Message}");
            return null;
        }
        finally
        {
            IsInferring = false;
        }
    }

    // Deliberately excludes frame.objects, frame.encounteredObjectIds, and frame.queryVisualSpatialSnapshot
    private string BuildUserOnlyPayload(AlignedStateFrame frame, List<MovementHistoryPoint> history, float pathLength)
    {
        List<string> recentDialogue = new List<string>();
        if (frame.dialogueHistory != null && frame.dialogueHistory.Count > 0)
        {
            int start = Math.Max(0, frame.dialogueHistory.Count - maxDialogueTurns);
            for (int i = start; i < frame.dialogueHistory.Count; i++)
            {
                recentDialogue.Add(frame.dialogueHistory[i]);
            }
        }

        var compactHistory = new List<object>();
        if (history != null)
        {
            int step = Math.Max(1, history.Count / 12);
            for (int i = 0; i < history.Count; i += step)
            {
                MovementHistoryPoint p = history[i];
                compactHistory.Add(new
                {
                    t = Math.Round(p.timestamp, 2),
                    headSpeed = Math.Round(p.headSpeed, 2),
                    bodySpeed = Math.Round(p.bodySpeed, 2),
                    rightHand = RoundVec(p.rightHandPosition),
                    leftHand = RoundVec(p.leftHandPosition)
                });
            }
        }

        var payload = new
        {
            alignedTimestamp = Math.Round(frame.alignedTimestamp, 2),
            movementWindowSeconds,
            pathLengthMeters = Math.Round(pathLength, 2),
            poses = new
            {
                headSpeed = Math.Round(frame.head.velocity.magnitude, 2),
                bodySpeed = Math.Round(frame.body.velocity.magnitude, 2),
                headPos = RoundVec(frame.head.position),
                bodyPos = RoundVec(frame.body.position),
                leftHandPos = RoundVec(frame.leftHand.position),
                rightHandPos = RoundVec(frame.rightHand.position)
            },
            gaze = new
            {
                hasRaycastHit = frame.gaze.hasRaycastHit,
                hitObjectName = frame.gaze.hitObjectName,
                hitDistance = Math.Round(frame.gaze.hitDistance, 2),
                direction = RoundVec(frame.gaze.direction)
            },
            speech = new
            {
                currentQuery = frame.currentQuery,
                previousQuery = frame.previousQuery,
                hasSpokenBefore = frame.hasSpokenBefore,
                isRecentQuery = frame.isRecentQuery,
                secondsSinceLastSpoke = Math.Round(frame.secondsSinceLastSpoke, 2),
                recentDialogue
            },
            movementSamples = compactHistory
        };

        return JsonConvert.SerializeObject(payload);
    }

    private async Task<string> RequestStructuredInferenceAsync(string telemetryPayload)
    {
        string systemPrompt = string.IsNullOrWhiteSpace(startingInstructions)
            ? "Infer activityOrAction, cognitiveState, visualPerspective, confidence, and briefRationale from user telemetry."
            : startingInstructions;

        var requestBody = new
        {
            model = modelName,
            temperature = 0.2f,
            messages = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = telemetryPayload }
            },
            response_format = new
            {
                type = "json_schema",
                json_schema = new
                {
                    name = "user_state_inference",
                    strict = true,
                    schema = new
                    {
                        type = "object",
                        additionalProperties = false,
                        required = new[]
                        {
                            "activityOrAction",
                            "cognitiveState",
                            "visualPerspective",
                            "confidence",
                            "briefRationale"
                        },
                        properties = new
                        {
                            activityOrAction = new { type = "string" },
                            cognitiveState = new { type = "string" },
                            visualPerspective = new { type = "string" },
                            confidence = new { type = "string", @enum = new[] { "low", "medium", "high" } },
                            briefRationale = new { type = "string" }
                        }
                    }
                }
            }
        };

        string jsonBody = JsonConvert.SerializeObject(requestBody);
        using (var req = new HttpRequestMessage(HttpMethod.Post, ChatCompletionsUrl))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", OpenAIApiKey);
            req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            using (HttpResponseMessage resp = await SharedHttpClient.SendAsync(req))
            {
                string respText = await resp.Content.ReadAsStringAsync();
                if (!resp.IsSuccessStatusCode)
                {
                    Debug.LogError($"[UserStateInference] HTTP {(int)resp.StatusCode}: {respText}");
                    return null;
                }

                JObject root = JObject.Parse(respText);
                return (string)root["choices"]?[0]?["message"]?["content"];
            }
        }
    }

    private void ResolveAlignment()
    {
        if (stateAlignment == null)
        {
            stateAlignment = CurrentBlackboard?.latestAlignedFrame != null
                ? UniversalStateAlignment.Instance
                : (UniversalStateAlignment.Instance != null
                    ? UniversalStateAlignment.Instance
                    : FindObjectOfType<UniversalStateAlignment>());
        }
    }

    private static object RoundVec(Vector3 v)
    {
        return new
        {
            x = Math.Round(v.x, 2),
            y = Math.Round(v.y, 2),
            z = Math.Round(v.z, 2)
        };
    }
}