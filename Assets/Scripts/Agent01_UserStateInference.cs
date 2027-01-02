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

    // For tracking turns
    private int _activeTurnId = -1;

    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.UserStateInference);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 1 (UserStateInference)");

        startingInstructions = BuildDefaultInstructions();
    }

    public static string BuildDefaultInstructions()
    {
        return
            "You are a silent internal user-state inference module for a blind/low-vision VR guide system. " +
            "You NEVER speak to the user and NEVER receive direct user queries.\n\n" +
            "Examine ONLY the provided user movement, hand/head dynamics, gaze raycast cues, speech cadence/history, " +
            "and alignment metadata. Do NOT invent scene objects, distances, or spatial layouts beyond what is in the payload.\n\n" +
            "HOW TO APPLY EACH SIGNAL:\n" +
            "1. Movement & Hand Dynamics (head/body speeds, velocities, pathLengthMeters, hand/head deltas, movementSamples):\n" +
            "   - Distinguish stalled/hesitating (speed drops near zero after prior motion or pathLengthMeters is low despite recent queries) " +
            "from stationary-from-start or deliberate travel.\n" +
            "   - Compare head/body velocity direction against gaze.direction to separate scanning while stationary from moving-and-inspecting.\n" +
            "   - Use handSpeed/handMovementSpan and hand-to-head/body offsets as cues for reaching, grasping, or guarding.\n" +
            "2. Speech & Temporal Cadence (currentQuery, previousQuery, hasSpokenBefore, isRecentQuery, secondsSinceLastSpoke, " +
            "lastSpokeTimestamp, dialogueTurnCount, recentDialogue):\n" +
            "   - Detect confusion, frustration, or repair loops from repeated/rephrased queries or rapid back-and-forth turns.\n" +
            "   - Distinguish focused mid-task silence from prolonged idle/disengagement using secondsSinceLastSpoke and recentDialogue.\n" +
            "3. Visual Perspective (gaze.hasRaycastHit, raycastHitObjectCandidate, raycastHitDistance, gaze.direction, alignmentMetadata):\n" +
            "   - Treat raycastHitObjectCandidate strictly as a candidate/hypothesis, NOT guaranteed ground truth (VR rays can clip foreground " +
            "colliders or walls). State uncertainty when raycast hit is absent or potentially occluded.\n" +
            "4. Alignment Metadata (alignedTimestamp, hasQueryVisualSnapshot, querySnapshotTimestamp, snapshotAgeSeconds):\n" +
            "   - Note whether pose/gaze is fresh relative to the last point-of-query capture when judging confidence.\n\n" +
            "OUTPUT FIELDS:\n" +
            "- activityOrAction: concise current activity/action (e.g., searching, stalled/stuck, reaching to grab, navigating, inspecting).\n" +
            "- cognitiveState: likely affect/cognition (e.g., confused, frustrated, tired, focused, pleased, uncertain - other emotions are also fine).\n" +
            "- visualPerspective: what the user is oriented toward or likely to perceive next (framed as a hypothesis).\n" +
            "- confidence: low, medium, or high.\n" +
            "- briefRationale: one short sentence citing the exact movement, gaze, or speech cues used.";
    }

    protected override void OnAgentInitialized()
    {
        typeof(GuideAgentBase)
        .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
        ?.SetValue(this, GuideAgentSlot.UserStateInference);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 1 (UserStateInference)");

        ResolveAlignment();
        if (stateAlignment != null)
            stateAlignment.OnQueryReady += HandleQueryReady;
    }

    private void OnDestroy()
    {
        if (stateAlignment != null)
            stateAlignment.OnQueryReady -= HandleQueryReady;
    }

    // THIS IS WHAT CALLS THE AGENT 01 ONCE WE HAVE THE TRANSCRIBED QUERY IN UNIVERSAL STATE ALIGNMENT
    private void HandleQueryReady(string query, AlignedStateFrame frame)
    {
        int turnId = Master != null ? Master.CurrentTurnId : -1;
        _ = InferUserStateAsync(refreshFrame: false, turnId: turnId);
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
    /// Internal state-inference entry point. Pulls movement, hand/head dynamics, gaze raycast cues,
    /// speech cadence/history, and alignment metadata from UniversalStateAlignment.
    /// </summary>
    public async Task<UserStateInferenceOutput> InferUserStateAsync(bool refreshFrame = false, int turnId = -1)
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

        // Track the current turn
        _activeTurnId = turnId >= 0 ? turnId : (Master != null ? Master.CurrentTurnId : -1);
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
            float bodyPathLength = stateAlignment.GetPathLength(movementWindowSeconds, useBody: true);
            float headPathLength = stateAlignment.GetPathLength(movementWindowSeconds, useBody: false);

            string telemetryPayload = BuildUserOnlyPayload(frame, history, bodyPathLength, headPathLength);
            string rawJson = await RequestStructuredInferenceAsync(telemetryPayload);
            if (string.IsNullOrWhiteSpace(rawJson)) return null;

            UserStateInferenceOutput parsed = JsonConvert.DeserializeObject<UserStateInferenceOutput>(rawJson);
            if (parsed == null) return null;

            parsed.sourceTimestamp = frame.alignedTimestamp;
            LatestInference = parsed;
            LatestInferenceText = parsed.ToStructuredText();
            // logging the turn/decision made by this agent
            Master?.RecordInferenceLog(AgentSlot, AgentLabel, LatestInferenceText, _activeTurnId);

            WriteSharedNote(summaryNoteKey, LatestInferenceText);
            if (Master != null)
            {
                Master.Blackboard.SetNote(jsonNoteKey, JsonConvert.SerializeObject(parsed));
            }

            if (broadcastInferenceToAgents)
            {
                // We need to send this agent's results specifically to agent 02, changed targetAgentSlot to GuideAgentSlot.UserNeedsIdentifier
                SendToAgent(GuideAgentSlot.UserNeedsIdentifier, summaryNoteKey, LatestInferenceText);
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

    // Intentionally excludes frame.objects, frame.encounteredObjectIds, and frame.queryVisualSpatialSnapshot
    private string BuildUserOnlyPayload(
        AlignedStateFrame frame,
        List<MovementHistoryPoint> history,
        float bodyPathLength,
        float headPathLength)
    {
        List<string> recentDialogue = new List<string>();
        int totalDialogueTurns = frame.dialogueHistory != null ? frame.dialogueHistory.Count : 0;
        if (totalDialogueTurns > 0)
        {
            int start = Math.Max(0, totalDialogueTurns - maxDialogueTurns);
            for (int i = start; i < totalDialogueTurns; i++)
            {
                recentDialogue.Add(frame.dialogueHistory[i]);
            }
        }

        var dynamics = ComputeMovementDynamics(frame, history);
        var compactHistory = BuildCompactMovementSamples(history, maxSamples: 12);

        float snapshotAge = (frame.hasQueryVisualSnapshot && frame.querySnapshotTimestamp >= 0f)
            ? Mathf.Max(0f, frame.alignedTimestamp - frame.querySnapshotTimestamp)
            : -1f;

        var payload = new
        {
            alignmentMetadata = new
            {
                alignedTimestamp = Math.Round(frame.alignedTimestamp, 2),
                movementWindowSeconds,
                hasQueryVisualSnapshot = frame.hasQueryVisualSnapshot,
                querySnapshotTimestamp = Math.Round(frame.querySnapshotTimestamp, 2),
                snapshotAgeSeconds = snapshotAge >= 0f ? (object)Math.Round(snapshotAge, 2) : null
            },
            pathLengthsMeters = new
            {
                body = Math.Round(bodyPathLength, 2),
                head = Math.Round(headPathLength, 2)
            },
            posesAndVelocities = new
            {
                headSpeed = Math.Round(frame.head.velocity.magnitude, 2),
                bodySpeed = Math.Round(frame.body.velocity.magnitude, 2),
                headVelocity = RoundVec(frame.head.velocity),
                bodyVelocity = RoundVec(frame.body.velocity),
                headPos = RoundVec(frame.head.position),
                bodyPos = RoundVec(frame.body.position),
                leftHandPos = RoundVec(frame.leftHand.position),
                rightHandPos = RoundVec(frame.rightHand.position),
                rightHandToHeadOffset = RoundVec(frame.rightHand.position - frame.head.position),
                leftHandToHeadOffset = RoundVec(frame.leftHand.position - frame.head.position)
            },
            movementDynamics = dynamics,
            gazeCandidateCue = new
            {
                hasRaycastHit = frame.gaze.hasRaycastHit,
                raycastHitObjectCandidate = frame.gaze.hitObjectName,
                raycastHitDistanceMeters = Math.Round(frame.gaze.hitDistance, 2),
                direction = RoundVec(frame.gaze.direction)
            },
            speechCadence = new
            {
                currentQuery = frame.currentQuery,
                previousQuery = frame.previousQuery,
                queriesMatch = !string.IsNullOrWhiteSpace(frame.currentQuery) &&
                               string.Equals(frame.currentQuery.Trim(), frame.previousQuery?.Trim(), StringComparison.OrdinalIgnoreCase),
                hasSpokenBefore = frame.hasSpokenBefore,
                isRecentQuery = frame.isRecentQuery,
                lastSpokeTimestamp = Math.Round(frame.lastSpokeTimestamp, 2),
                secondsSinceLastSpoke = Math.Round(frame.secondsSinceLastSpoke, 2),
                dialogueTurnCount = totalDialogueTurns,
                recentDialogue
            },
            movementSamples = compactHistory
        };

        return JsonConvert.SerializeObject(payload);
    }

    private static object ComputeMovementDynamics(AlignedStateFrame frame, List<MovementHistoryPoint> history)
    {
        if (history == null || history.Count == 0)
        {
            return new
            {
                sampleCount = 0,
                avgHeadSpeed = 0.0,
                maxHeadSpeed = 0.0,
                avgBodySpeed = 0.0,
                maxBodySpeed = 0.0,
                speedDropDetected = false,
                rightHandSpanMeters = 0.0,
                leftHandSpanMeters = 0.0,
                bodyToGazeAlignment = 0.0
            };
        }

        float sumHead = 0f, maxHead = 0f, sumBody = 0f, maxBody = 0f;
        Vector3 minRight = history[0].rightHandPosition, maxRight = history[0].rightHandPosition;
        Vector3 minLeft = history[0].leftHandPosition, maxLeft = history[0].leftHandPosition;

        for (int i = 0; i < history.Count; i++)
        {
            MovementHistoryPoint p = history[i];
            sumHead += p.headSpeed;
            sumBody += p.bodySpeed;
            if (p.headSpeed > maxHead) maxHead = p.headSpeed;
            if (p.bodySpeed > maxBody) maxBody = p.bodySpeed;

            minRight = Vector3.Min(minRight, p.rightHandPosition);
            maxRight = Vector3.Max(maxRight, p.rightHandPosition);
            minLeft = Vector3.Min(minLeft, p.leftHandPosition);
            maxLeft = Vector3.Max(maxLeft, p.leftHandPosition);
        }

        int half = Math.Max(1, history.Count / 2);
        float earlyBodyAvg = 0f;
        for (int i = 0; i < half; i++) earlyBodyAvg += history[i].bodySpeed;
        earlyBodyAvg /= half;

        float lateBodyAvg = 0f;
        for (int i = half; i < history.Count; i++) lateBodyAvg += history[i].bodySpeed;
        lateBodyAvg /= Math.Max(1, history.Count - half);

        bool speedDropDetected = earlyBodyAvg > 0.35f && lateBodyAvg < 0.1f;

        Vector3 flatBodyVel = new Vector3(frame.body.velocity.x, 0f, frame.body.velocity.z);
        Vector3 flatGazeDir = new Vector3(frame.gaze.direction.x, 0f, frame.gaze.direction.z);
        float bodyToGazeAlignment = (flatBodyVel.sqrMagnitude > 0.0025f && flatGazeDir.sqrMagnitude > 0.0001f)
            ? Vector3.Dot(flatBodyVel.normalized, flatGazeDir.normalized)
            : 0f;

        return new
        {
            sampleCount = history.Count,
            avgHeadSpeed = Math.Round(sumHead / history.Count, 2),
            maxHeadSpeed = Math.Round(maxHead, 2),
            avgBodySpeed = Math.Round(sumBody / history.Count, 2),
            maxBodySpeed = Math.Round(maxBody, 2),
            speedDropDetected,
            rightHandSpanMeters = Math.Round(Vector3.Distance(minRight, maxRight), 2),
            leftHandSpanMeters = Math.Round(Vector3.Distance(minLeft, maxLeft), 2),
            bodyToGazeAlignment = Math.Round(bodyToGazeAlignment, 2)
        };
    }

    private static List<object> BuildCompactMovementSamples(List<MovementHistoryPoint> history, int maxSamples)
    {
        var samples = new List<object>();
        if (history == null || history.Count == 0) return samples;

        int step = Math.Max(1, history.Count / Math.Max(1, maxSamples));
        for (int i = 0; i < history.Count && samples.Count < maxSamples; i += step)
        {
            MovementHistoryPoint p = history[i];
            samples.Add(new
            {
                t = Math.Round(p.timestamp, 2),
                headSpeed = Math.Round(p.headSpeed, 2),
                bodySpeed = Math.Round(p.bodySpeed, 2),
                rightHand = RoundVec(p.rightHandPosition),
                leftHand = RoundVec(p.leftHandPosition)
            });
        }

        return samples;
    }

    private async Task<string> RequestStructuredInferenceAsync(string telemetryPayload)
    {
        string systemPrompt = string.IsNullOrWhiteSpace(startingInstructions)
            ? BuildDefaultInstructions()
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
            stateAlignment = UniversalStateAlignment.Instance != null
                ? UniversalStateAlignment.Instance
                : FindObjectOfType<UniversalStateAlignment>();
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