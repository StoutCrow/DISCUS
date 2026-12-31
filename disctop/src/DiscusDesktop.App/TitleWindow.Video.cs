using DiscusDesktop.Core;

namespace DiscusDesktop.App;

// Playing the movie or show on this page (TitleVideo).
public partial class TitleWindow
{
    internal bool Shows(OwnedTitle title) => _was is { } was && was.Key == title.Key;

    /// <summary>After it was played: its place and status as they are now. What was typed and not saved stays.</summary>
    internal void Refresh()
    {
        if (_was is not { } was)
            return;
        var typed = Typed();
        if (typed is not null && typed.Key == was.Key && typed.Tv == was.Tv && NotesProblem() is null && ChangedNotes().Count == 0)
            Open(was.Kind, was);
        else
            ShowVideo();
    }

    private void ShowVideo() => VideoPart.Show(_main, _was is { Kind: OwnedTitle.Movie } ? _was : null);

    /// <summary>One filled button on the page: Play when there is something to play, else Save.</summary>
    private void VideoPart_Playable(bool playable)
    {
        SaveButton.SetResourceReference(BackgroundProperty, playable ? "ButtonBg" : "AccentBrush");
        SaveButton.SetResourceReference(ForegroundProperty, playable ? "TextFg" : "OnAccentFg");
    }
}
