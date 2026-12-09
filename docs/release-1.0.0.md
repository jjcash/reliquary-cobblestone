# Reliquary Cobblestone 1.0.0

The first stable release pairs the Cobblestone Desktop theme with its Companion. It carries forward the tested 0.45.0 design and workflows, including the Notice Board, Play Next, Playlists, Routines, Library Check, Statistics, References, and local PNG exports. The package IDs and Companion data formats stay the same for upgrades.

## Install or upgrade

1. In Playnite Desktop, open the [theme package](https://github.com/jjcash/reliquary-cobblestone/releases/download/v1.0.0/Reliquary-Cobblestone-1.0.0.pthm) and the [Companion package](https://github.com/jjcash/reliquary-cobblestone/releases/download/v1.0.0/Reliquary-Cobblestone-Companion-1.0.0.pext). Confirm the installation or update prompts and restart when prompted.
2. For a first installation, select **Reliquary Cobblestone** in **Settings → Appearance → General** and restart if prompted.
3. Open **Extensions → Cobblestone → Backup and Diagnostics**. Both versions should read **1.0.0**, with **Matching Cobblestone packages** in the report.

## Backup and recovery

Before upgrading, use Playnite’s **Library** menu to make a backup. Include **Extensions data** for Companion files, **Library files** for game artwork, and **Themes** and **Extensions** to keep copies of the installed add-ons. Use **Restore Backup** from the same menu to recover that backup and follow Playnite’s restart prompt. [Playnite backup documentation](https://api.playnite.link/docs/manual/library/backup.html)

For just the Notice Board and Completion tracking preferences, use **Export Settings** in **Backup and Diagnostics**. **Review Backup** previews a saved settings file before applying it. **Review Last Recovery** opens the recovery copy created by the previous settings restore.

## Compatibility checks

- Playnite Desktop **10.66 and 10.67** passed isolated startup and Companion checks. The broader 10.67 suite also exercised narrow layouts, the theme without the Companion, and a 14,000-game fixture.
- The 10.67 upgrade check opened data written by the packaged 0.45.0 release. It retained the Compact layout, Up Next queue, and recorded session and reopened older Library Progress dates before recording a new point.
- Notice Board rendering was checked at simulated **100%, 125%, and 150%** scaling.
- Optional integration coverage used representative Playnite Achievements and ScreenshotsVisualizer controls and local HowLongToBeat and GameActivity exports. Signed-in provider accounts and multi-week activity from the live library were outside these checks.
