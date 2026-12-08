# FluxGet Android 0.2.0-alpha.3 — TEST ONLY

Two alternative ARM64 Android 10+ APKs:
- Lite: direct HTTPS file downloads and share/paste links, no Python, yt-dlp or FFmpeg bundled.
- Full: original video/audio extraction, quality options, background service and direct files.

Lite links to the official Full release if media extraction is needed. Both editions use the same application ID and version code, and are signed with the same debug certificate within one CI run. Installing Full replaces Lite (not an in-app plug-in); users must explicitly approve the APK install. Different CI runs or earlier debug APKs may have a different certificate, requiring uninstall/reinstall and risking loss of private app data. Back up important data first. Public Downloads paths are unchanged.

Lite uses code/resource shrinking. Full uses the established unminified debug build for compatibility: the prior Full shrink attempt failed on optional Java desktop and archive classes. No missing-class warnings are suppressed. CI checks signatures, builds both variants, runs URL unit tests, verifies media payload separation and reports actual APK sizes. The 8 MB Lite target is advisory, not a publication gate; functional correctness and compatibility take precedence. No physical-device test, Play Store signing, performance guarantee or installed-size measurement yet.

Full limitations: one video job, unverified resume/background behavior, no playlist or advanced history. Some sites require login or DRM and are not supported. Direct files use Android DownloadManager; no explicit direct-download pause/resume controls.

Android module remains GPL-3.0; see LICENSE-GPL-3.0 and THIRD_PARTY_NOTICES.md. Desktop code is unchanged.
