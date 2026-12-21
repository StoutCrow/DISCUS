package org.moire.ultrasonic.tags

import androidx.media3.common.Metadata
import androidx.media3.common.util.UnstableApi
import androidx.media3.extractor.metadata.id3.BinaryFrame
import androidx.media3.extractor.metadata.id3.TextInformationFrame
import androidx.media3.extractor.metadata.vorbis.VorbisComment
import com.google.common.collect.ImmutableList
import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeNull
import org.junit.Test

@UnstableApi
class FileTagsTest {
    @Test
    fun `popm boundary bytes`() {
        val expected = mapOf(
            0 to null, 1 to 1, 31 to 1, 32 to 2, 95 to 2, 96 to 3, 159 to 3, 160 to 4, 223 to 4,
            224 to 5, 255 to 5
        )
        for ((byte, stars) in expected) RatingMap.fromPopm(byte) shouldBeEqualTo stars
        // what we write reads back as the same stars
        for (stars in 1..5) RatingMap.fromPopm(RatingMap.toPopm(stars)) shouldBeEqualTo stars
        RatingMap.toPopm(null) shouldBeEqualTo 0
    }

    @Test
    fun `fmps and vorbis ratings`() {
        RatingMap.fromFmps("0.8") shouldBeEqualTo 4
        RatingMap.fromFmps("1,0") shouldBeEqualTo 5
        RatingMap.fromFmps("0.5") shouldBeEqualTo 3
        RatingMap.fromFmps("0").shouldBeNull()
        RatingMap.fromFmps("x").shouldBeNull()
        RatingMap.toFmps(4) shouldBeEqualTo "0.8"
        RatingMap.toFmps(null) shouldBeEqualTo "0"
        RatingMap.fromVorbis("4") shouldBeEqualTo 4
        RatingMap.fromVorbis("80") shouldBeEqualTo 4
        RatingMap.fromVorbis("100") shouldBeEqualTo 5
        RatingMap.fromVorbis("0").shouldBeNull()
        RatingMap.fromVorbis("5") shouldBeEqualTo 5
    }

    private fun popm(owner: String, rating: Int, count: Int = 3) = BinaryFrame(
        "POPM",
        owner.toByteArray(Charsets.ISO_8859_1) + byteArrayOf(0, rating.toByte(), count.toByte())
    )

    @Test
    fun `id3 frames give mbid, rating and play count`() {
        val mbid = "b9ad642e-b012-41c7-b72a-42cf4911f9ff"
        val ufid = BinaryFrame(
            "UFID",
            "http://musicbrainz.org".toByteArray() + byteArrayOf(0) + mbid.toByteArray()
        )
        val pcnt = BinaryFrame("PCNT", byteArrayOf(0, 0, 1, 2))
        val values = TagExtractor.fromMetadata(Metadata(ufid, popm("", 196), pcnt))
        values.mbid shouldBeEqualTo mbid
        values.rating shouldBeEqualTo 4
        values.playCount shouldBeEqualTo 258
    }

    @Test
    fun `a popm frame without an owner beats other players' frames`() {
        TagExtractor.fromMetadata(
            Metadata(popm("someone@example.test", 255), popm("", 64))
        ).rating shouldBeEqualTo
            2
        TagExtractor.fromMetadata(
            Metadata(popm("", 64), popm("someone@example.test", 255))
        ).rating shouldBeEqualTo
            2
    }

    @Test
    fun `txxx and vorbis comments`() {
        val mbid = "b9ad642e-b012-41c7-b72a-42cf4911f9ff"
        val txxx = Metadata(
            TextInformationFrame(
                "TXXX",
                "MusicBrainz Track Id",
                ImmutableList.of(mbid.uppercase())
            ),
            TextInformationFrame("TXXX", "FMPS_Rating", ImmutableList.of("0.6"))
        )
        TagExtractor.fromMetadata(txxx).let {
            it.mbid shouldBeEqualTo mbid
            it.rating shouldBeEqualTo 3
        }
        val vorbis =
            Metadata(VorbisComment("musicbrainz_trackid", mbid), VorbisComment("RATING", "100"))
        TagExtractor.fromMetadata(vorbis).let {
            it.mbid shouldBeEqualTo mbid
            it.rating shouldBeEqualTo 5
        }
        TagExtractor.fromMetadata(
            Metadata(VorbisComment("MUSICBRAINZ_TRACKID", "not an id"))
        ).mbid.shouldBeNull()
        TagExtractor.fromMetadata(Metadata()) shouldBeEqualTo FileTagValues()
    }
}
