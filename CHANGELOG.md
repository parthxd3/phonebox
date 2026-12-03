# Changelog

## Unreleased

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
