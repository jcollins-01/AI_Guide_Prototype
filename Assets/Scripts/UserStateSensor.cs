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

    // Most recently completed user query & timing
    public string currentQuery;
    public string previousQuery;
    public float lastSpokeTimestamp;
    public float secondsSinceLastSpoke;
    public bool hasSpokenBefore;
    public bool isRecentQuery;

    public string ToJson(bool prettyPrint = false)
    {
        return JsonUtility.ToJson(this, prettyPrint);
    }

    private static float NormalizeSignedAngle(float angle)
    {
        angle %= 360f;
        if (angle > 180f) angle -= 360f;
        if (angle < -180f) angle += 360f;
        return angle;
    }

    private static string FormatHandStateLabel(PoseSnapshot hand, PoseSnapshot head)
    {
        float speed = hand.velocity.magnitude;
        bool isMoving = speed >= 0.05f;

        float verticalDelta = hand.position.y - head.position.y;
        string heightState;
        if (verticalDelta > 0.15f)
        {
            heightState = $"Above Head (+{verticalDelta:F2}m)";
        }
        else if (verticalDelta < -0.35f)
        {
            heightState = $"Below Head ({verticalDelta:F2}m)";
        }
        else
        {
            heightState = $"Near Head/Chest ({verticalDelta:+0.00;-0.00;0.00}m)";
        }

        // Horizontal facing basis from head orientation
        Vector3 facingForward = head.rotation * Vector3.forward;
        facingForward.y = 0f;
        if (facingForward.sqrMagnitude < 0.0001f)
        {
            facingForward = Vector3.forward;
        }
        else
        {
            facingForward.Normalize();
        }

        Vector3 facingRight = Vector3.Cross(Vector3.up, facingForward).normalized;

        // Lateral & forward offset relative to head position
        Vector3 fromHead = hand.position - head.position;
        float sideOffset = Vector3.Dot(fromHead, facingRight);       // + = right, - = left
        float forwardOffset = Vector3.Dot(fromHead, facingForward); // + = forward, - = back

        bool hasSideExtension = Mathf.Abs(sideOffset) >= 0.50f;
        bool hasForwardExtension = forwardOffset >= 0.45f;
        bool hasBackExtension = forwardOffset <= -0.35f;

        string reachState;
        if (hasForwardExtension && hasSideExtension)
        {
            string sideWord = sideOffset >= 0f ? "Right" : "Left";
            reachState = $"Outstretched Forward-Right/Left ({forwardOffset:F2}m fwd, {Mathf.Abs(sideOffset):F2}m {sideWord.ToLower()})";
        }
        else if (hasBackExtension && hasSideExtension)
        {
            string sideWord = sideOffset >= 0f ? "Right" : "Left";
            reachState = $"Outstretched Back ({Mathf.Abs(forwardOffset):F2}m back, {Mathf.Abs(sideOffset):F2}m {sideWord.ToLower()})";
        }
        else if (hasForwardExtension)
        {
            reachState = $"Outstretched Forward ({forwardOffset:F2}m)";
        }
        else if (hasBackExtension)
        {
            reachState = $"Outstretched Back ({Mathf.Abs(forwardOffset):F2}m)";
        }
        else if (hasSideExtension)
        {
            string sideWord = sideOffset >= 0f ? "Right" : "Left";
            reachState = $"Outstretched {sideWord} ({Mathf.Abs(sideOffset):F2}m)";
        }
        else
        {
            float distToHead = Vector3.Distance(hand.position, head.position);
            reachState = $"{distToHead:F2}m from head";
        }

        if (!isMoving)
        {
            return $"Still, {heightState}, {reachState}";
        }

        float forwardSpeed = Vector3.Dot(hand.velocity, facingForward);
        float rightSpeed = Vector3.Dot(hand.velocity, facingRight);
        float upSpeed = hand.velocity.y;

        float absForward = Mathf.Abs(forwardSpeed);
        float absRight = Mathf.Abs(rightSpeed);
        float absUp = Mathf.Abs(upSpeed);

        string moveDir;
        if (absUp >= absForward && absUp >= absRight)
        {
            moveDir = upSpeed >= 0f ? "moving up" : "moving down";
        }
        else if (absForward >= absRight)
        {
            moveDir = forwardSpeed >= 0f ? "moving forward" : "moving back";
        }
        else
        {
            moveDir = rightSpeed >= 0f ? "moving right" : "moving left";
        }

        return $"Moving ({moveDir}), {heightState}, {reachState}";
    }

    public string ToFormattedContextString()
    {
        // for formatting human-readable info on hand positions
        string leftHandState = FormatHandStateLabel(leftHand, head);
        string rightHandState = FormatHandStateLabel(rightHand, head);

        // for formatting human-readable info on head position
        float pitch = NormalizeSignedAngle(head.eulerAngles.x); // + = down, - = up
        float yaw = head.eulerAngles.y;                         // 0..360 compass heading
        float roll = NormalizeSignedAngle(head.eulerAngles.z);  // + = left tilt, - = right tilt

        float absPitch = Mathf.Abs(pitch);
        float absRoll = Mathf.Abs(roll);
        float thresholdDeg = 10f;

        string postureLabel;
        if (absPitch < thresholdDeg && absRoll < thresholdDeg)
        {
            postureLabel = "Level";
        }
        else if (absPitch >= absRoll)
        {
            postureLabel = pitch >= 0f
                ? $"Looking Down ({absPitch:F1}°)"
                : $"Looking Up ({absPitch:F1}°)";
        }
        else
        {
            postureLabel = roll >= 0f
                ? $"Tilted Left ({absRoll:F1}°)"
                : $"Tilted Right ({absRoll:F1}°)";
        }

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("CURRENT USER STATE TELEMETRY (Hidden from user):");
        sb.AppendLine($"- Head Pos: ({head.position.x:F2}, {head.position.y:F2}, {head.position.z:F2}) | Yaw: {yaw:F1}°, Pitch: {pitch:F1}°, Roll: {roll:F1}° [{postureLabel}]");
        sb.AppendLine($"- Left Hand Pos: ({leftHand.position.x:F2}, {leftHand.position.y:F2}, {leftHand.position.z:F2}) | Vel: {leftHand.velocity.magnitude:F2} m/s [{leftHandState}]");
        sb.AppendLine($"- Right Hand Pos: ({rightHand.position.x:F2}, {rightHand.position.y:F2}, {rightHand.position.z:F2}) | Vel: {rightHand.velocity.magnitude:F2} m/s [{rightHandState}]");
        sb.AppendLine($"- Body Pos: ({body.position.x:F2}, {body.position.y:F2}, {body.position.z:F2}) | Vel: {body.velocity.magnitude:F2} m/s");
        sb.AppendLine($"- Gaze Origin: ({gaze.origin.x:F2}, {gaze.origin.y:F2}, {gaze.origin.z:F2}) | Dir: ({gaze.direction.x:F2}, {gaze.direction.y:F2}, {gaze.direction.z:F2})");

        if (gaze.hasRaycastHit)
        {
            sb.AppendLine($"- Gaze Target: {gaze.hitObjectName} at ({gaze.hitPoint.x:F2}, {gaze.hitPoint.y:F2}, {gaze.hitPoint.z:F2}) [{gaze.hitDistance:F2}m]");
        }

        if (hasSpokenBefore)
        {
            string freshnessTag = isRecentQuery ? "JUST COMPLETED" : "OLDER";
            sb.AppendLine($"- Latest User Query [{freshnessTag}]: \"{currentQuery}\"");
            sb.AppendLine($"- Time Since Last Spoke: {secondsSinceLastSpoke:F2}s");
            if (!string.IsNullOrEmpty(previousQuery))
            {
                sb.AppendLine($"- Prior User Query: \"{previousQuery}\"");
            }
        }
        else
        {
            sb.AppendLine("- Latest User Query: None recorded yet");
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

    [Header("Query Freshness")]
    public float recentQueryWindowSeconds = 5.0f;

    public string CurrentQuery { get; private set; } = string.Empty;
    public string PreviousQuery { get; private set; } = string.Empty;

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

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.T))
        {
            //Debug.Log(GetLiveFormattedContextString());
            //Debug.Log(GetSnapshotJson(prettyPrint: true));
            string alignedJson = UniversalStateAlignment.Instance.GetLatestFrameJson(prettyPrint: true, refreshFirst: true);
            Debug.Log(alignedJson);
        }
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

        if (HasSpoken && !string.IsNullOrEmpty(CurrentQuery))
        {
            PreviousQuery = CurrentQuery;
        }

        CurrentQuery = cleaned;
        LastTranscript = cleaned;
        LastSpokeTime = Time.time;
        HasSpoken = true;

        if (maxTranscriptHistory > 0)
        {
            TranscriptHistory.Add(cleaned);
            if (TranscriptHistory.Count > maxTranscriptHistory)
            {
                TranscriptHistory.RemoveAt(0);
            }
        }

        // Immediately rebuild LatestState so any caller reading right after transcription gets the new query
        CaptureUserState();
    }

    /// <summary>
    /// Always computes up-to-the-millisecond secondsSinceLastSpoke and uses CurrentQuery
    /// so test/decision scripts never see stale timing or a previous query.
    /// </summary>
    public string GetLiveFormattedContextString()
    {
        CaptureUserState();
        return LatestState.ToFormattedContextString();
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
        bool isRecent = HasSpoken && elapsedSinceSpeech >= 0f && elapsedSinceSpeech <= recentQueryWindowSeconds;

        UserStateSnapshot snapshot = new UserStateSnapshot
        {
            snapshotTimestamp = now,
            isoTimestampUtc = DateTime.UtcNow.ToString("o"),
            head = headPose,
            leftHand = leftPose,
            rightHand = rightPose,
            body = bodyPose,
            gaze = gaze,
            currentQuery = CurrentQuery,
            previousQuery = PreviousQuery,
            lastSpokeTimestamp = LastSpokeTime,
            secondsSinceLastSpoke = elapsedSinceSpeech,
            hasSpokenBefore = HasSpoken,
            isRecentQuery = isRecent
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