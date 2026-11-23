namespace PocketEngine.Presentation;

/// <summary>One viewer lifetime. Generation changes invalidate all work captured in the preceding scope.</summary>
public readonly record struct ViewScope(SessionId SessionId, string? ViewerId, long Generation);
