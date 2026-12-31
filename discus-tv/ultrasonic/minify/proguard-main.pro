-dontobfuscate

### Don't remove subsonic api serializers/entities
-keep class org.moire.ultrasonic.api.subsonic.** { *; }

## Don't remove the domain models
-keep class org.moire.ultrasonic.domain.** { *; }

## Don't remove the imageloader
-keep class org.moire.ultrasonic.imageloader.** { *; }
-keep class org.moire.ultrasonic.provider.AlbumArtContentProvider { *; }

## The play queue is saved with Java serialization (PlaybackStateSerializer). R8 drops the
## unread serialVersionUID field, so the stored queue stops matching and is lost on update.
-keep class org.moire.ultrasonic.service.PlaybackState { *; }
-keepclassmembers class * implements java.io.Serializable {
    static final long serialVersionUID;
    private static final java.io.ObjectStreamField[] serialPersistentFields;
    private void writeObject(java.io.ObjectOutputStream);
    private void readObject(java.io.ObjectInputStream);
    java.lang.Object writeReplace();
    java.lang.Object readResolve();
}

## Don't remove NowPlayingFragment
-keep class org.moire.ultrasonic.fragment.NowPlayingFragment { *; }
