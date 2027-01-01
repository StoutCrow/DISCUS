# Shared between the phone and TV apps

- `core/`: the two library modules. Both apps' `settings.gradle` point here.
- `app/src/`: source files the two apps had as identical copies. Each app compiles them with its own files,
  through the `srcDirs` lines in its `ultrasonic/build.gradle`.

A change here changes both apps, so build both. A file that has to differ moves back into each app's own
`ultrasonic/src`.
