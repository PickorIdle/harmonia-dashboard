# Handover for AI assistants

This file is for any AI assistant or coding agent that is asked to change this project, through an MCP server, an editor or a terminal. Read it before you change anything. People can read it too: it is the technical overview of the project.

The user guide is [docs/GUIDE.md](docs/GUIDE.md), the introduction is [README.md](README.md).

## What this is

A Windows desktop program for the browser game Harmonia Idle (`https://harmoniaidle.com/play/`). Up to twelve accounts, in three teams of four, each run in their own real Chrome window with their own profile folder. The dashboard arranges those windows, saves CPU, reads numbers from them, and shows overviews, damage, plans, a shopping list and alerts.

It watches and tells. **It never plays.**

## Rules that must hold

These are design decisions, not accidents. Do not loosen them unless the person you work for clearly asks for it, and tell them what it means.

1. **Never automate the game.** No hunting, walking, buying, selling, moving gold or starting hunts.
2. **Only click what is on the list, and only after the user pressed a button for it:**
   - Login: Continue, Google, Log in (only when Chrome has filled in both fields), Enter Game, Continue watching, Continue in the "you trained" window
   - Hunting time: Character, and its cross
   - Hunt report: Combat routine, Share, Share this routine, Close routine, Close hunt loot (only when it was left open)
   - Hunt stats: "Hunt statistics", to unfold and to fold it. **Never "Reset"**, which stands right below it
   - Never "Keep" and never "Import a routine"
3. **Never see, type, store or show a password.** Chrome fills it in.
4. **Be careful with logins.** One at a time, 2 seconds between clicks, 8 seconds between logins. After "Too many login attempts" everything waits 2 minutes and tries once more. Never retry more often.
5. **Nothing on a timer.** The Overview and the hunt stats only change when the user presses a button. Open games are only watched for the alerts.
6. **No number is better than a wrong number.** The reader gives nothing when it is not certain. Mark what is worked out with `~`.
7. **Send nothing anywhere.** The program itself makes no network connections.
8. **Never commit user data:** `profiles`, `*.xml`, `*.log`, or pictures with real character names. `profiles` holds logins.

## Build

No Visual Studio and no packages. The compiler that comes with Windows builds everything in `src`:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
powershell -ExecutionPolicy Bypass -File build.ps1 -Out C:\temp\test.exe -Define PREVIEW
```

A new file in `src` is picked up by itself.

**It is C# 5 on .NET Framework 4.8.** That compiler does not know newer syntax: no `$"..."`, `?.`, `nameof`, `out var`, `=>` members, tuples or pattern matching. Use `string.Format` or `+`, and `delegate { ... }` or a lambda.

`Install.cmd` starts `install.ps1`, which builds the program into `%USERPROFILE%\HarmoniaDashboard` and makes a shortcut. **Do not run it just to test**: it replaces the version the user has. Test it like this:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Target C:\temp\try -NoShortcut
```

## Test without touching the user's data

Build with `-Define PREVIEW` and set the environment variable `HARMONIA_PREVIEW` to an empty folder before you start it. That copy uses that folder for its data, runs outside the visible screen, and can run beside the real dashboard.

- To see it, ask the window to paint itself (`PrintWindow` with flag 2, or `DrawToBitmap`). A screenshot does not show it. `DrawToBitmap` leaves rich text boxes empty.
- **Do not test clicks in real games.** Put a page of your own in `settings.xml` of the test folder, as `<Url>file:///C:/temp/page.html</Url>`. The preview adds `?g=1` to `?g=12`, so that the page knows which game it is.
- Clicks can get lost on a busy computer. Test that too: every step has to look where the page is, and repeat only what is still to do.
- Stop only test copies that you started yourself, by their process number.
- After a change, at least: build it, open every page with an empty data folder, and check that an older `settings.xml` still loads.

There are no automated tests in this project.

## Where things are

| File | What it does |
|---|---|
| `HarmoniaDashboard.cs` | `Config` (settings), `Tile` (one game window: opening, login, loading), `SettingsDialog`, and `Dashboard` (main window, Load, Update, reports, hunt stats). The program starts at the end of this file |
| `Model.cs` | Shared types: `HuntSnapshot` (one reading), `CharacterView`, `Limits` |
| `HuntReader.cs` | Reads everything from a picture of the window: rates, totals, time, supplies, gold, place, blessing, town |
| `HuntLog.cs` | `history.xml`: readings for the graphs, and the list of hunts |
| `Supplies.cs`, `Goods.cs` | `supplies.xml` and use per hour; pictures, names and prices of supplies |
| `Overview.cs` | The Overview page; `Say` and `Ink` (how numbers are written and drawn); `Party`, the rules for the hunt of one team |
| `Damage.cs`, `HuntStats.cs` | Reading "Hunt statistics", `damage.xml`; the Hunt stats page and small window |
| `Planner.cs` | Hunting time and rest. `HuntPlan` holds the sums and never looks at the clock itself |
| `Places.cs`, `Summary.cs` | Hunting grounds compared; totals per day and week |
| `Report.cs`, `ReportBook.cs`, `ReportsWindow.cs` | `GamePage` (reads words and presses allowed buttons), `reports.xml`, and the window with reports |
| `Shopping.cs`, `ShopWidget.cs` | The shopping list as a page and as a small window |
| `Welcome.cs`, `LoginPage.cs`, `Popup.cs`, `Clicker.cs` | Finding login buttons by their picture, and clicking them |
| `Alerts.cs`, `Reminder.cs`, `Widget.cs` | Alerts, "fully rested", and the small window with numbers. `QuietWindow` is the base of all small windows |
| `FramePacer.cs`, `Front.cs`, `Teams.cs`, `Levels.cs`, `Programs.cs` | Drawing speed, window order, team buttons, level estimate, other programs |

User data is in `%USERPROFILE%\HarmoniaDashboard`: `settings.xml`, `history.xml`, `supplies.xml`, `overview.xml`, `reports.xml`, `damage.xml`, `dashboard.log` and `profiles`. Look in `dashboard.log` first when something is wrong.

## Two ways of reading the game

1. **From a picture** (`HuntReader`). Used for nearly all numbers. It was made for a game size of 70% and a Windows scale of 100%, with window pictures 1112 pixels wide. Letters and icons are compared with stored drawings. On another screen they can look different.
2. **As words** (`GamePage.Words`, through Windows UI Automation, as screen readers do). Used for hunt reports and hunt stats. It is exact, but slower. Chrome only makes these words after somebody asks, so the first look finds nearly nothing. Pieces can vanish while they are read.

For something new, prefer words. A button may only be pressed through `GamePage.Press`, which refuses every name that is not in `GamePage.Allowed`.

## How to add things

- **A page:** make a control like `SummaryPage` or `HuntStatsPage`. In `Dashboard`, create it, add it to `area`, add an `AddLayout` line for its button, and add its key to `PageOpen`, to `Arrange`, and to the list of known layouts in `Config.Load`. Then fill it in `PresentNumbers`.
- **A setting:** add a field with a default to `Config`, so that older files still load, and a control to `SettingsDialog`.
- **A supply:** add its picture, name and price to `Goods.cs`. Ammunition needs `Ammo = true`, and `Bolt = true` for a crossbow. Mana potions need `Mana = true`. Price 0 means not known.
- **After a change that users see:** add it to `CHANGELOG.md` under the date of today, newest first, in plain words. Update `README.md` and `docs/GUIDE.md`, and the pictures in `docs`, with made-up names.

## Facts about the game that the code relies on

- Hunting time is 8 hours at most. A hunt ends for the whole team when one member leaves or runs out of time.
- With Premium, 8 hours of rest give 6 hours of hunting time: 0.75 minutes for each minute. Beds make that faster by a percentage.
- In a hunt the gold stands at the top right. In town it is "Bank balance" on the left.
- Under a supply the game never shows more than "6h+". Beyond that the dashboard works it out from the use per hour.
- "Reset" in the game sets the statistics to zero while the hunt goes on. `HuntLog.FindResets` joins the two halves again.
- In town the page is different, so numbers of the hunt are missing there. That is not an error.

## Things that went wrong before

- An error while showing numbers must never end the program, because that also closes the games. See `TryPresent`.
- After the dashboard is stopped by force, its games run at full speed and can fill the CPU. Close it normally.
- Chrome is started with `--hide-scrollbars`, because a scroll bar that came and went moved the whole page. The side panels are a few pixels wider because of that.
- Files are written to a `.tmp` first and then swapped, so that a crash never leaves half a file. Keep using `SafeFile.Swap`.
- Windows Defender has flagged builds of this program by mistake. When that happens, stop and tell the user. Never try to get around it, and never advise turning protection off.

## Known gaps

- Accounts with more than one character: the user has to choose the character.
- Places with a full stop, brackets, `&`, `:` or accents in their name are not read. The user can set them by hand.
- A supply that was at 0 for a whole hunt is not on the shopping list.
- Some names and prices of supplies are guesses or not known.
- The English version of the game only.

## Style

- Comments say why, in short plain English. No names of real people or characters.
- Words on the screen are short and calm, without technical terms.
- The look is dark blue with gold, from `Theme` and `Ink`. Few numbers, each with a clear label.
- Low CPU use matters: paint only when something changed.

## Before you commit

1. It builds without errors.
2. You tried it in a preview copy, and you say honestly what you did not test.
3. No `.exe`, `.xml`, `.log` or `profiles`.
4. No real names, e-mail addresses, or paths such as `C:\Users\...` of a real person, in text or in pictures.
5. The guide still matches the program, and the change is in `CHANGELOG.md`.

Do not push, publish, or change who can see the project, unless the person you work for asked for that.
