using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DiscusDesktop.App;

/// <summary>The "Memories" visual: the linked photos fill the screen one after another, each drifting slowly closer.</summary>
internal sealed class MemoryView : Grid
{
    private const double Each = 8; // seconds a photo stays
    private readonly Func<IReadOnlyList<string>> _photos;
    private readonly TextBlock _none = new()
    {
        Text = "Link photos to songs or concerts under Photos, and they show here.", Foreground = Brushes.White, Opacity = 0.7,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };
    private double _left;
    private int _at;
    private string _of = "";
    private bool _busy;

    public MemoryView(Func<IReadOnlyList<string>> photos)
    {
        _photos = photos;
        Background = Brushes.Black;
        ClipToBounds = true;
        Children.Add(_none);
    }

    public void Draw(double dt, bool playing)
    {
        if (!playing && Children.Count > 1)
            return;
        _left -= dt;
        var photos = _photos();
        var of = string.Join("\n", photos);
        if (of != _of)
            (_of, _at, _left) = (of, 0, 0); // another song: its own photos at once
        _none.Visibility = photos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (photos.Count == 0)
        {
            Children.RemoveRange(1, Children.Count - 1);
            return;
        }
        if (_left > 0 || _busy)
            return;
        _left = Each;
        _ = Next(photos[_at++ % photos.Count]);
    }

    private async Task Next(string asset)
    {
        _busy = true;
        var source = await PhotosWindow.Picture(asset, large: true);
        _busy = false;
        if (source is null)
            return;
        var image = new Image { Source = source, Stretch = Stretch.UniformToFill, RenderTransformOrigin = new Point(0.5, 0.5) };
        var grow = new ScaleTransform(1.03, 1.03);
        image.RenderTransform = grow;
        Children.Add(image);
        while (Children.Count > 3) // the one going, the one coming, and the note
            Children.RemoveAt(1);
        if (!Motion.ShouldAnimate(this))
            return;
        image.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromSeconds(1.2)));
        var closer = new DoubleAnimation(1.03, 1.15, TimeSpan.FromSeconds(Each + 2));
        grow.BeginAnimation(ScaleTransform.ScaleXProperty, closer);
        grow.BeginAnimation(ScaleTransform.ScaleYProperty, closer);
    }
}
