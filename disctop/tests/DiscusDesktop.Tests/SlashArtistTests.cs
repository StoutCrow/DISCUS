using DiscusDesktop.Core.Local;
using DiscusDesktop.Core.Metadata;

namespace DiscusDesktop.Tests;

public class SlashArtistTests
{
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void ASlashInAnArtistsNameStays(byte version)
    {
        var folder = Directory.CreateTempSubdirectory("discus-slash").FullName;
        try
        {
            var song = Path.Combine(folder, "song.mp3");
            var frame = new byte[417]; // one silent MPEG frame, enough for TagLib
            (frame[0], frame[1], frame[2]) = (0xFF, 0xFB, 0x90);
            File.WriteAllBytes(song, Enumerable.Range(0, 20).SelectMany(_ => frame).ToArray());
            using (var file = TagLib.File.Create(song))
            {
                ((TagLib.Id3v2.Tag)file.GetTag(TagLib.TagTypes.Id3v2, true)).Version = version;
                file.Tag.Performers = ["AC/DC"];
                file.Tag.AlbumArtists = ["AC/DC"];
                file.Save();
            }
            var track = LocalLibraryScanner.ReadTrack(song)!;
            Assert.Equal("AC/DC", track.Artist);
            Assert.Equal("AC/DC", track.AlbumArtist);
            SongInfoWriter.Save(song, new SongChanges(Artist: "AC/DC", Title: "Thunder"), Path.Combine(folder, "backups"));
            Assert.Equal("Thunder", LocalLibraryScanner.ReadTrack(song)!.Title);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
