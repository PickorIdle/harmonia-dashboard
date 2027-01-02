# Harmonia Dashboard

**All your Harmonia Idle hunts in one window.**

[Harmonia Idle](https://harmoniaidle.com/play/) is a browser game in which your characters hunt by themselves. With one character that is easy to follow. With a team of four, or with several teams, you keep jumping between windows to see who earns what, who is running out of potions, and when a hunt ends.

Harmonia Dashboard is a free Windows program that puts up to twelve accounts (three teams of four) side by side, reads their numbers, and answers questions such as:

- How much XP and profit does my team make per hour, and where was it better?
- Who does the damage, and with which spells?
- When does this hunt end, and when is everybody rested again?
- What do I have to buy for the next 8 hours, and what does it cost?

It watches and calculates. **It does not play the game for you**: no hunting, walking, buying or selling.

![The Overview page with two teams](docs/overview.png)

**New here?** Go to [Install](#install), and then follow the **[full guide](docs/GUIDE.md)**. It explains every page and button.

This is a fan-made program. It is not made or approved by the makers of Harmonia Idle.

## A look inside

The names and numbers in these pictures are made up.

**Hunt stats:** who does the damage, and with which spells. The small window on the left can stay on top of your games.

![Hunt stats, with the small window on the left](docs/hunt-stats.png)

**Places:** which hunting ground gives the most XP or profit.

![Places compared by XP and profit per hour](docs/places.png)

**Summary:** what you earned each day or week.

![Profit per day for two teams](docs/summary.png)

**Planner:** how long they can still hunt, and when they are rested again.

![Hunting time left and time to rest](docs/planner.png)

## What it does

| Button | What you get |
|---|---|
| **2 x 2**, **1 large + 3**, **All teams** | Your games side by side, in different layouts |
| **Load info to overview** | Reads the numbers and hunt stats of the open games once |
| **Update** | Opens and logs in the closed games of a team, reads the numbers and hunt stats of all four, and closes what it opened |
| **Overview** | XP, profit, loot, gold, time left and supplies for each character, with graphs and past hunts |
| **Hunt stats** | Damage per second of each character, which spells, runes and weapons it comes from, damage taken, kills, and the team compared. Also as a small window on top of the games |
| **Planner** | Hunting time left, and when it is back at 4, 6 and 8 hours |
| **Places** | Your hunting grounds compared by XP and profit per hour, and **Save hunt report** |
| **Summary** | Profit, XP and levels per day and per week |
| **Shopping** | What each character needs to buy for the next hunt, and about what it costs |
| **More** | Settings, small windows that stay on top, drawing speed, and links |

It can also warn you when a hunt ends, when time or supplies run low, and when a character is fully rested.

## What you need

- Windows 10 or 11, 64-bit
- Google Chrome
- Windows display scale at **100%** (Settings > System > Display > Scale)
- About 2.5 GB of free memory for each team of four open games

It was made and tested on a 1920 x 1080 screen with Windows 11 and Chrome 159.

## Install

1. On this page, click **Code**, then **Download ZIP**.
2. Right-click the zip file and choose **Extract all**.
3. Open the unpacked folder and double-click **Install.cmd**.
4. Start **Harmonia Dashboard** from your desktop.

There is no ready-made program in the download. `Install.cmd` builds it on your own computer from the code in `src`, with the compiler that comes with Windows. It downloads nothing and needs no administrator rights.

Windows may say "Windows protected your PC", because the file comes from the internet. `Install.cmd` and `install.ps1` are short text files, so you can read them first. Then choose **More info** and **Run anyway** if you are happy with them.

## First start

1. **Set how you log in.** Click the name of an account, or **More > Settings**. Give each account a name, and choose **Google** or **Saved password** under "Logs in with".
2. **Log in once in each game, one at a time.** Click **Open game** and log in as you always do. If you use a password, let Chrome save it when it asks.
3. **Fill in your bed bonus** in Settings, in steps of 2%, if your characters sleep in beds. Leave it at 0 if they do not. The planner uses it.
4. Click **Load info to overview** and compare a few numbers with the game before you rely on them.

After that, **Open all** and **Update** log your games in again. More than four accounts? Click **+ Team 2** at the top. Each team has its own settings.

The [full guide](docs/GUIDE.md) shows all of this step by step.

## How it works

- **Separate logins.** Each account runs in its own real Chrome window with its own profile folder, so they never mix.
- **Reading numbers.** The dashboard takes a picture of the game window and recognises the numbers in it. When it is not sure, it shows nothing instead of a guess. Numbers marked with `~` are worked out, not read.
- **When it reads.** The Overview and the hunt stats only change when you press a button for it. Open games are also watched for the alerts.
- **Less CPU.** Games you are not looking at are drawn more slowly. The hunts go on as normal.
- **Hunt stats.** These come from the game's own "Hunt statistics". **Load info to overview** and **Update** read them for every game that is hunting. **Load hunt stats** reads only these, for one team, and is quicker. If one game is closed, its total still comes from a team mate's game, marked with `~`, but without its spells.
- **Hunt reports.** For **Save hunt report** it reads the words on the page the way a screen reader does, including the code of your combat routine.

### What it clicks

Only after you press a button for it, the dashboard can click these things in the game, and nothing else:

- **To log in:** Continue, Google, Log in (only when Chrome has filled in both fields), Enter Game, Continue watching, and Continue in the "you trained" window
- **To read the hunting time:** Character, and the cross that closes it
- **For a hunt report:** Combat routine, Share, Share this routine, Close routine, and Close hunt loot if it was left open
- **For the hunt stats:** "Hunt statistics", to unfold it and fold it again. It never presses "Reset".

Games have their own rules about extra programs and about using several accounts. Please read the rules of Harmonia Idle and decide for yourself. You use this at your own risk.

## Your data and privacy

- The dashboard never sees, types or stores your passwords. Chrome does that, in its own profile folders.
- It sends nothing to anyone. Only Chrome itself goes online, to the game and the links you click.
- Everything is kept in one folder on your computer: `%USERPROFILE%\HarmoniaDashboard`

**Never share or upload that folder.** Its `profiles` folder holds your logins. If you want to report a problem, describe it, and check pictures for names before you post them.

## Update or remove

- **Update:** close the dashboard, download the new zip and run `Install.cmd` again. Your settings, numbers and logins stay. What is new is in the [changelog](CHANGELOG.md).
- **Remove:** close the dashboard, then delete the folder `%USERPROFILE%\HarmoniaDashboard` and the icon on your desktop. This also deletes your saved numbers and the logins in it.

## When something does not work

| Problem | What to do |
|---|---|
| Numbers are missing | Set the Windows display scale to 100% and "Game size" in Settings to 70. On some screens letters are drawn differently and cannot be read. |
| It stops at "Your characters" | The account has more than one character. Choose one yourself and click Enter Game. |
| "Too many login attempts" | The game limits logins. The dashboard waits two minutes and tries once more. If that fails too, wait a while. |
| A game asks for something else | The dashboard leaves it to you. Answer it in the game window. |
| "Google Chrome was not found" | Install Chrome in its normal place and start the dashboard again. |
| Antivirus blocks it | New programs without a paid signature are sometimes flagged, and this has happened with this one in Windows Defender. Do not turn your antivirus off. The full code is here, so you can check it, or have someone check it, before you decide. |
| The program could not be built | Check that Windows is 64-bit and up to date. The build needs .NET Framework 4.8, which is part of Windows 11 and recent versions of Windows 10. |
| Something else | `dashboard.log` in the data folder says what happened. |

## Known limits

- It reads the English version of the game.
- Names and prices of supplies were worked out from the game's pictures and hunt costs. Some are guesses, and some prices are not known.
- Names of places with a full stop, brackets, `&`, `:` or accents are not read. You can set the place by hand.
- When the game changes its look, reading can stop working until the code is changed.

## Change it yourself, also with an AI assistant

You do not need AI to install or use the dashboard. But if you want to change something and you work with an AI assistant, for example one that is connected to GitHub through MCP, the project is ready for it:

1. Make your own copy of this project with **Fork**, or download it.
2. Give your assistant access to that copy, and tell it: **Read AGENTS.md first.**
3. Say what you want to change.

[AGENTS.md](AGENTS.md) is a full handover: what the program does, the rules it keeps to, where everything is, how to build and test it safely, and what went wrong before. Many assistants find that file by themselves.

Check what your assistant made before you use it, especially when it has to do with logins or with what the program clicks.

## For programmers

C# 5 and WinForms on .NET Framework 4.8, without packages or Visual Studio. `build.ps1` compiles everything in `src`:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

| File | What it does |
|---|---|
| `HarmoniaDashboard.cs` | Main window, game windows, settings, login steps, Load and Update |
| `HuntReader.cs` | Reads the numbers from a picture of the game |
| `HuntLog.cs`, `Supplies.cs`, `Goods.cs` | Saved readings, supplies, names and prices |
| `Overview.cs`, `Planner.cs`, `Places.cs`, `Summary.cs`, `Shopping.cs` | The pages |
| `Damage.cs`, `HuntStats.cs` | Reading the damage numbers, and the Hunt stats page and small window |
| `Report.cs`, `ReportBook.cs`, `ReportsWindow.cs` | Hunt reports |
| `Welcome.cs`, `LoginPage.cs`, `Popup.cs`, `Clicker.cs` | Finding and clicking the login buttons |
| `Alerts.cs`, `Reminder.cs`, `Widget.cs`, `ShopWidget.cs` | Alerts and small windows |
| `FramePacer.cs`, `Front.cs`, `Teams.cs`, `Levels.cs`, `Programs.cs`, `Model.cs` | Drawing speed, window order, teams, levels and shared types |

To test without touching your own data, build with `-Define PREVIEW` and set the environment variable `HARMONIA_PREVIEW` to an empty folder. That copy runs outside the visible screen.

## License

Made by Pickor. The code is free to use, change and share under the [MIT License](LICENSE). It comes without any warranty.

Harmonia Idle, its name and its pictures belong to their owners. The small item pictures in `src/Goods.cs` are only there to recognise supplies, and the license does not cover them.
