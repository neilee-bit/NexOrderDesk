namespace NexOrderDesk.Core;

/// <summary>1.0 placeholder rows for loading lists (skeletons shaped like the real rows, instead of a spinner).</summary>
public static class Skeletons
{
    public static int[] Six { get; } = Enumerable.Range(0, 6).ToArray();
    public static int[] Ten { get; } = Enumerable.Range(0, 10).ToArray();
}
