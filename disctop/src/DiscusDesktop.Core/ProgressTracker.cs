namespace DiscusDesktop.Core;

public enum ProgressState
{
    NotStarted,
    InProgress,
    Finished,
}

/// <summary>Normalizes shelf item statuses to a 3-state progress tracker: Not started / In progress / Finished.</summary>
public static class ProgressTracker
{
    public static ProgressState FromStatus(string? status) =>
        (status ?? "").Trim().ToLowerInvariant() switch
        {
            "started" or "in_progress" or "in progress" or "watching" or "playing" or "reading" => ProgressState.InProgress,
            "finished" or "watched" or "read" or "played" => ProgressState.Finished,
            _ => ProgressState.NotStarted,
        };

    public static string ToStatus(ProgressState state) => state switch
    {
        ProgressState.InProgress => "started",
        ProgressState.Finished => "finished",
        _ => "planned",
    };

    public static string Label(ProgressState state) => state switch
    {
        ProgressState.InProgress => "In progress",
        ProgressState.Finished => "Finished",
        _ => "Not started",
    };

    public static bool MatchesFilter(string? status, string? filter) =>
        (filter ?? "").Trim().ToLowerInvariant() switch
        {
            "" or "all" => true,
            "not_started" or "not started" or "planned" => FromStatus(status) == ProgressState.NotStarted,
            "in_progress" or "in progress" or "started" => FromStatus(status) == ProgressState.InProgress,
            "finished" => FromStatus(status) == ProgressState.Finished,
            _ => true,
        };

    public static bool SupportsProgress(string kind) =>
        kind is OwnedTitle.Movie or OwnedTitle.Game or OwnedTitle.Book or OwnedTitle.BoardGame;
}
