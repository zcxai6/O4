namespace PCL.Neo.Messages;

public enum LaunchOverlayKind
{
    Hidden,
    Loading,
    Error
}

public sealed record LaunchOverlayMessage(LaunchOverlayKind Kind, string Text = "")
{
    /// <summary>崩溃分析文本，Kind=Error 且分析出结果时非空。</summary>
    public string CrashAnalysis { get; init; } = "";
}
