using System.Threading.Tasks;
using UnityEngine;

public abstract class GuideAgentBase : MonoBehaviour
{
    [Header("Agent Identity")]
    [SerializeField] private GuideAgentSlot agentSlot = GuideAgentSlot.UserStateInference;
    [SerializeField] private string agentLabel = "Agent Template";

    [Header("Starting Instructions")]
    [TextArea(4, 12)]
    [SerializeField] protected string startingInstructions = "Enter starting system/role instructions for this agent.";

    protected GuideAgentMaster Master { get; private set; }
    protected SharedAgentBlackboard CurrentBlackboard { get; private set; }

    // Provide universal access to config/API keys once loaded by GuideAgentMaster
    protected ConfigData ApiKeys => Master != null ? Master.LoadedConfig : null;
    protected string OpenAIApiKey => ApiKeys != null ? ApiKeys.APIKey : string.Empty;

    public GuideAgentSlot AgentSlot => agentSlot;
    public string AgentLabel => agentLabel;

    public string StartingInstructions
    {
        get => startingInstructions;
        set => startingInstructions = value;
    }

    public virtual void InitializeAgent(GuideAgentMaster masterOrchestrator)
    {
        Master = masterOrchestrator;
        if (masterOrchestrator != null)
        {
            CurrentBlackboard = masterOrchestrator.Blackboard;
        }
        OnAgentInitialized();
    }

    protected virtual void OnAgentInitialized() { }

    // Allows the guide agents to access and set the blackboard
    protected void SetCurrentBlackboard(SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
    }

    /// <summary>
    /// Called whenever the master orchestrator synchronizes shared state so all agents stay aligned.
    /// </summary>
    public virtual void ReceiveSharedState(SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
    }

    /// <summary>
    /// Called when another agent (or the master) sends a direct or broadcast message.
    /// </summary>
    public virtual void ReceiveAgentMessage(AgentMessage message, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
    }

    /// <summary>
    /// Main entry point when a user query is dispatched with the latest synced state.
    /// </summary>
    public virtual Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Helper for sending an inter-agent message through the master orchestrator.
    /// </summary>
    protected void SendToAgent(GuideAgentSlot? recipient, string topic, string payload)
    {
        Master?.RouteAgentMessage(agentSlot, recipient, topic, payload);
    }

    /// <summary>
    /// Helper for writing a shared note onto the master blackboard for other agents to read.
    /// </summary>
    protected void WriteSharedNote(string key, string value)
    {
        if (Master == null) return;
        Master.Blackboard.SetNote(key, value);
        Master.BroadcastBlackboardSync();
    }
}