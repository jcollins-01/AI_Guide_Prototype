using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

public enum GuideAgentSlot
{
    UserStateInference = 1,
    UserNeedsIdentifier = 2,
    PreferenceExtractor = 3,
    PreferenceResolver = 4,
    MetaPlanner = 5,
    IterativePlanner = 6,
    ActionGenerator = 7
}

[Serializable]
public class AgentMessage
{
    public GuideAgentSlot sender;
    public GuideAgentSlot? recipient; // Null = broadcast to all agents
    public string topic;
    public string payload;
    public float timestamp;
}

// Purely to help us audit and keep track of when the non-speech agents produce output
[Serializable]
public struct AgentInferenceLogEntry
{
    public int turnId;
    public GuideAgentSlot agentSlot;
    public string agentLabel;
    public float unityTime;
    public string isoTimestampUtc;
    public float elapsedSinceQueryStartSec;
    public float elapsedSinceSpeechStopSec;
    public string summaryText;
}

    /// <summary>
    /// Shared state packet kept synchronized across all 7 agents so everyone stays on the same page.
    /// </summary>
    [Serializable]
public class SharedAgentBlackboard
{
    public float lastSyncTimestamp;
    public string activeQuery;
    public string previousQuery;
    public bool hasActiveQuery;

    public AlignedStateFrame latestAlignedFrame;
    public List<MovementHistoryPoint> recentMovementHistory = new List<MovementHistoryPoint>();

    // Key-value scratchpad for cross-agent notes, intermediate outputs, or shared status
    public Dictionary<string, string> sharedNotes = new Dictionary<string, string>();
    public List<AgentMessage> recentMessages = new List<AgentMessage>();

    public void SetNote(string key, string value)
    {
        sharedNotes[key] = value;
    }

    public bool TryGetNote(string key, out string value)
    {
        return sharedNotes.TryGetValue(key, out value);
    }
}

public class GuideAgentMaster : MonoBehaviour
{
    public static GuideAgentMaster Instance { get; private set; }

    [Header("Source Alignment & Owner")]
    [SerializeField] private UniversalStateAlignment stateAlignment;
    [SerializeField] private AIGuide ownerGuide;

    [Header("Config / API Keys")]
    private string configFileName = "config";
    public ConfigData LoadedConfig { get; private set; }

    [Header("Sync Settings")]
    [Tooltip("How many seconds of movement history to include in the shared state packet.")]
    [SerializeField] private float movementHistoryWindowSeconds = 10f;

    [Tooltip("Auto-sync aligned state from UniversalStateAlignment every N seconds (0 = manual/event-driven only).")]
    [SerializeField] private float autoSyncInterval = 0.5f;

    [Tooltip("Maximum inter-agent messages retained in the shared blackboard.")]
    [SerializeField] private int maxMessageHistory = 100;

    [Header("Registered Agents (Auto-created if left blank)")]
    [SerializeField] private List<GuideAgentBase> agents = new List<GuideAgentBase>();

    public SharedAgentBlackboard Blackboard { get; private set; } = new SharedAgentBlackboard();

    public event Action<SharedAgentBlackboard> OnBlackboardSynced;
    public event Action<string, SharedAgentBlackboard> OnQueryDispatched;
    public event Action<AgentMessage> OnMessageRouted;

    private float _nextAutoSyncTime;

    // Vars for auditing the non-speech responses + keeping them aligned with the queries that trigger them
    public int CurrentTurnId { get; private set; }
    public float CurrentQueryStartTime { get; private set; }
    public float CurrentSpeechStopTime { get; private set; }
    public List<AgentInferenceLogEntry> InferenceLogs { get; } = new List<AgentInferenceLogEntry>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
    }

    private void Update()
    {
        if (autoSyncInterval > 0f && Time.time >= _nextAutoSyncTime)
        {
            _nextAutoSyncTime = Time.time + autoSyncInterval;
            SyncFromAlignment(refreshFrame: false);
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    // Get the credentials needed for OpenAI
    public void LoadApiConfig()
    {
        TextAsset configAsset = Resources.Load<TextAsset>(configFileName);
        if (configAsset != null)
        {
            LoadedConfig = JsonUtility.FromJson<ConfigData>(configAsset.text);
            if (string.IsNullOrWhiteSpace(LoadedConfig?.APIKey))
            {
                Debug.LogWarning($"[GuideAgentMaster] '{configFileName}' loaded, but APIKey is empty.");
            }
        }
        else
        {
            LoadedConfig = new ConfigData();
            Debug.LogError($"[GuideAgentMaster] Config file not found in Resources: {configFileName}");
        }
    }

    /// <summary>
    /// Called by AIGuide to initialize the master controller and spawn/wire all 7 agents.
    /// </summary>
    public void Initialize(AIGuide guideOwner, UniversalStateAlignment alignmentSource = null)
    {
        // load config first so all pieces have API Key
        LoadApiConfig();
        
        ownerGuide = guideOwner;
        stateAlignment = alignmentSource != null
            ? alignmentSource
            : (UniversalStateAlignment.Instance != null ? UniversalStateAlignment.Instance : FindObjectOfType<UniversalStateAlignment>());

        EnsureSevenAgentsExist();
        SyncFromAlignment(refreshFrame: true);

        foreach (GuideAgentBase agent in agents)
        {
            if (agent != null)
            {
                agent.InitializeAgent(this);
            }
        }

        Debug.Log($"[GuideAgentMaster] Initialized with {agents.Count} agents.");
    }

    private void EnsureSevenAgentsExist()
    {
        if (agents == null)
        {
            agents = new List<GuideAgentBase>();
        }

        // Remove any null entries
        agents.RemoveAll(a => a == null);

        Type[] agentTypes =
        {
            typeof(Agent01_UserStateInference),
            typeof(UserNeedsIdentifier_Template),
            typeof(PreferenceExtractor_Template),
            typeof(PreferenceResolver_Template),
            typeof(MetaPlanner_Template),
            typeof(IterativePlanner_Template),
            typeof(Agent07_ActionGenerator)
        };

        for (int i = 0; i < agentTypes.Length; i++)
        {
            GuideAgentSlot slot = (GuideAgentSlot)(i + 1);
            GuideAgentBase existing = agents.Find(a => a.AgentSlot == slot);

            if (existing == null)
            {
                existing = GetComponent(agentTypes[i]) as GuideAgentBase;
                if (existing == null)
                {
                    existing = gameObject.AddComponent(agentTypes[i]) as GuideAgentBase;
                }
                agents.Add(existing);
            }
        }

        agents.Sort((a, b) => a.AgentSlot.CompareTo(b.AgentSlot));
    }

    /// <summary>
    /// Pulls the latest aligned frame and movement history from UniversalStateAlignment
    /// and pushes the synced blackboard to all agents.
    /// </summary>
    public SharedAgentBlackboard SyncFromAlignment(bool refreshFrame = false)
    {
        if (stateAlignment == null)
        {
            stateAlignment = UniversalStateAlignment.Instance;
        }

        if (stateAlignment != null)
        {
            AlignedStateFrame frame = stateAlignment.GetLatestFrame(refreshFrame);
            Blackboard.latestAlignedFrame = frame;
            Blackboard.recentMovementHistory = stateAlignment.GetMovementHistory(movementHistoryWindowSeconds);

            if (frame != null)
            {
                Blackboard.previousQuery = frame.previousQuery;
                if (!string.IsNullOrWhiteSpace(frame.currentQuery))
                {
                    Blackboard.activeQuery = frame.currentQuery;
                }
            }
        }

        Blackboard.lastSyncTimestamp = Time.time;
        BroadcastBlackboardSync();
        OnBlackboardSynced?.Invoke(Blackboard);
        return Blackboard;
    }

    /// <summary>
    /// Captures a new/incoming user query from AIGuide, syncs state from UniversalStateAlignment,
    /// updates the shared blackboard, and passes everything to all 7 agents.
    /// </summary>
    public async Task DispatchQueryToAllAgents(string queryText, bool refreshAlignmentFirst = true)
    {
        SyncFromAlignment(refreshFrame: refreshAlignmentFirst);

        if (!string.IsNullOrWhiteSpace(Blackboard.activeQuery) &&
            !string.Equals(Blackboard.activeQuery, queryText, StringComparison.Ordinal))
        {
            Blackboard.previousQuery = Blackboard.activeQuery;
        }

        Blackboard.activeQuery = queryText ?? string.Empty;
        Blackboard.hasActiveQuery = !string.IsNullOrWhiteSpace(Blackboard.activeQuery);
        Blackboard.lastSyncTimestamp = Time.time;

        OnQueryDispatched?.Invoke(Blackboard.activeQuery, Blackboard);

        List<Task> tasks = new List<Task>();
        foreach (GuideAgentBase agent in agents)
        {
            if (agent != null && agent.enabled)
            {
                agent.ReceiveSharedState(Blackboard);
                tasks.Add(agent.HandleQueryAsync(Blackboard.activeQuery, Blackboard));
            }
        }

        await Task.WhenAll(tasks);
    }

    /// <summary>
    /// Dispatches a query to a specific agent slot while still syncing shared state first.
    /// </summary>
    public async Task DispatchQueryToAgent(GuideAgentSlot targetSlot, string queryText, bool refreshAlignmentFirst = true)
    {
        SyncFromAlignment(refreshFrame: refreshAlignmentFirst);

        if (!string.IsNullOrWhiteSpace(queryText))
        {
            Blackboard.previousQuery = Blackboard.activeQuery;
            Blackboard.activeQuery = queryText;
            Blackboard.hasActiveQuery = true;
        }

        Blackboard.lastSyncTimestamp = Time.time;

        GuideAgentBase targetAgent = GetAgent(targetSlot);
        if (targetAgent != null && targetAgent.enabled)
        {
            targetAgent.ReceiveSharedState(Blackboard);
            await targetAgent.HandleQueryAsync(Blackboard.activeQuery, Blackboard);
        }
    }

    /// <summary>
    /// Keeps all agents on the same page by pushing the current SharedAgentBlackboard to every agent.
    /// </summary>
    public void BroadcastBlackboardSync()
    {
        foreach (GuideAgentBase agent in agents)
        {
            if (agent != null && agent.enabled)
            {
                agent.ReceiveSharedState(Blackboard);
            }
        }
    }

    /// <summary>
    /// Allows one agent (or AIGuide) to send a message to a single agent or broadcast to all agents.
    /// </summary>
    public void RouteAgentMessage(GuideAgentSlot sender, GuideAgentSlot? recipient, string topic, string payload)
    {
        AgentMessage msg = new AgentMessage
        {
            sender = sender,
            recipient = recipient,
            topic = topic,
            payload = payload,
            timestamp = Time.time
        };

        Blackboard.recentMessages.Add(msg);
        if (Blackboard.recentMessages.Count > maxMessageHistory)
        {
            Blackboard.recentMessages.RemoveAt(0);
        }

        Blackboard.SetNote($"{sender}:{topic}", payload);
        OnMessageRouted?.Invoke(msg);

        foreach (GuideAgentBase agent in agents)
        {
            if (agent == null || !agent.enabled) continue;
            if (agent.AgentSlot == sender) continue;

            if (!recipient.HasValue || recipient.Value == agent.AgentSlot)
            {
                agent.ReceiveAgentMessage(msg, Blackboard);
            }
        }
    }

    // Methods below for handling turns and keeping non-speech agents tracked
    public int BeginTurn(float queryStartTime)
    {
        CurrentTurnId++;
        CurrentQueryStartTime = queryStartTime;
        CurrentSpeechStopTime = -1f;
        return CurrentTurnId;
    }

    public void MarkSpeechStopped(float speechStopTime)
    {
        CurrentSpeechStopTime = speechStopTime;
    }

    public void RecordInferenceLog(GuideAgentSlot slot, string label, string summaryText, int turnId = -1)
    {
        int resolvedTurnId = turnId >= 0 ? turnId : CurrentTurnId;
        float now = Time.time;

        var entry = new AgentInferenceLogEntry
        {
            turnId = resolvedTurnId,
            agentSlot = slot,
            agentLabel = label,
            unityTime = now,
            isoTimestampUtc = DateTime.UtcNow.ToString("o"),
            elapsedSinceQueryStartSec = CurrentQueryStartTime >= 0f ? now - CurrentQueryStartTime : -1f,
            elapsedSinceSpeechStopSec = CurrentSpeechStopTime >= 0f ? now - CurrentSpeechStopTime : -1f,
            summaryText = summaryText
        };

        InferenceLogs.Add(entry);
        Debug.Log(
            $"[AgentLog][Turn {resolvedTurnId}] {label} @ t={now:F2}s ({entry.isoTimestampUtc}) " +
            $"[+{entry.elapsedSinceQueryStartSec:F2}s from press]\n{summaryText}"
        );
    }

    public GuideAgentBase GetAgent(GuideAgentSlot slot)
    {
        return agents.Find(a => a != null && a.AgentSlot == slot);
    }

    public T GetAgent<T>() where T : GuideAgentBase
    {
        return agents.Find(a => a is T) as T;
    }
}