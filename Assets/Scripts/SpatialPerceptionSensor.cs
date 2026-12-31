using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

[Serializable]
public class SpatialObjectEntry
{
    public string anchorId;
    public string technicalName;
    public List<string> aliases = new List<string>();
    public Vector3 worldPosition;
    public Vector3 dimensions;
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
public class SpatialPerceptionSnapshot
{
    public float snapshotTimestamp;
    public string isoTimestampUtc;
    public float viewRadius;
    public int totalEncounteredCount;
    public int nearbyObjectCount;
    public List<SpatialObjectEntry> allObjects = new List<SpatialObjectEntry>();
    public List<SpatialObjectEntry> nearbyObjects = new List<SpatialObjectEntry>();

    public string ToJson(bool prettyPrint = false)
    {
        return JsonUtility.ToJson(this, prettyPrint);
    }

    public string ToDynamicJson(bool prettyPrint = false)
    {
        SpatialPerceptionSnapshot nearbyOnly = new SpatialPerceptionSnapshot
        {
            snapshotTimestamp = snapshotTimestamp,
            isoTimestampUtc = isoTimestampUtc,
            viewRadius = viewRadius,
            totalEncounteredCount = totalEncounteredCount,
            nearbyObjectCount = nearbyObjects.Count,
            allObjects = new List<SpatialObjectEntry>(nearbyObjects),
            nearbyObjects = new List<SpatialObjectEntry>(nearbyObjects)
        };
        return JsonUtility.ToJson(nearbyOnly, prettyPrint);
    }
}

[Serializable]
// Specifically for making a snapshot when a user makes a query
public class QueryVisualSpatialSnapshot
{
    public float snapshotTimestamp;
    public string isoTimestampUtc;
    public SpatialPerceptionSnapshot spatial = new SpatialPerceptionSnapshot();
    public string dynamicContextText;
    public string viewpointImageBase64;
    public string birdsEyeImageBase64;
    public string overheadImageBase64;
    public string overheadMaskBase64;

    public string ToJson(bool prettyPrint = false)
    {
        return JsonUtility.ToJson(this, prettyPrint);
    }
}

public class SpatialPerceptionSensor : MonoBehaviour
{
    // Make instances of each type of snapshot (recurring + point-of-query)
    public static SpatialPerceptionSensor Instance { get; private set; }
    public QueryVisualSpatialSnapshot LatestQuerySnapshot { get; private set; }

    public float viewRadius = 30.0f;
    public LayerMask interactableLayer;

    // Optional: assign only if specific objects within Key Items (or another layer) are hazards.
    // If left at 0, it falls back to interactableLayer ("Key Items").
    public LayerMask hazardLayer;

    public Transform playerHeadset;
    public Transform playerHandRight;

    // Changed to public so CameraSystem can access the anchors for batch masking
    public Dictionary<string, ObjectAnchor> activeAnchors = new Dictionary<string, ObjectAnchor>();

    CameraSystem camSystem;
    public Material unlitMaskMaterialBase;

    // Latest bundled spatial snapshot accessible by downstream scripts
    public SpatialPerceptionSnapshot LatestSnapshot { get; private set; } = new SpatialPerceptionSnapshot();

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        // Default interactableLayer to "Key Items" if unassigned in the Inspector
        if (interactableLayer.value == 0)
        {
            interactableLayer = LayerMask.GetMask("Key Items");
        }
    }

    void Start()
    {
        InvokeRepeating(nameof(PerformSpatialSweep), 0.2f, 0.5f);
    }

    private void Update()
    {
        getCameraSystem();
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    void PerformSpatialSweep()
    {
        Collider[] hits = Physics.OverlapSphere(transform.position, viewRadius, interactableLayer);

        foreach (var hit in hits)
        {
            GameObject obj = hit.gameObject;
            string id = obj.GetInstanceID().ToString();

            if (!activeAnchors.ContainsKey(id))
            {
                // Generate a highly distinct random color
                Color uniqueColor = UnityEngine.Random.ColorHSV(0f, 1f, 1f, 1f, 0.5f, 1f);

                ObjectAnchor newAnchor = new ObjectAnchor(obj, obj.name);
                newAnchor.uniqueColorID = uniqueColor; // Ensure the color is saved to the anchor
                activeAnchors.Add(id, newAnchor);

                Debug.Log($"Guide encountered {obj.name}. Assigned Mask Color: #{ColorUtility.ToHtmlStringRGBA(uniqueColor)}");
                Debug.Log($"Number of objects we've seen is now {GetObjectAnchors()}");
            }

            activeAnchors[id].lastKnownPosition = obj.transform.position;
        }

        RefreshSnapshot();
    }

    private void PruneDestroyedAnchors()
    {
        List<string> staleKeys = activeAnchors
            .Where(kvp => kvp.Value == null || kvp.Value.gameObjectReference == null)
            .Select(kvp => kvp.Key)
            .ToList();

        foreach (string key in staleKeys)
        {
            activeAnchors.Remove(key);
        }
    }

    public SpatialPerceptionSnapshot RefreshSnapshot()
    {
        PruneDestroyedAnchors();

        List<SpatialObjectEntry> allEntries = new List<SpatialObjectEntry>();
        List<SpatialObjectEntry> nearbyEntries = new List<SpatialObjectEntry>();

        foreach (var kvp in activeAnchors)
        {
            ObjectAnchor anchor = kvp.Value;
            float playerDist = GetAnchorPlayerDistance(anchor);
            bool isNearby = playerDist <= viewRadius;

            Vector3 dims = GetAnchorDimensions(anchor);
            bool canCollide = CanPlayerCollide(anchor.gameObjectReference);
            bool isKeyItem = IsKeyItem(anchor.gameObjectReference);
            bool isHazard = IsObjectHazard(anchor.gameObjectReference);

            SpatialObjectEntry entry = new SpatialObjectEntry
            {
                anchorId = kvp.Key,
                technicalName = anchor.technicalName,
                aliases = anchor.userAliases != null ? new List<string>(anchor.userAliases) : new List<string>(),
                worldPosition = anchor.lastKnownPosition,
                dimensions = dims,
                distanceToPlayer = playerDist,
                distanceToRightHand = GetAnchorRightHandDistance(anchor),
                handVerticalOffset = GetAnchorHandVerticalOffset(anchor),
                relativeAngleToPlayer = GetAnchorRelativeAngle(anchor),
                relativeAngleToRightHand = GetAnchorRightHandRelativeAngle(anchor),
                withinViewRadius = isNearby,
                canPlayerCollide = canCollide,
                isKeyItem = isKeyItem,
                isHazard = isHazard,
                maskColorHex = "#" + ColorUtility.ToHtmlStringRGBA(anchor.uniqueColorID)
            };

            allEntries.Add(entry);
            if (isNearby)
            {
                nearbyEntries.Add(entry);
            }
        }

        LatestSnapshot = new SpatialPerceptionSnapshot
        {
            snapshotTimestamp = Time.time,
            isoTimestampUtc = DateTime.UtcNow.ToString("o"),
            viewRadius = viewRadius,
            totalEncounteredCount = allEntries.Count,
            nearbyObjectCount = nearbyEntries.Count,
            allObjects = allEntries,
            nearbyObjects = nearbyEntries
        };

        return LatestSnapshot;
    }

    public SpatialPerceptionSnapshot GetSnapshot()
    {
        return LatestSnapshot;
    }

    public string GetSnapshotJson(bool prettyPrint = false)
    {
        RefreshSnapshot();
        return LatestSnapshot.ToJson(prettyPrint);
    }

    public string GetDynamicSnapshotJson(bool prettyPrint = false)
    {
        RefreshSnapshot();
        return LatestSnapshot.ToDynamicJson(prettyPrint);
    }

    public SpatialObjectEntry GetObjectEntryByName(string targetName)
    {
        if (string.IsNullOrWhiteSpace(targetName))
            return null;

        RefreshSnapshot();

        foreach (var entry in LatestSnapshot.allObjects)
        {
            if (string.Equals(entry.technicalName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return entry;
            }

            if (entry.aliases != null)
            {
                foreach (string alias in entry.aliases)
                {
                    if (string.Equals(alias, targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return entry;
                    }
                }
            }
        }

        return null;
    }

    public string FormatWorldCoordinates(Vector3 pos)
    {
        return $"({pos.x:F2}, {pos.y:F2}, {pos.z:F2})";
    }

    public bool IsKeyItem(GameObject obj)
    {
        if (obj == null) return false;
        LayerMask keyItemsMask = LayerMask.GetMask("Key Items");
        return (keyItemsMask.value & (1 << obj.layer)) != 0;
    }

    public bool IsObjectHazard(GameObject obj)
    {
        if (obj == null) return false;

        // Use explicit hazardLayer if set; otherwise treat objects in interactableLayer ("Key Items") as matching
        LayerMask activeMask = hazardLayer.value != 0 ? hazardLayer : interactableLayer;
        return (activeMask.value & (1 << obj.layer)) != 0;
    }

    public bool CanPlayerCollide(GameObject obj)
    {
        if (obj == null) return false;

        Collider col = obj.GetComponent<Collider>();
        if (col == null)
        {
            col = obj.GetComponentInChildren<Collider>();
        }

        // A non-trigger, enabled collider indicates a solid physics surface
        return col != null && col.enabled && !col.isTrigger;
    }

    public Vector3 GetAnchorDimensions(ObjectAnchor obj)
    {
        if (obj == null || obj.gameObjectReference == null)
            return Vector3.zero;

        GameObject go = obj.gameObjectReference;

        Collider col = go.GetComponent<Collider>();
        if (col != null)
        {
            return col.bounds.size;
        }

        Renderer rend = go.GetComponent<Renderer>();
        if (rend != null)
        {
            return rend.bounds.size;
        }

        return go.transform.lossyScale;
    }

    public string FormatDimensions(Vector3 size)
    {
        // X = Width, Y = Height, Z = Depth
        return $"{size.x:F2}m W x {size.y:F2}m H x {size.z:F2}m D";
    }

    // Call this from AI Guide right before talking to the LLM
    public void RequestVisualTelemetry(Action onComplete)
    {
        if (camSystem != null)
        {
            // Triggers the batch capture in CameraSystem, passing the active anchors
            camSystem.CaptureMaskedScenes(activeAnchors, onComplete);
        }
        else
        {
            Debug.LogError("CameraSystem not found. Cannot capture scene masks.");
            onComplete?.Invoke();
        }
    }

    public void RequestHandTelemetry(Action onComplete)
    {
        if (camSystem != null)
        {
            // Triggers the batch capture in CameraSystem, passing the active anchors
            camSystem.CaptureMaskedHands(activeAnchors, onComplete);
        }
        else
        {
            Debug.LogError("CameraSystem not found. Cannot capture hand masks.");
            onComplete?.Invoke();
        }
    }

    public int GetObjectAnchors()
    {
        return activeAnchors.Count;
    }

    private float GetDistanceToOrigin(ObjectAnchor obj, Transform origin)
    {
        if (obj == null || obj.gameObjectReference == null || origin == null)
            return float.MaxValue;

        Collider col = obj.gameObjectReference.GetComponent<Collider>();
        if (col != null)
        {
            // Gets the closest point on the collider to the origin transform
            Vector3 closestPoint = col.ClosestPoint(origin.position);
            return Vector3.Distance(origin.position, closestPoint);
        }

        // Fallback just in case the object has no collider
        return Vector3.Distance(origin.position, obj.gameObjectReference.transform.position);
    }

    public float GetAnchorPlayerDistance(ObjectAnchor obj)
    {
        return GetDistanceToOrigin(obj, playerHeadset);
    }

    public float GetAnchorHandDistance(ObjectAnchor obj)
    {
        return GetAnchorRightHandDistance(obj);
    }

    public float GetAnchorRightHandDistance(ObjectAnchor obj)
    {
        return GetDistanceToOrigin(obj, playerHandRight);
    }

    // Helper function specifically to get hand distances while grabbing and check if we've sucessfully grabbed an anchor object
    public float GetHandDistanceToTargetByName(string targetName)
    {
        // Iterate through the active anchors to find the one matching the target name
        foreach (var kvp in activeAnchors)
        {
            ObjectAnchor anchor = kvp.Value;

            // Check if the technical name matches the target
            if (string.Equals(anchor.technicalName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return GetAnchorHandDistance(anchor);
            }

            // Also check if it matches any user-assigned aliases, just in case there was an AI hallucination at some point
            foreach (string alias in anchor.userAliases)
            {
                if (string.Equals(alias, targetName, StringComparison.OrdinalIgnoreCase))
                {
                    return GetAnchorHandDistance(anchor);
                }
            }
        }

        // If the object isn't found in the dictionary, return a massive distance
        // so it never accidentally triggers a false "success" state
        return float.MaxValue;
    }

    // Another helper for grabbing - this one is meant to help us grab the height of an obstacle
    public string GetAnchorHandVerticalOffset(ObjectAnchor obj)
    {
        if (obj == null || obj.gameObjectReference == null || playerHandRight == null)
            return "Unknown offset";

        // Default to the transform position
        Vector3 targetPos = obj.gameObjectReference.transform.position;

        // Use the closest point on the collider if available for accuracy
        Collider col = obj.gameObjectReference.GetComponent<Collider>();
        if (col != null)
        {
            targetPos = col.ClosestPoint(playerHandRight.position);
        }

        // Calculate the difference purely on the Y (Up/Down) axis
        float yDifference = targetPos.y - playerHandRight.position.y;

        // Create a semantic string for the LLM
        if (Mathf.Abs(yDifference) < 0.03f) // If within 3cm, consider it level
        {
            return "Level with hand";
        }
        else if (yDifference > 0)
        {
            return $"{yDifference:F2}m Above hand";
        }
        else
        {
            return $"{Mathf.Abs(yDifference):F2}m Below hand";
        }
    }

    public float GetAnchorRelativeAngle(ObjectAnchor obj)
    {
        return GetAnchorRelativeAngleToTarget(obj, playerHeadset);
    }

    public float GetAnchorRightHandRelativeAngle(ObjectAnchor obj)
    {
        return GetAnchorRelativeAngleToTarget(obj, playerHandRight);
    }

    public float GetAnchorRelativeAngleToTarget(ObjectAnchor obj, Transform originTransform)
    {
        if (obj == null || obj.gameObjectReference == null || originTransform == null)
            return 0f;

        // Default to the transform position
        Vector3 targetPos = obj.gameObjectReference.transform.position;

        // Use the closest point on the collider if available for accuracy
        Collider col = obj.gameObjectReference.GetComponent<Collider>();
        if (col != null)
        {
            targetPos = col.ClosestPoint(originTransform.position);
        }

        // Get the direction from the reference transform to the object
        Vector3 directionToTarget = targetPos - originTransform.position;

        // Flatten the Y-axis so height differences don't skew the angle
        directionToTarget.y = 0;
        Vector3 forward = originTransform.forward;
        forward.y = 0;

        if (directionToTarget.sqrMagnitude < 0.0001f || forward.sqrMagnitude < 0.0001f)
            return 0f;

        // Calculate the signed angle (-180 to 180 degrees) around the Up axis
        float angle = Vector3.SignedAngle(forward.normalized, directionToTarget.normalized, Vector3.up);

        // Normalize to a 0-360 degree range for easier LLM interpretation
        if (angle < 0)
        {
            angle += 360f;
        }

        return angle;
    }

    public void AddAliasToAnchor(GameObject target, string newAlias)
    {
        string id = target.GetInstanceID().ToString();
        if (activeAnchors.TryGetValue(id, out ObjectAnchor anchor))
        {
            if (!anchor.userAliases.Contains(newAlias.ToLower()))
            {
                anchor.userAliases.Add(newAlias.ToLower());
            }
        }
    }

    public GameObject ResolveObjectByAlias(string query)
    {
        string lowerQuery = query.ToLower();
        foreach (var anchor in activeAnchors.Values)
        {
            if (anchor.technicalName.ToLower() == lowerQuery) return anchor.gameObjectReference;

            foreach (var alias in anchor.userAliases)
            {
                if (lowerQuery.Contains(alias) || alias.Contains(lowerQuery))
                {
                    return anchor.gameObjectReference;
                }
            }
        }
        return null;
    }

    public string GetDynamicSpatialContext()
    {
        PruneDestroyedAnchors();

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("CURRENT SPATIAL TELEMETRY (Hidden from user):");

        int count = 0;
        foreach (var kvp in activeAnchors)
        {
            ObjectAnchor anchor = kvp.Value;

            if (GetAnchorPlayerDistance(anchor) <= viewRadius)
            {
                Vector3 dims = GetAnchorDimensions(anchor);
                bool canCollide = CanPlayerCollide(anchor.gameObjectReference);
                bool isKeyItem = IsKeyItem(anchor.gameObjectReference);
                bool isHazard = IsObjectHazard(anchor.gameObjectReference);

                sb.AppendLine($"- Registry Name: {anchor.technicalName}");
                sb.AppendLine($"  World Coordinates: {FormatWorldCoordinates(anchor.lastKnownPosition)}");
                sb.AppendLine($"  Distance to Player: {GetAnchorPlayerDistance(anchor):F2}m");
                sb.AppendLine($"  Distance to Player's Right Hand: {GetAnchorRightHandDistance(anchor):F2}m");
                sb.AppendLine($"  Vertical Offset from Player's Right Hand: {GetAnchorHandVerticalOffset(anchor)}");
                sb.AppendLine($"  Relative Angle to Player: {GetAnchorRelativeAngle(anchor):F0}° (0=Front, 90=Right, 180=Back, 270=Left)");
                sb.AppendLine($"  Relative Angle to Right Hand: {GetAnchorRightHandRelativeAngle(anchor):F0}° (0=Forward, 90=Right, 180=Back, 270=Left)");
                sb.AppendLine($"  Dimensions (W x H x D): {FormatDimensions(dims)}");
                sb.AppendLine($"  Can Player Collide: {(canCollide ? "Yes" : "No")}");
                sb.AppendLine($"  Is Key Item: {(isKeyItem ? "Yes" : "No")}");
                sb.AppendLine($"  Is Hazard: {(isHazard ? "Yes" : "No")}");
                sb.AppendLine($"  Mask Color ID: #{ColorUtility.ToHtmlStringRGBA(anchor.uniqueColorID)}");
                if (anchor.userAliases.Count > 0)
                {
                    sb.AppendLine($"  Known Aliases: {string.Join(", ", anchor.userAliases)}");
                }
                count++;
            }
        }

        if (count == 0) sb.AppendLine("No recognized objects within immediate vicinity.");

        return sb.ToString();
    }

    public string GetAllSpatialContext()
    {
        PruneDestroyedAnchors();

        StringBuilder sb = new StringBuilder();
        sb.AppendLine("SPATIAL TELEMETRY OF ALL ENCOUNTERED OBJECTS (Hidden from user):");

        int count = 0;
        foreach (var kvp in activeAnchors)
        {
            ObjectAnchor anchor = kvp.Value;
            Vector3 dims = GetAnchorDimensions(anchor);
            bool canCollide = CanPlayerCollide(anchor.gameObjectReference);
            bool isKeyItem = IsKeyItem(anchor.gameObjectReference);
            bool isHazard = IsObjectHazard(anchor.gameObjectReference);

            sb.AppendLine($"- Registry Name: {anchor.technicalName}");
            sb.AppendLine($"  World Coordinates: {FormatWorldCoordinates(anchor.lastKnownPosition)}");
            sb.AppendLine($"  Distance to Player: {GetAnchorPlayerDistance(anchor):F2}m");
            sb.AppendLine($"  Distance to Player's Right Hand: {GetAnchorHandDistance(anchor):F2}m");
            sb.AppendLine($"  Relative Angle to Right Hand: {GetAnchorRightHandRelativeAngle(anchor):F0}° (0=Forward, 90=Right, 180=Back, 270=Left)");
            sb.AppendLine($"  Dimensions (W x H x D): {FormatDimensions(dims)}");
            sb.AppendLine($"  Can Player Collide: {(canCollide ? "Yes" : "No")}");
            sb.AppendLine($"  Is Key Item: {(isKeyItem ? "Yes" : "No")}");
            sb.AppendLine($"  Is Hazard: {(isHazard ? "Yes" : "No")}");
            if (anchor.userAliases.Count > 0)
            {
                sb.AppendLine($"  Known Aliases: {string.Join(", ", anchor.userAliases)}");
            }
            count++;
        }

        if (count == 0) sb.AppendLine("No recognized objects within immediate vicinity.");

        return sb.ToString();
    }

    // Gets the information from the camSystem and sensor at the point a user makes the query (callable by AIGuide)
    public QueryVisualSpatialSnapshot RecordQuerySnapshot(
    string dynamicContextText,
    string viewpointImageBase64,
    string birdsEyeImageBase64,
    string overheadImageBase64,
    string overheadMaskBase64,
    bool refreshSpatialFirst = true)
    {
        SpatialPerceptionSnapshot spatialSnapshot = refreshSpatialFirst
            ? RefreshSnapshot()
            : (LatestSnapshot ?? new SpatialPerceptionSnapshot());

        SpatialPerceptionSnapshot frozenSpatial = JsonUtility.FromJson<SpatialPerceptionSnapshot>(
            JsonUtility.ToJson(spatialSnapshot)
        );

        QueryVisualSpatialSnapshot bundle = new QueryVisualSpatialSnapshot
        {
            snapshotTimestamp = Time.time,
            isoTimestampUtc = DateTime.UtcNow.ToString("o"),
            spatial = frozenSpatial,
            dynamicContextText = dynamicContextText,
            viewpointImageBase64 = viewpointImageBase64,
            birdsEyeImageBase64 = birdsEyeImageBase64,
            overheadImageBase64 = overheadImageBase64,
            overheadMaskBase64 = overheadMaskBase64
        };

        LatestQuerySnapshot = bundle;
        return bundle;
    }

    private void getCameraSystem()
    {
        if (camSystem == null)
        {
            SharedMovement m_SharedMovementScript = FindObjectOfType<SharedMovement>();
            if (m_SharedMovementScript != null)
                camSystem = m_SharedMovementScript.camera;
        }
    }
}