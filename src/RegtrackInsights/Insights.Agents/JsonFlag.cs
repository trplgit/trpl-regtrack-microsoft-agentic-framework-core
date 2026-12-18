namespace Insights.Agents;

/// <summary>Prompt payloads carry a flag only when it is set - a null member is left out of the JSON.</summary>
internal static class JsonFlag
{
    public static bool? OnlyWhenSet(bool value) => value ? value : null;
}
