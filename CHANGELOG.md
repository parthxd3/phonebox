# Changelog

## Unreleased

## 0.11.0 — 2026-12-04

- **Connect a phone:** a button that is always in the header of Settings opens one guide for pairing. It turns Wi-Fi
  pairing on (and restarts XDDocK) when it is off, shows the QR code, waits for the phone and confirms when it is
  connected; the USB steps are in the same guide. It opens by itself the first time when no phone is connected.
- **Phone app updates without a cable:** the PC app offers the phone app file (APK) to its phones, and the phone
  downloads it over its normal link (Wi-Fi or USB), checks its SHA-256 and installs it. Settings › Updates has a new
  **Phone app updates** card: a switch for phones to do this by themselves (on by default), **Send to phone now**, and
  **Choose APK file**. The file is the one chosen there, else the newest `XDDocK-<version>.apk` in the folder of
  `XDDocKAgent.exe`, else the APK of the latest GitHub release. The first time, the phone asks you to allow XDDocK to
  install apps; from Android 12 later updates need no tap, older Android shows its install prompt. Android only
  accepts a file signed with the same key as the installed app, and never an older version. On Android 10 and newer
  the panel may need to be opened again after an update (a notification offers it).
- **New look for Settings and the website:** graphite surfaces with one violet accent, in light and dark. The
  website is now a product page with download buttons, the live demo, the three steps to connect and a FAQ.
- **Phone panel:** small dim text is easier to read, the glow behind the widgets is quieter, and the **XDDocK violet**
  theme uses the same graphite and violet as Settings. The default theme and accent are unchanged.
- **Docs:** links to people and to other projects are removed from the README files and the website (the lists of
  community add-ons and thanks, the badge row, the code signing section). Links to the tools XDDocK works with stay.

## 0.10.9 — 2026-12-03

First XDDocK release. XDDocK is based on PhoneBox 0.10.9 by Ersin KOÇ (MIT licence); this release renames the
project and adds the following.

- **XDDocK name everywhere:** the desktop agent (`XDDocKAgent.exe`), the Android app (package `com.xddock.deskpanel`),
  the installers, the settings folder and the docs. It installs next to PhoneBox as a separate app, not as an update.
- **New widgets:** **Dice** (1 to 6 dice of 2 to 100 sides, or a coin flip; fair rolls from the phone's secure random
  source), **Habit streak** (tap once a day; days in a row and the last seven days) and **Scoreboard** (two sides, tap
  to add a point, an optional score to win).
- **New templates:** **Game night** (scoreboard, dice, timer, stopwatch, counter) and **Habits** (two habit streaks,
  water intake, breathing, checklist, quote).
- **New theme:** **XDDocK violet** in Settings › Display › Theme.
- The new widgets, templates and theme are translated into all 24 interface languages (`locale-zz-xddock.js`).
- **Build scripts for Windows:** `build-exe.bat` (the PC app as one self-contained exe, plus an installer when Inno
  Setup is installed), `build-apk.bat` (the Android app) and `build-hostinger.bat` (the website and live demo as a zip
  to extract into `public_html`). All three write to `dist\`. `build-apk.bat` picks a JDK from 17 to 23 by itself,
  since the Gradle in use cannot run on newer Java.
- `nuget.config` in the repository, so the agent builds on machines whose NuGet settings have no package source.
