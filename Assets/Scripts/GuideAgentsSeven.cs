using System.Threading.Tasks;
using UnityEngine;

public class Agent01_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent1);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 1 (Template)");
        startingInstructions = "[Agent 1 Starting Instructions]\nDefine Agent 1's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 1 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent02_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent2);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 2 (Template)");
        startingInstructions = "[Agent 2 Starting Instructions]\nDefine Agent 2's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 2 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent03_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent3);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 3 (Template)");
        startingInstructions = "[Agent 3 Starting Instructions]\nDefine Agent 3's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 3 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent04_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent4);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 4 (Template)");
        startingInstructions = "[Agent 4 Starting Instructions]\nDefine Agent 4's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 4 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent05_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent5);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 5 (Template)");
        startingInstructions = "[Agent 5 Starting Instructions]\nDefine Agent 5's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 5 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent06_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent6);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 6 (Template)");
        startingInstructions = "[Agent 6 Starting Instructions]\nDefine Agent 6's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 6 task logic here.
        return Task.CompletedTask;
    }
}

public class Agent07_Template : GuideAgentBase
{
    private void Reset()
    {
        typeof(GuideAgentBase)
            .GetField("agentSlot", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, GuideAgentSlot.Agent7);
        typeof(GuideAgentBase)
            .GetField("agentLabel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.SetValue(this, "Agent 7 (Template)");
        startingInstructions = "[Agent 7 Starting Instructions]\nDefine Agent 7's role, constraints, and task rules here.";
    }

    public override Task HandleQueryAsync(string query, SharedAgentBlackboard blackboard)
    {
        CurrentBlackboard = blackboard;
        // TODO: Add Agent 7 task logic here.
        return Task.CompletedTask;
    }
}