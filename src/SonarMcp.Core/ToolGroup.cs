namespace SonarMcp.Core;

/// <summary>Tool groups as shown on the "Tools &amp; permissions" page.</summary>
public enum ToolGroup
{
    System,
    Overview,
    Findings,
    Comments,
    Status,
}

public static class ToolGroupNames
{
    public static string Display(this ToolGroup group) => group.ToString();

    /// <summary>Write groups (Phase 2): default mode Blocked, switched on with Allowed or Ask.</summary>
    public static bool IsWrite(this ToolGroup group) => group is ToolGroup.Comments or ToolGroup.Status;
}
