using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

[Serializable]
public struct MovementHistoryPoint
{
    public float timestamp;
    public Vector3 headPosition;
    public Vector3 bodyPosition;
    public Vector3 leftHandPosition;
    public Vector3 rightHandPosition;
    public float headSpeed;
    public float bodySpeed;
}

[Serializable]
public class AlignedObjectSummary
{
    public string anchorId;
    public string technicalName;
    public List<string> aliases = new List<string>();
    public Vector3 worldPosition;
    public float distanceToPlayer;
    public float distanceToRightHand;
    public string handVerticalOffset;
    public float relativeAngleToPlayer;
    public float relativeAngleToRightHand;
    public bool withinViewRadius;
    public bool canPlayerCollide;
    public bool isKeyItem;
    public bool isHazard;
    public string maskColorHex;
}

[Serializable]
public class AlignedStateFrame
{
    public float alignedTimestamp;
    public string isoTimestampUtc;

    // User state & speech
    public PoseSnapshot head;
    public PoseSnapshot leftHand;
    public PoseSnapshot rightHand;
    public PoseSnapshot body;
    public GazeSnapshot gaze;

    public string currentQuery;
    public string previousQuery;
    public float lastSpokeTimestamp;
    public float secondsSinceLastSpoke;
    public bool hasSpokenBefore;
    public bool isRecentQuery;
    public List<string> dialogueHistory = new List<string>();

    // Spatial / encountered objects at this timestamp
    public int totalObjectsEncounteredUpToNow;
    public int nearbyObjectsCount;
    public List<string> encounteredObjectIds = new List<string>();
    public List<AlignedObjectSummary> objects = new List<AlignedObjectSummary>();

    public string ToJson(bool prettyPrint = false)
    {
        return JsonUtility.ToJson(this, prettyPrint);
    }
}

public class UniversalStateAlignment : MonoBehaviour
{
    public static UniversalStateAlignment Instance { get; private set; }

    [Header("Source Sensors (Auto-resolved via Instance if left blank)")]
    public UserStateSensor userStateSensor;
    public SpatialPerceptionSensor spatialPerceptionSensor;

    [Header("Alignment & History Settings")]
    [Tooltip("Keep at most this many aligned frames in memory.")]
    public int maxAlignedHistory = 120;

    [Tooltip("Keep at most this many player movement samples for trajectory/history queries.")]
    public int maxMovementHistory = 240;

    [Tooltip("Optional: also capture a frame whenever a new user utterance completes.")]
    public bool alignOnNewSpeech = true;

    public AlignedStateFrame LatestAlignedFrame { get; private set; }
    public List<AlignedStateFrame> AlignedHistory { get; private set; } = new List<AlignedStateFrame>();
    public List<MovementHistoryPoint> MovementHistory { get; private set; } = new List<MovementHistoryPoint>();

    private string _lastObservedQuery = string.Empty;
    private float _lastObservedSpokeTime = -1f;

    private const float AlignStartDelay = 0.2f;
    private const float AlignRepeatRate = 0.5f;

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        ResolveSensors();
    }

    void Start()
    {
        InvokeRepeating(nameof(AlignCurrentState), AlignStartDelay, AlignRepeatRate);
    }

    void Update()
    {
        ResolveSensors();

        // Optionally align immediately when a new completed speech query appears
        if (alignOnNewSpeech && userStateSensor != null && userStateSensor.HasSpoken)
        {
            if (userStateSensor.LastSpokeTime > _lastObservedSpokeTime ||
                !string.Equals(userStateSensor.CurrentQuery, _lastObservedQuery, StringComparison.Ordinal))
            {
                _lastObservedSpokeTime = userStateSensor.LastSpokeTime;
                _lastObservedQuery = userStateSensor.CurrentQuery;
                AlignCurrentState();
            }
        }
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void ResolveSensors()
    {
        if (userStateSensor == null)
        {
            userStateSensor = UserStateSensor.Instance;
        }
        if (spatialPerceptionSensor == null)
        {
            spatialPerceptionSensor = SpatialPerceptionSensor.Instance;
        }
    }

    /// <summary>
    /// Pulls the latest user and spatial snapshots, aligns them at a single timestamp,
    /// updates histories, and stores LatestAlignedFrame.
    /// </summary>
    public AlignedStateFrame AlignCurrentState()
    {
        ResolveSensors();

        float now = Time.time;
        string isoNow = DateTime.UtcNow.ToString("o");

        UserStateSnapshot userSnap = userStateSensor != null
            ? userStateSensor.GetSnapshot()
            : new UserStateSnapshot();

        SpatialPerceptionSnapshot spatialSnap = spatialPerceptionSensor != null
            ? spatialPerceptionSensor.RefreshSnapshot()
            : new SpatialPerceptionSnapshot();

        List<string> dialogueCopy = userStateSensor != null && userStateSensor.TranscriptHistory != null
            ? new List<string>(userStateSensor.TranscriptHistory)
            : new List<string>();

        List<AlignedObjectSummary> alignedObjects = new List<AlignedObjectSummary>();
        List<string> objectIds = new List<string>();

        if (spatialSnap.allObjects != null)
        {
            foreach (SpatialObjectEntry entry in spatialSnap.allObjects)
            {
                objectIds.Add(entry.anchorId);
                alignedObjects.Add(new AlignedObjectSummary
                {
                    anchorId = entry.anchorId,
                    technicalName = entry.technicalName,
                    aliases = entry.aliases != null ? new List<string>(entry.aliases) : new List<string>(),
                    worldPosition = entry.worldPosition,
                    distanceToPlayer = entry.distanceToPlayer,
                    distanceToRightHand = entry.distanceToRightHand,
                    handVerticalOffset = entry.handVerticalOffset,
                    relativeAngleToPlayer = entry.relativeAngleToPlayer,
                    relativeAngleToRightHand = entry.relativeAngleToRightHand,
                    withinViewRadius = entry.withinViewRadius,
                    canPlayerCollide = entry.canPlayerCollide,
                    isKeyItem = entry.isKeyItem,
                    isHazard = entry.isHazard,
                    maskColorHex = entry.maskColorHex
                });
            }
        }

        // Keep secondsSinceLastSpoke fresh at the alignment instant
        float liveSecondsSinceSpoke = userStateSensor != null
            ? userStateSensor.GetSecondsSinceLastSpoke()
            : userSnap.secondsSinceLastSpoke;

        bool liveIsRecent = userSnap.hasSpokenBefore &&
                            liveSecondsSinceSpoke >= 0f &&
                            userStateSensor != null &&
                            liveSecondsSinceSpoke <= userStateSensor.recentQueryWindowSeconds;

        AlignedStateFrame frame = new AlignedStateFrame
        {
            alignedTimestamp = now,
            isoTimestampUtc = isoNow,
            head = userSnap.head,
            leftHand = userSnap.leftHand,
            rightHand = userSnap.rightHand,
            body = userSnap.body,
            gaze = userSnap.gaze,
            currentQuery = userSnap.currentQuery,
            previousQuery = userSnap.previousQuery,
            lastSpokeTimestamp = userSnap.lastSpokeTimestamp,
            secondsSinceLastSpoke = liveSecondsSinceSpoke,
            hasSpokenBefore = userSnap.hasSpokenBefore,
            isRecentQuery = liveIsRecent,
            dialogueHistory = dialogueCopy,
            totalObjectsEncounteredUpToNow = spatialSnap.totalEncounteredCount,
            nearbyObjectsCount = spatialSnap.nearbyObjectCount,
            encounteredObjectIds = objectIds,
            objects = alignedObjects
        };

        LatestAlignedFrame = frame;

        if (maxAlignedHistory > 0)
        {
            AlignedHistory.Add(frame);
            if (AlignedHistory.Count > maxAlignedHistory)
            {
                AlignedHistory.RemoveAt(0);
            }
        }

        if (maxMovementHistory > 0)
        {
            MovementHistory.Add(new MovementHistoryPoint
            {
                timestamp = now,
                headPosition = userSnap.head.position,
                bodyPosition = userSnap.body.position,
                leftHandPosition = userSnap.leftHand.position,
                rightHandPosition = userSnap.rightHand.position,
                headSpeed = userSnap.head.velocity.magnitude,
                bodySpeed = userSnap.body.velocity.magnitude
            });

            if (MovementHistory.Count > maxMovementHistory)
            {
                MovementHistory.RemoveAt(0);
            }
        }

        return LatestAlignedFrame;
    }

    // =========================================================================
    // Selective Query Methods for Downstream Scripts
    // =========================================================================

    public AlignedStateFrame GetLatestFrame(bool refreshFirst = false)
    {
        if (refreshFirst || LatestAlignedFrame == null)
        {
            return AlignCurrentState();
        }
        return LatestAlignedFrame;
    }

    /// <summary>
    /// Returns the aligned frame closest to a requested Unity Time.time timestamp.
    /// </summary>
    public AlignedStateFrame GetFrameNearestTimestamp(float targetTimestamp)
    {
        if (AlignedHistory.Count == 0)
            return LatestAlignedFrame;

        AlignedStateFrame best = AlignedHistory[0];
        float bestDiff = Mathf.Abs(best.alignedTimestamp - targetTimestamp);

        for (int i = 1; i < AlignedHistory.Count; i++)
        {
            float diff = Mathf.Abs(AlignedHistory[i].alignedTimestamp - targetTimestamp);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = AlignedHistory[i];
            }
        }

        return best;
    }

    /// <summary>
    /// Returns the most recently completed user utterance (or empty string if none).
    /// </summary>
    public string GetLastQuery(bool refreshFirst = false)
    {
        AlignedStateFrame frame = GetLatestFrame(refreshFirst);
        return frame != null ? frame.currentQuery : string.Empty;
    }

    /// <summary>
    /// Returns a copy of the recorded dialogue history up to the latest (or specified) frame.
    /// </summary>
    public List<string> GetDialogueHistory(int maxCount = -1)
    {
        List<string> source = LatestAlignedFrame != null && LatestAlignedFrame.dialogueHistory != null
            ? LatestAlignedFrame.dialogueHistory
            : (userStateSensor != null ? userStateSensor.TranscriptHistory : new List<string>());

        if (source == null || source.Count == 0)
            return new List<string>();

        if (maxCount <= 0 || maxCount >= source.Count)
            return new List<string>(source);

        return source.Skip(source.Count - maxCount).ToList();
    }

    /// <summary>
    /// Returns all encountered object IDs up to the current (or specified) frame.
    /// </summary>
    public List<string> GetEncounteredObjectIds(AlignedStateFrame frame = null)
    {
        AlignedStateFrame target = frame ?? GetLatestFrame();
        if (target == null || target.encounteredObjectIds == null)
            return new List<string>();

        return new List<string>(target.encounteredObjectIds);
    }

    /// <summary>
    /// Returns the total number of distinct objects seen up to the current (or specified) frame.
    /// </summary>
    public int GetTotalObjectsEncountered(AlignedStateFrame frame = null)
    {
        AlignedStateFrame target = frame ?? GetLatestFrame();
        return target != null ? target.totalObjectsEncounteredUpToNow : 0;
    }

    /// <summary>
    /// Returns player-to-object distances keyed by object ID (or technical name) at a given frame.
    /// </summary>
    public Dictionary<string, float> GetPlayerToObjectDistances(AlignedStateFrame frame = null, bool byName = false)
    {
        Dictionary<string, float> distances = new Dictionary<string, float>();
        AlignedStateFrame target = frame ?? GetLatestFrame();
        if (target == null || target.objects == null)
            return distances;

        foreach (var obj in target.objects)
        {
            string key = byName ? obj.technicalName : obj.anchorId;
            if (!string.IsNullOrEmpty(key) && !distances.ContainsKey(key))
            {
                distances[key] = obj.distanceToPlayer;
            }
        }

        return distances;
    }

    /// <summary>
    /// Returns the distance from the player to a specific object by ID, technical name, or alias.
    /// Returns -1f if not found in the frame.
    /// </summary>
    public float GetDistanceToObject(string idOrName, AlignedStateFrame frame = null)
    {
        if (string.IsNullOrWhiteSpace(idOrName))
            return -1f;

        AlignedStateFrame target = frame ?? GetLatestFrame();
        if (target == null || target.objects == null)
            return -1f;

        foreach (var obj in target.objects)
        {
            if (string.Equals(obj.anchorId, idOrName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(obj.technicalName, idOrName, StringComparison.OrdinalIgnoreCase))
            {
                return obj.distanceToPlayer;
            }

            if (obj.aliases != null && obj.aliases.Any(a => string.Equals(a, idOrName, StringComparison.OrdinalIgnoreCase)))
            {
                return obj.distanceToPlayer;
            }
        }

        return -1f;
    }

    /// <summary>
    /// Returns movement history points within the last windowSeconds (or all stored points if windowSeconds &lt;= 0).
    /// </summary>
    public List<MovementHistoryPoint> GetMovementHistory(float windowSeconds = -1f)
    {
        if (MovementHistory.Count == 0)
            return new List<MovementHistoryPoint>();

        if (windowSeconds <= 0f)
            return new List<MovementHistoryPoint>(MovementHistory);

        float cutoff = Time.time - windowSeconds;
        return MovementHistory.Where(p => p.timestamp >= cutoff).ToList();
    }

    /// <summary>
    /// Computes path distance traveled by the player's head or body over the given time window.
    /// </summary>
    public float GetPathLength(float windowSeconds = 10f, bool useBody = true)
    {
        List<MovementHistoryPoint> points = GetMovementHistory(windowSeconds);
        if (points.Count < 2)
            return 0f;

        float totalDist = 0f;
        for (int i = 1; i < points.Count; i++)
        {
            Vector3 prev = useBody ? points[i - 1].bodyPosition : points[i - 1].headPosition;
            Vector3 curr = useBody ? points[i].bodyPosition : points[i].headPosition;
            totalDist += Vector3.Distance(prev, curr);
        }

        return totalDist;
    }

    // =========================================================================
    // JSON & Text Serialization Helpers
    // =========================================================================

    public string GetLatestFrameJson(bool prettyPrint = false, bool refreshFirst = false)
    {
        AlignedStateFrame frame = GetLatestFrame(refreshFirst);
        return frame != null ? frame.ToJson(prettyPrint) : "{}";
    }

    public string GetMovementHistoryJson(float windowSeconds = -1f, bool prettyPrint = false)
    {
        MovementHistoryWrapper wrapper = new MovementHistoryWrapper
        {
            points = GetMovementHistory(windowSeconds)
        };
        return JsonUtility.ToJson(wrapper, prettyPrint);
    }

    public string GetAlignedSummaryText(bool refreshFirst = false)
    {
        AlignedStateFrame frame = GetLatestFrame(refreshFirst);
        if (frame == null)
            return "No aligned state available.";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"ALIGNED STATE @ t={frame.alignedTimestamp:F2}s ({frame.isoTimestampUtc}):");
        sb.AppendLine($"- Head: ({frame.head.position.x:F2}, {frame.head.position.y:F2}, {frame.head.position.z:F2}) | Body: ({frame.body.position.x:F2}, {frame.body.position.y:F2}, {frame.body.position.z:F2})");
        sb.AppendLine($"- Gaze Hit: {(frame.gaze.hasRaycastHit ? $"{frame.gaze.hitObjectName} ({frame.gaze.hitDistance:F2}m)" : "None")}");
        sb.AppendLine($"- Speech: {(frame.hasSpokenBefore ? $"\"{frame.currentQuery}\" ({frame.secondsSinceLastSpoke:F2}s ago)" : "None")}");
        sb.AppendLine($"- Objects Encountered Total: {frame.totalObjectsEncounteredUpToNow} | Nearby: {frame.nearbyObjectsCount}");

        foreach (var obj in frame.objects)
        {
            sb.AppendLine($"  * [{obj.anchorId}] {obj.technicalName}: {obj.distanceToPlayer:F2}m from player (Hand: {obj.distanceToRightHand:F2}m, Angle: {obj.relativeAngleToPlayer:F0}°)");
        }

        return sb.ToString();
    }

    [Serializable]
    private class MovementHistoryWrapper
    {
        public List<MovementHistoryPoint> points = new List<MovementHistoryPoint>();
    }
}