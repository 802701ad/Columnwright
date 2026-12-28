namespace Columnwright;

// What this program adds to the AI client, which knows nothing of it.

internal sealed partial record AiSettings
{
    /// <summary>
    /// Kilo Gateway's free models, which need no account. They may log what is sent, which the window says.
    /// </summary>
    public static readonly AiSettings Default = new("https://ai-gateway.kilo.ai/api/v1", "kilo-auto/free");

    public static string FilePath => AppFolder.PathOf("ai.json");

    /// <summary>The program's defaults, changed by the user's file at <paramref name="path"/>.</summary>
    public static (AiSettings? Settings, string? Error) Load(string path) => Load(path, Default);
}

internal static partial class AiClient
{
    public const string CopyInstead = "You can also use Copy Prompt to copy the request to your own assistant.";
}
