using System.IO;
using System.Reflection;
using System.Windows;

namespace DiscusDesktop.App;

/// <summary>What Disctop asks of the Get music add-on.</summary>
public interface IGetMusic
{
    /// <summary>Its page while there is one, open or left.</summary>
    Window? Page { get; }

    void Open();

    /// <summary>Opens the page and searches there; nothing downloads until it is picked. False while it is busy.</summary>
    bool FindSong(string artist, string title);

    /// <inheritdoc cref="FindSong"/>
    bool FindAlbum(string artist, string album);

    /// <summary>Why the app must not close right now, or null.</summary>
    string? Busy { get; }

    /// <summary>What its topic in Settings shows.</summary>
    UIElement Settings();
}

/// <summary>Get music is an add-on: a file beside the app that package.ps1 builds in. Without it nothing of it shows.</summary>
internal static class AddOns
{
    internal static IGetMusic? GetMusic { get; private set; }

    /// <summary>Why an add-on that is there could not be used.</summary>
    internal static string? Problem { get; private set; }

    internal static void Load(MainWindow main)
    {
        var file = Path.Combine(AppContext.BaseDirectory, "addons", "DiscusDesktop.GetMusic.dll");
        if (!File.Exists(file))
            return;
        try
        {
            var addOn = Assembly.LoadFrom(file);
            // it uses the inside of the app, so one made for another build could fail at any later moment
            if (MadeFor(addOn) != MadeFor(typeof(AddOns).Assembly))
                throw new InvalidOperationException("It was made for another build of Disctop.");
            GetMusic = (IGetMusic)Activator.CreateInstance(addOn.GetTypes().Single(t => t.IsClass && t.IsAssignableTo(typeof(IGetMusic))), main)!;
        }
        catch (Exception ex) // whatever is wrong with an add-on, the app itself has to start
        {
            Problem = "The Get music add-on could not be loaded. " + ((ex as TargetInvocationException)?.InnerException ?? ex).Message;
        }
    }

    private static string? MadeFor(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "AppCommit")?.Value;
}
