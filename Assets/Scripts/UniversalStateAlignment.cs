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

    // Point-of-query visual + spatial capture (when available)
    public bool hasQueryVisualSnapshot;
    public float querySnapshotTimestamp = -1f;
    public QueryVisualSpatialSnapshot queryVisualSpatialSnapshot;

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

    [Tooltip("Keep at most this many query visual/spatial snapshots in memory (screenshots are large).")]
    public int maxQuerySnapshotHistory = 30;

    public QueryVisualSpatialSnapshot LatestQuerySnapshot { get; private set; }
    public List<QueryVisualSpatialSnapshot> QuerySnapshotHistory { get; private set; } = new List<QueryVisualSpatialSnapshot>();

    public AlignedStateFrame LatestAlignedFrame { get; private set; }
    public List<AlignedStateFrame> AlignedHistory { get; private set; } = new List<AlignedStateFrame>();
    public List<MovementHistoryPoint> MovementHistory { get; private set; } = new List<MovementHistoryPoint>();

    private string _lastObservedQuery = string.Empty;
    private float _lastObservedSpokeTime = -1f;

    private const float AlignStartDelay = 0.2f;
    private const float AlignRepeatRate = 0.5f;

    // Vars to track when the query has been transcribed
    public event Action<string, AlignedStateFrame> OnQueryReady;
    private string _lastNotifiedQuery = string.Empty;

    [Serializable]
    private class AlignedFrameDebugView
    {
        public float alignedTimestamp;
        public string isoTimestampUtc;
        public string currentQuery;
        public string previousQuery;
        public bool hasSpokenBefore;
        public int dialogueHistoryCount;
        public int totalObjectsEncounteredUpToNow;
        public int nearbyObjectsCount;
        public bool hasQueryVisualSnapshot;
        public float querySnapshotTimestamp;
        public string queryDynamicContextText;
        public int viewpointBase64Length;
        public int birdsEyeBase64Length;
        public int overheadBase64Length;
        public int overheadMaskBase64Length;
        public int alignedHistoryCount;
        public int querySnapshotHistoryCount;
        public int movementHistoryCount;
    }

    public string GetLatestFrameDebugJson(bool prettyPrint = true, bool refreshFirst = true)
    {
        AlignedStateFrame frame = GetLatestFrame(refreshFirst);
        if (frame == null) return "{}";

        var q = frame.queryVisualSpatialSnapshot ?? LatestQuerySnapshot;

        AlignedFrameDebugView view = new AlignedFrameDebugView
        {
            alignedTimestamp = frame.alignedTimestamp,
            isoTimestampUtc = frame.isoTimestampUtc,
            currentQuery = frame.currentQuery,
            previousQuery = frame.previousQuery,
            hasSpokenBefore = frame.hasSpokenBefore,
            dialogueHistoryCount = frame.dialogueHistory != null ? frame.dialogueHistory.Count : 0,
            totalObjectsEncounteredUpToNow = frame.totalObjectsEncounteredUpToNow,
            nearbyObjectsCount = frame.nearbyObjectsCount,
            hasQueryVisualSnapshot = frame.hasQueryVisualSnapshot || q != null,
            querySnapshotTimestamp = q != null ? q.snapshotTimestamp : -1f,
            queryDynamicContextText = q != null ? q.dynamicContextText : string.Empty,
            viewpointBase64Length = q != null && q.viewpointImageBase64 != null ? q.viewpointImageBase64.Length : 0,
            birdsEyeBase64Length = q != null && q.birdsEyeImageBase64 != null ? q.birdsEyeImageBase64.Length : 0,
            overheadBase64Length = q != null && q.overheadImageBase64 != null ? q.overheadImageBase64.Length : 0,
            overheadMaskBase64Length = q != null && q.overheadMaskBase64 != null ? q.overheadMaskBase64.Length : 0,
            alignedHistoryCount = AlignedHistory.Count,
            querySnapshotHistoryCount = QuerySnapshotHistory.Count,
            movementHistoryCount = MovementHistory.Count
        };

        return JsonUtility.ToJson(view, prettyPrint);
    }

    public string DumpLatestFrameToFile(string fileName = "universal_state_debug.json", bool includeBase64 = false)
    {
        AlignedStateFrame frame = GetLatestFrame(refreshFirst: true);
        if (frame == null) return string.Empty;

        string json;
        if (includeBase64)
        {
            json = frame.ToJson(prettyPrint: true);
        }
        else
        {
            // Shallow clone for disk inspection without megabyte image strings
            var q = frame.queryVisualSpatialSnapshot;
            var safeQuery = q == null ? null : new QueryVisualSpatialSnapshot
            {
                snapshotTimestamp = q.snapshotTimestamp,
                isoTimestampUtc = q.isoTimestampUtc,
                spatial = q.spatial,
                dynamicContextText = q.dynamicContextText,
                viewpointImageBase64 = string.IsNullOrEmpty(q.viewpointImageBase64) ? "" : $"<base64 len={q.viewpointImageBase64.Length}>",
                birdsEyeImageBase64 = string.IsNullOrEmpty(q.birdsEyeImageBase64) ? "" : $"<base64 len={q.birdsEyeImageBase64.Length}>",
                overheadImageBase64 = string.IsNullOrEmpty(q.overheadImageBase64) ? "" : $"<base64 len={q.overheadImageBase64.Length}>",
                overheadMaskBase64 = string.IsNullOrEmpty(q.overheadMaskBase64) ? "" : $"<base64 len={q.overheadMaskBase64.Length}>"
            };

            var copy = JsonUtility.FromJson<AlignedStateFrame>(JsonUtility.ToJson(frame));
            copy.queryVisualSpatialSnapshot = safeQuery;
            json = copy.ToJson(prettyPrint: true);
        }

        string path = System.IO.Path.Combine(Application.persistentDataPath, fileName);
        System.IO.File.WriteAllText(path, json);
        return path;
    }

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

        // Press T: compact JSON summary + human-readable live log (no base64 spam)
        if (Input.GetKeyDown(KeyCode.T))
        {
            Debug.Log(GetAlignedSummaryText(refreshFirst: true));
            Debug.Log(GetLatestFrameDebugJson(prettyPrint: true, refreshFirst: true));
        }

        // Press F9: write full JSON snapshot to disk
        if (Input.GetKeyDown(KeyCode.F9))
        {
            string path = DumpLatestFrameToFile(includeBase64: false); // switch to true to examine the raw image strings
            string help = DumpQueryHistorySummaryToFile();
            Debug.Log($"[UniversalStateAlignment] Dumped frame to: {path} and helper to {help}");
        }
    }

    [ContextMenu("Dump Latest Frame To File (Metadata Only)")]
    private void ContextMenuDumpMetadata()
    {
        string path = DumpLatestFrameToFile(includeBase64: false);
        Debug.Log($"[UniversalStateAlignment] Dumped frame to: {path}");
    }

    public string DumpQueryHistorySummaryToFile(string fileName = "query_snapshots_history.json")
    {
        var entries = new List<AlignedFrameDebugView>();
        foreach (var q in QuerySnapshotHistory)
        {
            if (q == null) continue;
            entries.Add(new AlignedFrameDebugView
            {
                alignedTimestamp = q.snapshotTimestamp,
                isoTimestampUtc = q.isoTimestampUtc,
                totalObjectsEncounteredUpToNow = q.spatial != null ? q.spatial.totalEncounteredCount : 0,
                nearbyObjectsCount = q.spatial != null ? q.spatial.nearbyObjectCount : 0,
                hasQueryVisualSnapshot = true,
                querySnapshotTimestamp = q.snapshotTimestamp,
                queryDynamicContextText = q.dynamicContextText,
                viewpointBase64Length = q.viewpointImageBase64 != null ? q.viewpointImageBase64.Length : 0,
                birdsEyeBase64Length = q.birdsEyeImageBase64 != null ? q.birdsEyeImageBase64.Length : 0,
                overheadBase64Length = q.overheadImageBase64 != null ? q.overheadImageBase64.Length : 0,
                overheadMaskBase64Length = q.overheadMaskBase64 != null ? q.overheadMaskBase64.Length : 0,
                querySnapshotHistoryCount = QuerySnapshotHistory.Count
            });
        }

        string json = JsonUtility.ToJson(new QueryHistoryDebugWrapper { snapshots = entries }, true);
        string path = System.IO.Path.Combine(Application.persistentDataPath, fileName);
        System.IO.File.WriteAllText(path, json);
        return path;
    }

    [Serializable]
    private class QueryHistoryDebugWrapper
    {
        public List<AlignedFrameDebugView> snapshots = new List<AlignedFrameDebugView>();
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
            // timestamp
            alignedTimestamp = now,
            isoTimestampUtc = isoNow,
            // point-of-query visual and spatial snapshot
            hasQueryVisualSnapshot = LatestQuerySnapshot != null,
            querySnapshotTimestamp = LatestQuerySnapshot != null ? LatestQuerySnapshot.snapshotTimestamp : -1f,
            queryVisualSpatialSnapshot = LatestQuerySnapshot,
            // continuous positioning data
            head = userSnap.head,
            leftHand = userSnap.leftHand,
            rightHand = userSnap.rightHand,
            body = userSnap.body,
            gaze = userSnap.gaze,
            // recorded query itself
            currentQuery = userSnap.currentQuery,
            previousQuery = userSnap.previousQuery,
            // temporal info on query
            lastSpokeTimestamp = userSnap.lastSpokeTimestamp,
            secondsSinceLastSpoke = liveSecondsSinceSpoke,
            hasSpokenBefore = userSnap.hasSpokenBefore,
            isRecentQuery = liveIsRecent,
            // overall stats/summary information
            dialogueHistory = dialogueCopy,
            totalObjectsEncounteredUpToNow = spatialSnap.totalEncounteredCount,
            // object-specific data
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

        // Telling the agents that query this state that a user query is transcribed
        if (!string.IsNullOrWhiteSpace(frame.currentQuery) &&
        !string.Equals(frame.currentQuery, _lastNotifiedQuery, StringComparison.Ordinal))
            {
                _lastNotifiedQuery = frame.currentQuery;
                OnQueryReady?.Invoke(frame.currentQuery, frame);
            }

        return LatestAlignedFrame;
    }

    /// <summary>
    /// Ingests a point-of-query visual/spatial snapshot from AIGuide/SpatialPerceptionSensor,
    /// stores it in the running history, and optionally triggers an aligned frame immediately.
    /// </summary>
    public AlignedStateFrame RecordQueryVisualSpatialSnapshot(
        QueryVisualSpatialSnapshot snapshot,
        bool alignFrameNow = true)
    {
        if (snapshot == null)
            return LatestAlignedFrame;

        if (snapshot.snapshotTimestamp <= 0f)
        {
            snapshot.snapshotTimestamp = Time.time;
        }
        if (string.IsNullOrEmpty(snapshot.isoTimestampUtc))
        {
            snapshot.isoTimestampUtc = DateTime.UtcNow.ToString("o");
        }

        LatestQuerySnapshot = snapshot;

        if (maxQuerySnapshotHistory > 0)
        {
            QuerySnapshotHistory.Add(snapshot);
            if (QuerySnapshotHistory.Count > maxQuerySnapshotHistory)
            {
                QuerySnapshotHistory.RemoveAt(0);
            }
        }

        AlignedStateFrame frame = alignFrameNow ? AlignCurrentState() : LatestAlignedFrame;
        if (frame != null)
        {
            frame.hasQueryVisualSnapshot = true;
            frame.querySnapshotTimestamp = snapshot.snapshotTimestamp;
            frame.queryVisualSpatialSnapshot = snapshot;
        }

        return frame;
    }

    public QueryVisualSpatialSnapshot GetQuerySnapshotNearestTimestamp(float targetTimestamp)
    {
        if (QuerySnapshotHistory.Count == 0)
            return LatestQuerySnapshot;

        QueryVisualSpatialSnapshot best = QuerySnapshotHistory[0];
        float bestDiff = Mathf.Abs(best.snapshotTimestamp - targetTimestamp);

        for (int i = 1; i < QuerySnapshotHistory.Count; i++)
        {
            float diff = Mathf.Abs(QuerySnapshotHistory[i].snapshotTimestamp - targetTimestamp);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                best = QuerySnapshotHistory[i];
            }
        }

        return best;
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