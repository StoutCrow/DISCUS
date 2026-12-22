# Notes for coding agents

After changing code, run these in order, from the repository root:

1. `./gradlew -Pqc ktlintFormat` (reformats what it safely can, which is wanted)
2. `./gradlew ciTest testDebugUnitTest`
3. `./gradlew -Pqc detekt`

Run one Gradle command at a time. Build steps, code layout and known gaps are in [docs/DEVELOPING.md](docs/DEVELOPING.md).
