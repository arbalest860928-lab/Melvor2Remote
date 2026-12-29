namespace Melvor2Remote.Core;

/// <summary>The version set in Melvor2Remote.csproj, which is the only place it is written.</summary>
public static class ModVersion
{
    public static string Current { get; } = typeof(ModVersion).Assembly.GetName().Version?.ToString(3) ?? "";
}
