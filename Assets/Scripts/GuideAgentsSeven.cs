using System.Threading.Tasks;
using UnityEngine;

public class UserStateInference_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.UserStateInference);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "User State Inference Agent (Template)");
        startingInstructions = "[User State Inference Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 1 task logic here.
        return Task.CompletedTask;
    }
}

public class UserNeedsIdentifier_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.UserNeedsIdentifier);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "User Needs Identifier Agent (Template)");
        startingInstructions = "[User Needs Identifier Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 2 task logic here.
        return Task.CompletedTask;
    }
}

public class PreferenceExtractor_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.PreferenceExtractor);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Preference Extractor Agent (Template)");
        startingInstructions = "[Preference Extractor Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 3 task logic here.
        return Task.CompletedTask;
    }
}

public class PreferenceResolver_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.PreferenceResolver);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Preference Resolver Agent (Template)");
        startingInstructions = "[Preference Resolver Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 4 task logic here.
        return Task.CompletedTask;
    }
}

public class MetaPlanner_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.MetaPlanner);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Meta Planner Agent (Template)");
        startingInstructions = "[Meta Planner Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 5 task logic here.
        return Task.CompletedTask;
    }
}

public class IterativePlanner_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.IterativePlanner);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Iterative Planner Agent (Template)");
        startingInstructions = "[Iterative Planner Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 6 task logic here.
        return Task.CompletedTask;
    }
}

public class ActionGenerator_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.ActionGenerator);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Action Generator Agent (Template)");
        startingInstructions = "[Action Generator Agent Starting Instructions]\nDefine Agent's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        SetCurrentBlackboard(blackboard);
        // TODO: Add Agent 7 task logic here.
        return Task.CompletedTask;
    }
}