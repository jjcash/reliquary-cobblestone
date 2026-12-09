# Reliquary Cobblestone Companion

The Desktop add-on supplies Library Check, the Notice Board, game journal, Routines, local post templates, filter tray, launch options, References, Steam link grouping, and the trophy shelf. Version 1.0.0 pairs with Cobblestone 1.0.0. Companion dialogs share the theme's stone background and pixel titles. The trophy shelf resolves the original artwork provided by Playnite Achievements.

Cobblestone groups the native sidebar buttons for Playnite, Companion, and other extensions. Empty groups collapse, and the sidebar uses the same grouping in horizontal and vertical layouts.

Open **Companion Settings** from the Notice Board, Quick Search, or **Extensions → Cobblestone**. Choose Comfortable or Compact layout, select visible Notice Board panels, and configure Completion tracking in the same dialog. Layout changes apply on save and are kept in `companion-settings-v1.json`. The Companion reads earlier Completion tracking settings from `journal.json` until you save a new selection. Hiding a panel keeps its underlying data available.

Open **Backup and Diagnostics** from Companion Settings or **Extensions → Cobblestone**. **Export Settings** saves the current Notice Board and Completion tracking preferences as JSON. **Review Backup** previews the layout, visible panels, and status selection before replacing settings. Completion statuses match by Playnite ID. Each restore saves a recovery copy in the Companion data folder under `settings-recovery`. Use **Review Last Recovery** to preview and restore the previous preferences. **Copy Diagnostics** includes Playnite, theme, and Companion versions, package compatibility, and settings and recovery availability. The Extensions menu entry is also available with Playnite’s default Desktop theme.

## Local data

Open **Quick Search** with **Ctrl+Shift+K** in the main Desktop window, from the toolbar or **Tools** menu, or from **Extensions → Cobblestone**. Search game titles and Companion commands, or start from recent games. Use the arrow keys to choose a result, **Enter** for Details or a command, **Ctrl+Enter** to play an installed game, and **Shift+Enter** to queue a game. Search uses the local Playnite library. Notice Board and Library Check open in themed windows from the launcher.

Named checklists and their checked steps are saved locally under `Routines/<game ID>.json` in the Companion data folder. A game rename preserves its checklists. The **Routines** tab offers blank checklists and templates for pre-session setup, daily objectives, and completion cleanup. Reset clears checkmarks while keeping the steps available. Undo can restore the last reset in the current view while its saved revision still matches.

Use **Auto reset** on each checklist to choose **Manual only**, **Daily**, or **Weekly (Monday)**. Daily and weekly schedules reset at local midnight and preserve your progress until the next boundary when you enable or change them. The Companion applies any reset that came due while Playnite was closed when you next open the checklist or Notice Board. **Routine Reminders** on the Notice Board lists unfinished scheduled checklists and opens them directly.

Pinned preset IDs, completion tracking settings, and the activity log live in the Companion’s data folder. The activity log starts when the Companion begins receiving Playnite events. It stores timestamps and durations for tracked sessions and preserves the Playnite playtime at each recorded completion. The journal reads and writes Notes, User Score, and Completion Status through the Playnite library. PNG previews and exports use local artwork and bundled drawing templates.

Library Check keeps queue, review, and manual exclusion state in `library-check.json` in the Companion data folder. The Playnite Reviewed tag is added only to games you mark reviewed with the tag option selected.

Select a missing **Cover**, **Icon**, or **Background** in Library Check and choose **Copy AI Prompt**. The prompt uses the game’s available title, platform, genre, developer, publisher, release information, and a short description excerpt. It includes dimensions and composition guidance for the selected artwork.

Copy an image and choose **Paste Image** in Library Check, or press **Ctrl+V** while focus is outside a text field. **Apply to Game** or **Replace in Game** saves the pasted preview to the selected artwork slot. **Discard Preview** cancels it.

Choose **Storage** in Library Check or in **Quick Search**. Filter installed games by drive, library, or title, and use **Unknown size only** to find games with no reported size. The totals cover the displayed games. Local drive free space and capacity come from Windows and include all files on the drive. **Uninstall…** asks for confirmation and hands the selected game to Playnite’s uninstall action.

In Library Check, select a local cover, icon, or background and choose **Edit Artwork**. Crop by edge, choose the cropped size, a custom size, or the standard size for that artwork type, and preview fit, background, and frame options. **Use Edited Artwork** brings the result back to Library Check for review. **Replace in Game** saves it. **Undo Artwork Edit** restores the original for the latest applied edit during the current Playnite session.

Up Next saves up to six ordered game IDs in `notice-up-next.json` in the Companion data folder. Right-click a game to add it and use the Notice Board to reorder, launch, or remove it.

Open **Playlists** from the sidebar or Quick Search to create and name ordered game lists. Use **Add from Library** to search by title and select one or more games. The library context menu also offers **Add to Playlist…** for the current selection. Move games up or down, open their Details, play an installed game, or queue it in Up Next. Playlists are saved in `playlists.json` in the Companion data folder. A hidden or removed game keeps its place as an unavailable entry until you remove it from the playlist.

On the **Notice Board**, choose a playlist in **Playlist Spotlight** to show its first six available games in saved order. Play an installed game, open **Details**, use the arrows to reorder the playlist, or use the plus button to add the game to **Up Next**. Choose **No playlist pinned** to unpin it. Spotlight follows playlist edits and remembers the choice between launches. On wide windows, Playlist Spotlight, Up Next, and Routine Reminders share a row in that order.

Play Next offers installed and unplayed filters, a genre picker, and shelves based on game release dates. In **By length**, use **Duration tags** for the existing HowLongToBeat ranges or choose **Time budget**, enter whole minutes, and select a play goal. Time budget uses the full estimate imported in **Statistics → HowLongToBeat** and shows the closest matches that fit. Queue adds a recommendation to the same Up Next list.

Cobblestone Statistics reads the existing Companion activity log. Choose Day, Week, Month, or Year and a date within that period. Weeks follow the first day of the week in your Windows region settings. The chart splits playtime at local midnight and counts only time within the selected dates. **Create Recap** uses the displayed range and totals, adds recorded completion events and up to six most-played games, and labels partial session history. Hidden games retain their tracked totals and appear anonymously.

**Library Overview** uses lifetime totals from Playnite. It shows library counts, completion statuses, libraries, and up to 20 top games with their share of playtime. Average playtime uses games with recorded playtime in Playnite. Installed size adds the reported sizes for installed games and shows how many installed sizes are unknown. Choose **Current library filters** to use Playnite’s existing library results, including any active preset. **Refresh** reads the scope again, and **Include hidden games** includes hidden entries available within that scope.

**Install History** lists installs and uninstalls reported by Playnite and already recorded in the Companion activity log. Filter by the last 7, 30, or 90 local days or all dates, choose an action, and search by game title. The totals follow the filters. Available games open in Details, and events for hidden or removed games appear anonymously. The timeline shows its earliest recorded date.

**Library Progress** charts backlog, completed games, and total game count for the whole visible library or one integration. The Companion starts with the current library and keeps one local snapshot per day in `library-progress-v1.json`, updating today’s snapshot while Playnite Desktop is running with Cobblestone. Use **Recorded date** to inspect a point. Days without a snapshot appear as gaps. Completed counts use the statuses selected in **Completion tracking** when each snapshot was taken, and the backlog counts the remaining visible games.

In **Activity**, use the playtime breakdown to group recorded sessions by game, source, genre, or tag. **Calendar** shows daily playtime by game over 7, 30, or 90 days. The Details **Activity** tab shows the last 30 days and up to ten recent sessions for the selected game.

In the **Session timeline**, choose **Exclude** to leave an individual session out of Cobblestone’s activity totals, calendar, Details activity, Last Session, and recaps. Choose **Undo exclusion** for the most recent exclusion in the current run, or **View excluded → Restore** to bring a session back later. The Companion stores exclusions alongside the original records. Playnite’s lifetime playtime continues to come from the library.

To bring over GameActivity sessions, open **Cobblestone Statistics → Activity → Import History** and choose the **GameActivity** folder containing per-game JSON files, or a copy of that folder. In a standard Playnite installation it is under `ExtensionsData/afbb1a0d-04a1-4d0c-9afa-c6e42ca855b4/GameActivity` inside Playnite’s user-data folder. Review the counts before importing. Files are matched by Playnite game ID. Duplicate or overlapping sessions for the same game are skipped, and the import adds the approved sessions to the Companion’s local history.

**HowLongToBeat** in Cobblestone Statistics shows the six estimate types, filters by library, platform, release year and play state, and compares the selected estimate with lifetime Playnite playtime. Existing HowLongToBeat duration tags are shown separately. To load numeric estimates, open the existing HowLongToBeat add-on’s settings and choose **Data → Export HowLongToBeat data → Export JSON**. Then choose **Import Estimates** in Cobblestone and select the export. The preview matches Playnite IDs and shows skipped rows. Import a fresh export to replace the saved estimate snapshot. [HowLongToBeat library export](https://github.com/Lacro59/playnite-howlongtobeat-plugin/blob/master/source/Services/HltbSettingsLibraryExport.cs)

When ScreenshotsVisualizer is installed and Cobblestone is active, the Companion styles the sidebar’s search, sort and media selectors, table headers, and scrollbar thumbs.

**Create Game Collage** in the game menu uses your current selection. Choose and reorder up to six games, optionally hide the on-image titles, and export square (1080 × 1080) or portrait (1080 × 1350). The recap template selector uses the date selected in Statistics for all four periods. In every template, choose a game icon, a cover, background artwork, or a text-only layout. Use **Copy Image** to paste the preview from the clipboard, **Save PNG** to keep a file, or **Copy Caption** for the editable caption. Recaps, collages, and other posts are previewed and exported locally.

**Advanced Collage** opens from the quick collage editor and uses the selected games. Choose a built-in preset or set the image placement and order, columns, spacing, margins, size, text placement, and framing. Size by the final dimensions or by cell width or height. Regenerate after editing, then zoom, copy, or export the preview. The renderer accepts up to 4096 pixels per side. Framed exports have a solid or textured background.

Details navigation keeps up to 64 recent single-game selections in memory for the current session. The Last session plate shows the duration and local date of the latest tracked session for the selected game.

Personal links and reference labels use Playnite’s existing Links field. Managed reference files are saved in the Companion’s data folder under `References/<game ID>`. Existing path links can be copied into that folder from their References options menu. Searching for a manual sends the selected game name to DuckDuckGo when you click the search button.

PDF reading position, bookmarks, and page notes are saved in the Companion data folder under `PdfReading/<game ID>.json`. The reader identifies the document by its content, so moving or renaming an unchanged file within the same game preserves its reading data. The reader uses the PDF renderer in Windows 10 and 11.

`last-import.json` stores only the latest nonempty group of library-plugin additions observed at a Playnite library update, with game IDs and timestamps. Metadata comparison applies approved fields to one game through the Playnite database. The proposal is temporary.

## Build

Run `Build.ps1` with the Playnite 10.66 installation directory, a .NET Framework Roslyn `csc.exe` (such as the one in Microsoft.Net.Compilers.Toolset 4.8.0), and an output directory. The build finds `Windows.winmd` from the Windows SDK in its usual installation path. Use `-WindowsMetadataPath` to specify a different location. Windows provides the renderer at runtime.

```powershell
./Build.ps1 -PlaynitePath 'C:/Path/To/Playnite' -CompilerPath 'C:/Path/To/csc.exe' -OutputDirectory './build'
```

The script compiles the DLL and uses Playnite's Toolbox to create the extension package. The theme package is built separately with `Toolbox.exe pack` from the theme directory.
