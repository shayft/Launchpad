# Launchpad

A full-screen app launcher for Windows 11, in the style of macOS's Launchpad: every app on pages of icons, folders you make by dragging, and a search that finds apps as you type. It opens with a shortcut and waits in the background, using no processor time while closed.

[简体中文](README.zh-CN.md)

## Get it

1. Download `Launchpad-0.3.0-win-x64.zip` from Releases.
2. Unzip it into a folder where it can stay, such as `Documents\Apps`. There is no installer, and it needs no administrator rights.
3. Double-click `Launchpad.exe`. Windows may say it protected your PC, as Launchpad isn't signed: choose **More info**, then **Run anyway**.

It needs Windows 11, 64-bit (x64).

**To update**, quit Launchpad (right-click its tray icon → Quit), unzip the new version into the same folder, replacing the files, and start it again. Your layout and settings are kept. If you turned on **Over admin windows**, Settings → General may then show **Update** beside it: press it once (Windows asks for administrator rights) so the helper is the new one too.

## The first start

Settings opens on General, showing the shortcut that opens Launchpad: Ctrl+Alt+Space, or if another program already uses it, Ctrl+Shift+Alt+Space or Ctrl+Alt+L. Change it there if you like. Launchpad now starts with Windows and waits in the tray. It adds itself to the Start menu, and **Add to Launchpad** to Explorer's right-click menu (under **Show more options**).

## Using it

- **Open:** the shortcut, the tray icon, or Launchpad in the Start menu (pin it to the taskbar from there). **Close:** Esc, a click on empty space, the Windows key, or opening something.
- **Pages:** swipe sideways on a touchpad, turn the mouse wheel, press Page Up and Page Down, or click the dots.
- **Search:** just type. Apps are found by name, initials and, for Chinese names, pinyin ("wx" finds 微信); by their name in the other language ("计算器" or "jisuanqi" finds Calculator, "wechat" finds 微信) and by their program's name ("cmd", "mspaint"); and with a letter wrong, missing or swapped ("chorme"), or only some of its letters in order ("vscode"). Those guesses come after everything that matches properly, and once you open one after typing something, it counts as a match for that. In the search bar, files from program folders come after apps.
- **Search bar:** press Left Alt twice (or Ctrl, if you choose it in Settings), anywhere, for a small search field at the top of the screen that finds the same things without opening Launchpad, and pages of Windows Settings too ("bluetooth", "wallpaper", "dark mode"). The top row searches Google in Chrome for what you typed (a new tab, or Chrome starts); press Shift+Enter, or click it. Under it, the best matches first: six show, and you can scroll for more. System files never show here (the Launchpad's search still finds them). Up and Down choose, Enter opens (when nothing listed is a sure match, it searches the web), Ctrl+Enter opens the location, Esc closes. Type a web address ("github.com") and Enter opens it. Sites you visit in Chrome are guessed as you type, in grey ("gi" shows github.com): Tab fills one in, then Enter opens it. It doesn't open over a full-screen game or video. Over a window running as administrator, like Task Manager, it opens only with **Over admin windows** turned on in Settings → General: Windows asks once for administrator rights, to set up a small helper that hears Left Alt twice there.
- **Arrange:** drag an icon to move it, or hold it at the screen's edge to take it to another page; the icons after it move up to fill its place, across pages too. Drop it on another to make a folder; click a folder's name to rename it.
- **Right-click Launchpad's icon pinned to the taskbar** for This PC's own commands (This PC, Map network drive, Disconnect network drive, Properties, Manage), then Settings and Quit.
- **Right-click** an icon for Rename, Edit icon, Hide, Remove, Run as admin (for every app Windows can run as administrator, Terminal included) and Open location; empty space for New folder, Add file, Add folder, Hidden and Settings. Hide and Remove can be undone for a few seconds, as long as nothing else changed meanwhile.
- **Add files, folders and shortcuts** with Add file, or with Add to Launchpad in Explorer.
- **A folder you added opens inside Launchpad** as a small Explorer window: the path with back, forward and up; New, Cut, Copy, Paste, Rename, Share and Delete; Sort by, Group by, View and the preview pane; your folders and drives on the left (right-click one for its menu). The folders on the left are yours to choose: right-click a folder and pick **Pin to sidebar**, drag pinned folders up or down to reorder them, and right-click one there to **Unpin** it. As in Explorer, one click picks an item and a double-click opens it; Ctrl+click and Shift+click pick several, or drag a box around them. Right-click anywhere in the list: with something picked you get its menu (Open with, Compress to ZIP file, Copy as path, Copy to, Send to, WinRAR…); with nothing picked, the folder's own (New, Paste, Undo, Open in Terminal…). **Properties** (in the menu, or Alt+Enter) opens inside Launchpad, laid out like Windows' own: rename, Read-only and Hidden, Unblock for a downloaded file, a folder's size and contents, a shortcut's target, and the Details tab; **Windows' Properties** at its bottom left opens Windows' own window for the rest. Explorer's keys work: Ctrl+C, X, V, Z and Y, Delete (to the Recycle Bin, with Undo), F2, Ctrl+Shift+N, Alt+Left and Right, Ctrl+T for a new tab on This PC, and Shift+F10 or the menu key for the menu. Drag files onto a folder to move them (hold Ctrl to copy), or out to another app. Type to find something in it, its subfolders included. The button at the top right, or Ctrl+click on the folder's icon, opens it in Explorer.
- **New apps** appear at the end of the last page with a blue dot. An uninstalled app fades and leaves after a minute; if it comes back within 30 days, it returns to its place.

## This PC search

With [Everything](https://www.voidtools.com/) installed, typing two letters also finds files and folders on your PC; from three letters, also by the first letters of their words or by their words typed together ("wrd" or "weeklyreport" finds weekly_report_draft.docx). Files you'd never open, in programs' and tools' own folders, are left out of the first rows unless you've opened them; Show more lists them after the rest. Launchpad starts Everything when it needs it. Turn it on or off in Settings → Search, and choose folders to put first or leave out.

## Settings

- **General:** theme, language (English or 中文), Start with Windows, tray icon, Explorer menu, the shortcuts (Launchpad's, the search bar's, tap twice with Left Alt, Ctrl or off, and over admin windows), Rebuild icons, Reset layout, Remove from this PC.
- **Appearance:** icons on plates or plain, the Launchpad's own light or dark theme, the grid (6 × 4, 7 × 5 or 8 × 6), a background of your wallpaper or of the blurred windows behind, and whether it covers the taskbar.
- **Search:** This PC search, website guesses (Chrome's history and bookmarks, read on your PC only), folders to put first or leave out, and clearing what you've opened.
- **Hidden items** and **Storage:** export and import your layout, and its backups.

## Your data

Your layout, settings and icon cache are in `%LocalAppData%\Launchpad`; preferences and the error log in `%AppData%\Launchpad`. Launchpad sends nothing anywhere. For the search bar's website guesses it reads Chrome's history and bookmarks on your PC, keeping nothing of them on disk.

## Removing it

Settings → General → **Remove from this PC** takes away its Start menu entry, its Desktop shortcut (to the Recycle Bin), Explorer menu, Start with Windows and the helper for admin windows if you set it up (Windows asks for administrator rights), then quits. Its dialog can delete your layout and settings too. Then delete Launchpad's folder, and unpin it from the taskbar if it was pinned.

## Building it yourself

Install the .NET 10 SDK, and Visual Studio's C++ build tools: Launchpad is compiled ahead of time to plain machine code, so its folder needs no .NET runtime. Then:

```
dotnet publish -c Release -r win-x64 -o publish
```

The layout tests run with `dotnet run --project tools/tests`.

## License

MIT, see [LICENSE](LICENSE). The parts it carries from others are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Launchpad isn't made by, or connected with, Apple or Microsoft.
