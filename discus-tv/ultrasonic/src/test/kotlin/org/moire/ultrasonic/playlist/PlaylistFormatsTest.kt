package org.moire.ultrasonic.playlist

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class PlaylistFormatsTest {
    private val base = "/storage/EC95-4FBB/Music/Lists"

    @Test
    fun `windows drive, unc, file url and dot dot paths`() {
        PlaylistPaths.resolve("D:\\Music\\Band\\a.mp3", base) shouldBeEqualTo "D:/Music/Band/a.mp3"
        PlaylistPaths.resolve("d:/Music/../a.mp3", base) shouldBeEqualTo "d:/a.mp3"
        PlaylistPaths.resolve("\\\\nas\\share\\Music\\a.mp3", base) shouldBeEqualTo
            "//nas/share/Music/a.mp3"
        PlaylistPaths.resolve("file:///D:/My%20Music/a.mp3", base) shouldBeEqualTo
            "D:/My Music/a.mp3"
        PlaylistPaths.resolve("file:///storage/x/A%26B+C.mp3", base) shouldBeEqualTo
            "/storage/x/A&B+C.mp3"
        PlaylistPaths.resolve("../../../../../a.mp3", base) shouldBeEqualTo "/a.mp3"
        PlaylistPaths.resolve("Caf\u00e9/a.mp3", base) shouldBeEqualTo "$base/Caf\u00e9/a.mp3"
        PlaylistPaths.resolve("Cafe\u0301/a.mp3", base) shouldBeEqualTo "$base/Caf\u00e9/a.mp3"
        PlaylistPaths.isAbsolute("C:\\x").shouldBeTrue()
        PlaylistPaths.isAbsolute("sub\\x").shouldBeFalse()
        PlaylistPaths.isStream("https://radio.example/stream").shouldBeTrue()
        PlaylistPaths.isStream("file:///x.mp3").shouldBeFalse()
    }

    @Test
    fun `m3u with extinf, line endings, bom and streams`() {
        val text =
            "\uFEFF#EXTM3U\r#PLAYLIST:Road trip\r#EXTINF:215 tvg-id=\"x\",Some Band - One\r" +
                "D:\\Music\\One.mp3\r\n#EXTINF:-1,Plain title\n../Two.flac\n" +
                "http://radio.example/stream\n#EXTALB:Alb\n#MBID:abc\n#DISCUS-SONGID:srv 9\nThree.mp3\n"
        val parsed = PlaylistParser.parse(text, PlaylistFormat.M3U, base)
        parsed.name shouldBeEqualTo "Road trip"
        parsed.streamsIgnored shouldBeEqualTo 1
        parsed.entries.map { it.path } shouldBeEqualTo
            listOf("D:/Music/One.mp3", "/storage/EC95-4FBB/Music/Two.flac", "$base/Three.mp3")
        parsed.entries[0].let {
            it.artist shouldBeEqualTo "Some Band"
            it.title shouldBeEqualTo "One"
            it.durationSec shouldBeEqualTo 215
        }
        parsed.entries[1].durationSec.shouldBeNull()
        parsed.entries[1].title shouldBeEqualTo "Plain title"
        parsed.entries[2].let {
            it.album shouldBeEqualTo "Alb"
            it.mbid shouldBeEqualTo "abc"
            it.songId shouldBeEqualTo "srv 9"
        }
    }

    @Test
    fun `file with only the header is empty`() {
        PlaylistParser.parse("#EXTM3U\n", PlaylistFormat.M3U, base).entries.isEmpty().shouldBeTrue()
    }

    @Test
    fun `pls with gaps and mixed case keys`() {
        val text =
            "[playlist]\r\nFILE1=C:\\a.mp3\r\ntitle1=Band - A\r\nLength1=200\r\nfile3=b.mp3\r\n" +
                "File4=http://x/y\r\nNumberOfEntries=4\r\nVersion=2\r\n"
        val parsed = PlaylistParser.parse(text, PlaylistFormat.PLS, base)
        parsed.entries.map { it.path } shouldBeEqualTo listOf("C:/a.mp3", "$base/b.mp3")
        parsed.entries[0].artist shouldBeEqualTo "Band"
        parsed.entries[0].durationSec shouldBeEqualTo 200
        parsed.streamsIgnored shouldBeEqualTo 1
        PlaylistFormat.fromFileName("X.PLS") shouldBeEqualTo PlaylistFormat.PLS
        PlaylistFormat.fromFileName("x.m3u8") shouldBeEqualTo PlaylistFormat.M3U
    }

    @Test
    fun `encoding detection utf8 then windows 1252`() {
        val utf8 = "Caf\u00e9 \u2013 \u00fc".toByteArray(Charsets.UTF_8)
        PlaylistDecoder.decode(utf8).text shouldBeEqualTo "Caf\u00e9 \u2013 \u00fc"
        PlaylistDecoder.decode(utf8).charset shouldBeEqualTo Charsets.UTF_8
        val bom = byteArrayOf(0xEF.toByte(), 0xBB.toByte(), 0xBF.toByte()) + "x".toByteArray()
        PlaylistDecoder.decode(bom).text shouldBeEqualTo "x"
        // 0xE9 alone is not valid UTF-8: Windows-1252 gives an e with acute
        val latin =
            byteArrayOf('C'.code.toByte(), 'a'.code.toByte(), 'f'.code.toByte(), 0xE9.toByte())
        PlaylistDecoder.decode(latin).text shouldBeEqualTo "Caf\u00e9"
        PlaylistDecoder.decode(latin).charset.name().lowercase() shouldBeEqualTo "windows-1252"
        val utf16 = byteArrayOf(0xFF.toByte(), 0xFE.toByte()) + "ab".toByteArray(Charsets.UTF_16LE)
        PlaylistDecoder.decode(utf16).text shouldBeEqualTo "ab"
    }

    @Test
    fun `writer output reads back`() {
        val entries = listOf(
            PlaylistEntry(
                path = "Band/Album/One.mp3",
                title = "One",
                artist = "Band",
                durationSec = 215,
                mbid = "m1"
            ),
            PlaylistEntry(path = "Band/Two.mp3", title = "Two\nline", songId = "7")
        )
        val text = PlaylistWriter.writeM3u8("My list", entries) { it.path.orEmpty() }
        text.startsWith(
            "#EXTM3U\n#PLAYLIST:My list\n#EXTINF:215,Band - One\n#MBID:m1\nBand/Album/One.mp3\n"
        ).shouldBeTrue()
        val back = PlaylistParser.parse(text, PlaylistFormat.M3U, "/root")
        back.name shouldBeEqualTo "My list"
        back.entries.map { it.path } shouldBeEqualTo
            listOf("/root/Band/Album/One.mp3", "/root/Band/Two.mp3")
        back.entries[0].mbid shouldBeEqualTo "m1"
        back.entries[1].songId shouldBeEqualTo "7"
        back.entries[1].title shouldBeEqualTo "Two line"
        back.entries[1].durationSec.shouldBeNull()

        val pls = PlaylistWriter.writePls(entries) { it.path.orEmpty() }
        val backPls = PlaylistParser.parse(pls, PlaylistFormat.PLS, "/root")
        backPls.entries.map { it.path } shouldBeEqualTo
            listOf("/root/Band/Album/One.mp3", "/root/Band/Two.mp3")
        backPls.entries[0].durationSec shouldBeEqualTo 215
    }

    @Test
    fun `path rules map another system's folders and are suggested from the entries`() {
        val rules = listOf(PathRule("D:/Music", "/storage/ABCD-1234/Music"))
        PathRules.apply("d:/music/Band/a.mp3", rules) shouldBeEqualTo
            "/storage/ABCD-1234/Music/Band/a.mp3"
        PathRules.apply("/other/a.mp3", rules) shouldBeEqualTo "/other/a.mp3"
        PathRules.apply("D:/MusicBox/a.mp3", rules) shouldBeEqualTo "D:/MusicBox/a.mp3"
        val suggested = PathRules.suggest(
            listOf("D:/Music/A/1.mp3", "D:/Music/B/2.mp3"),
            listOf("/storage/ABCD-1234/Music")
        )
        suggested shouldBeEqualTo listOf(PathRule("D:/Music", "/storage/ABCD-1234/Music"))
        PathRules.suggest(
            listOf("/storage/ABCD-1234/Music/A/1.mp3"),
            listOf("/storage/ABCD-1234/Music")
        ) shouldBeEqualTo
            emptyList()
        PathRule.decodeAll(PathRule.encodeAll(rules)) shouldBeEqualTo rules
        PlaylistPaths.relativeTo("/a/b/c.mp3", "/a") shouldBeEqualTo "b/c.mp3"
        PlaylistPaths.relativeTo("/x/c.mp3", "/a").shouldBeNull()
    }
}
