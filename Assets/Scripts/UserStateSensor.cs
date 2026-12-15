using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

[Serializable]
public struct PoseSnapshot
{
    public Vector3 position;
    public Quaternion rotation;
    public Vector3 eulerAngles;
    public Vector3 velocity;
}

[Serializable]
public struct GazeSnapshot
{
    public Vector3 origin;
    public Vector3 direction;
    public bool hasRaycastHit;
    public string hitObjectName;
    public Vector3 hitPoint;
    public float hitDistance;
}

[Serializable]
public class UserStateSnapshot
{
    public float snapshotTimestamp;
    public string isoTimestampUtc;

    // Head, hands, and body pose data
    public PoseSnapshot head;
    public PoseSnapshot leftHand;
    public PoseSnapshot rightHand;
    public PoseSnapshot body;

    // Headset gaze vector data
    public GazeSnapshot gaze;

    // Speech & timing data
    public string lastTranscript;
    public float lastSpokeTimestamp;
    public float secondsSinceLastSpoke;
    public bool hasSpokenBefore;

    public string ToJson(bool prettyPrint = false)
    {
        return JsonUtility.ToJson(this, prettyPrint);
    }

    public string ToFormattedContextString()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("CURRENT USER STATE TELEMETRY (Hidden from user):");
        sb.AppendLine($"- Head Pos: ({head.position.x:F2}, {head.position.y:F2}, {head.position.z:F2}) | Yaw/Pitch/Roll: ({head.eulerAngles.x:F1}, {head.eulerAngles.y:F1}, {head.eulerAngles.z:F1})");
        sb.AppendLine($"- Left Hand Pos: ({leftHand.position.x:F2}, {leftHand.position.y:F2}, {leftHand.position.z:F2}) | Vel: {leftHand.velocity.magnitude:F2} m/s");
        sb.AppendLine($"- Right Hand Pos: ({rightHand.position.x:F2}, {rightHand.position.y:F2}, {rightHand.position.z:F2}) | Vel: {rightHand.velocity.magnitude:F2} m/s");
        sb.AppendLine($"- Body Pos: ({body.position.x:F2}, {body.position.y:F2}, {body.position.z:F2}) | Vel: {body.velocity.magnitude:F2} m/s");
        sb.AppendLine($"- Gaze Origin: ({gaze.origin.x:F2}, {gaze.origin.y:F2}, {gaze.origin.z:F2}) | Dir: ({gaze.direction.x:F2}, {gaze.direction.y:F2}, {gaze.direction.z:F2})");

        if (gaze.hasRaycastHit)
        {
            sb.AppendLine($"- Gaze Target: {gaze.hitObjectName} at ({gaze.hitPoint.x:F2}, {gaze.hitPoint.y:F2}, {gaze.hitPoint.z:F2}) [{gaze.hitDistance:F2}m]");
        }

        if (hasSpokenBefore)
        {
            sb.AppendLine($"- Last User Speech: \"{lastTranscript}\"");
            sb.AppendLine($"- Time Since Last Spoke: {secondsSinceLastSpoke:F2}s");
        }
        else
        {
            sb.AppendLine("- Last User Speech: None recorded yet");
            sb.AppendLine("- Time Since Last Spoke: N/A");
        }

        return sb.ToString();
    }
}

public class UserStateSensor : MonoBehaviour
{
    public static UserStateSensor Instance { get; private set; }

    [Header("Tracked Transforms")]
    public Transform playerHeadset;
    public Transform playerHandLeft;
    public Transform playerHandRight;

    // For XR Origin / character root / chest bone.
    // Falls back to this sensor's transform if left unassigned.
    public Transform bodyPoseTransform;

    [Header("Gaze Raycast Settings")]
    public bool enableGazeRaycast = true;
    public float maxGazeDistance = 15.0f;
    public LayerMask gazeRaycastMask = ~0;

    [Header("Speech History")]
    public int maxTranscriptHistory = 20;

    // Latest bundled state accessible by other scripts
    public UserStateSnapshot LatestState { get; private set; } = new UserStateSnapshot();

    // Speech tracking fields
    public string LastTranscript { get; private set; } = string.Empty;
    public float LastSpokeTime { get; private set; } = -1f;
    public bool HasSpoken { get; private set; } = false;
    public List<string> TranscriptHistory { get; private set; } = new List<string>();

    // Previous positions for velocity calculation across sweep intervals
    private Vector3 _prevHeadPos;
    private Vector3 _prevLeftHandPos;
    private Vector3 _prevRightHandPos;
    private Vector3 _prevBodyPos;
    private float _prevSampleTime;
    private bool _hasPreviousSample;

    private const float SweepStartDelay = 0.2f;
    private const float SweepRepeatRate = 0.5f;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (bodyPoseTransform == null)
        {
            bodyPoseTransform = transform;
        }
    }

    void Start()
    {
        InvokeRepeating(nameof(CaptureUserState), SweepStartDelay, SweepRepeatRate);
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    /// <summary>
    /// Call this when input audio transcription completes so the sensor saves
    /// the transcript and resets the "time since last spoke" timer.
    /// </summary>
    public void RecordUserSpeech(string transcript)
    {
        if (string.IsNullOrWhiteSpace(transcript))
            return;

        string cleaned = transcript.Trim();
        LastTranscript = cleaned;
        LastSpokeTime = Time.time;
        HasSpoken = true;

        TranscriptHistory.Add(cleaned);
        if (TranscriptHistory.Count > maxTranscriptHistory)
        {
            TranscriptHistory.RemoveAt(0);
        }

        // Refresh snapshot immediately so callers reading right after speech see updated data
        CaptureUserState();
    }

    public float GetSecondsSinceLastSpoke()
    {
        if (!HasSpoken || LastSpokeTime < 0f)
            return -1f;

        return Mathf.Max(0f, Time.time - LastSpokeTime);
    }

    public void CaptureUserState()
    {
        float now = Time.time;
        float dt = _hasPreviousSample ? Mathf.Max(0.0001f, now - _prevSampleTime) : SweepRepeatRate;

        Transform bodyRef = bodyPoseTransform != null ? bodyPoseTransform : transform;

        PoseSnapshot headPose = BuildPoseSnapshot(playerHeadset, _prevHeadPos, dt, _hasPreviousSample);
        PoseSnapshot leftPose = BuildPoseSnapshot(playerHandLeft, _prevLeftHandPos, dt, _hasPreviousSample);
        PoseSnapshot rightPose = BuildPoseSnapshot(playerHandRight, _prevRightHandPos, dt, _hasPreviousSample);
        PoseSnapshot bodyPose = BuildPoseSnapshot(bodyRef, _prevBodyPos, dt, _hasPreviousSample);

        GazeSnapshot gaze = BuildGazeSnapshot(headPose);

        float elapsedSinceSpeech = GetSecondsSinceLastSpoke();

        UserStateSnapshot snapshot = new UserStateSnapshot
        {
            snapshotTimestamp = now,
            isoTimestampUtc = DateTime.UtcNow.ToString("o"),
            head = headPose,
            leftHand = leftPose,
            rightHand = rightPose,
            body = bodyPose,
            gaze = gaze,
            lastTranscript = LastTranscript,
            lastSpokeTimestamp = LastSpokeTime,
            secondsSinceLastSpoke = elapsedSinceSpeech,
            hasSpokenBefore = HasSpoken
        };

        LatestState = snapshot;

        // Store current sample for next velocity calculation
        _prevHeadPos = headPose.position;
        _prevLeftHandPos = leftPose.position;
        _prevRightHandPos = rightPose.position;
        _prevBodyPos = bodyPose.position;
        _prevSampleTime = now;
        _hasPreviousSample = true;
    }

    private PoseSnapshot BuildPoseSnapshot(Transform target, Vector3 prevPos, float dt, bool hasPrev)
    {
        if (target == null)
        {
            return new PoseSnapshot
            {
                position = Vector3.zero,
                rotation = Quaternion.identity,
                eulerAngles = Vector3.zero,
                velocity = Vector3.zero
            };
        }

        Vector3 pos = target.position;
        Quaternion rot = target.rotation;
        Vector3 vel = hasPrev ? (pos - prevPos) / dt : Vector3.zero;

        return new PoseSnapshot
        {
            position = pos,
            rotation = rot,
            eulerAngles = rot.eulerAngles,
            velocity = vel
        };
    }

    private GazeSnapshot BuildGazeSnapshot(PoseSnapshot headPose)
    {
        Vector3 origin = playerHeadset != null ? playerHeadset.position : headPose.position;
        Vector3 direction = playerHeadset != null
            ? playerHeadset.forward.normalized
            : (headPose.rotation * Vector3.forward).normalized;

        GazeSnapshot gaze = new GazeSnapshot
        {
            origin = origin,
            direction = direction,
            hasRaycastHit = false,
            hitObjectName = string.Empty,
            hitPoint = Vector3.zero,
            hitDistance = 0f
        };

        if (enableGazeRaycast && direction.sqrMagnitude > 0.0001f)
        {
            if (Physics.Raycast(origin, direction, out RaycastHit hit, maxGazeDistance, gazeRaycastMask, QueryTriggerInteraction.Ignore))
            {
                gaze.hasRaycastHit = true;
                gaze.hitObjectName = hit.collider.gameObject.name;
                gaze.hitPoint = hit.point;
                gaze.hitDistance = hit.distance;
            }
        }

        return gaze;
    }

    // Convenience accessors for other scripts
    public UserStateSnapshot GetSnapshot()
    {
        return LatestState;
    }

    public string GetSnapshotJson(bool prettyPrint = false)
    {
        return LatestState.ToJson(prettyPrint);
    }
}