namespace DiscusDesktop.Core;

/// <summary>One label of the feature tour: what it points at and what it says.</summary>
public sealed record TourStep(string Key, string Title, string Text);

/// <summary>The short tour of the features: shown once, and again from Settings. The phone, TV and web apps say the same things in
/// the same order, each with the steps it has.</summary>
public static class FeatureTour
{
    public const int Most = 7;

    public static readonly IReadOnlyList<TourStep> Steps =
    [
        new("modes", "Simple and Complex", "Simple is the plain player. Complex adds the visualizer and Analog."),
        new("visualizer", "Visualizer", "Shapes that move with the song, in the full player."),
        new("lyrics", "Lyrics", "The words follow the song as it plays."),
        new("analog", "Analog", "Turns the cover into a record, CD or tape player."),
        new("labels", "Labels", "Tells a single from an album, and a remaster from the original."),
        new("collection", "Collection", "Your albums as records, CDs and tapes on a shelf."),
        new("burn", "Burn a CD", "Tools & mixing puts your songs on a real disc."),
        new("settings", "Settings", "Everything else is here, and so is this tour."),
    ];

    /// <summary>The steps whose control is on the screen, in order. Over the limit, the labels go first: they explain themselves.</summary>
    public static IReadOnlyList<TourStep> Pick(Func<string, bool> onScreen)
    {
        var steps = Steps.Where(s => onScreen(s.Key)).ToList();
        if (steps.Count > Most)
            steps.RemoveAll(s => s.Key == "labels");
        return steps;
    }

    /// <summary>Where the label goes along one side of its control: below it, else above, else beside it, and always inside the
    /// window.</summary>
    public static (double X, double Y) Place(double x, double y, double width, double height, double cardWidth, double cardHeight,
        double windowWidth, double windowHeight, double gap = 12)
    {
        double In(double at, double size, double room) => Math.Max(gap, Math.Min(at, room - size - gap));
        var middle = In(x + width / 2 - cardWidth / 2, cardWidth, windowWidth);
        if (y + height + gap + cardHeight + gap <= windowHeight)
            return (middle, y + height + gap);
        if (y - gap - cardHeight >= gap)
            return (middle, y - gap - cardHeight);
        var right = x + width + gap + cardWidth + gap <= windowWidth;
        return (In(right ? x + width + gap : x - gap - cardWidth, cardWidth, windowWidth), In(y + height / 2 - cardHeight / 2, cardHeight, windowHeight));
    }
}
