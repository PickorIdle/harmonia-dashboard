# Harmonia Dashboard: the full guide

This guide goes from a fresh download to daily use. New here? Do steps 1 to 3 in order. After that, use it to look things up. The names and numbers in the pictures are made up.

1. [Install](#1-install)
2. [First start](#2-first-start)
3. [Your first load](#3-your-first-load)
4. [A normal day](#4-a-normal-day)
5. [The top bar](#5-the-top-bar)
6. [Overview](#6-overview)
7. [Hunt stats](#7-hunt-stats)
8. [Planner](#8-planner)
9. [Places and hunt reports](#9-places-and-hunt-reports)
10. [Summary](#10-summary)
11. [Shopping](#11-shopping)
12. [Small windows](#12-small-windows)
13. [Alerts](#13-alerts)
14. [Settings](#14-settings)
15. [Using less CPU](#15-using-less-cpu)
16. [Words and signs](#16-words-and-signs)
17. [Questions](#17-questions)

---

## 1. Install

You need Windows 10 or 11 (64-bit) and Google Chrome.

1. On the main page of this project, click **Code**, then **Download ZIP**.
2. Right-click the zip file and choose **Extract all**. Do not start anything from inside the zip.
3. Open the unpacked folder and double-click **Install.cmd**.
4. Wait until it says **Done**. Each line starts with `[ok]`, or with `[!!]` when something needs your attention.
5. Start **Harmonia Dashboard** from the icon on your desktop.

The installer builds the program on your own computer from the code in this project. It downloads nothing and needs no administrator rights.

**Check your display scale.** In Windows, go to **Settings > System > Display > Scale** and set it to **100%**. The dashboard reads numbers from a picture of the game, and that works best at 100%.

## 2. First start

You see four empty places, one for each account.

![The first start](start.png)

**First the settings.** Click the name of an account, or **More > Settings**.

![The settings](settings.png)

- Give each account a name you will recognise.
- Under **Logs in with**, choose **Google** if you use the Google button in the game. Choose **Saved password** if you type an account name and a password.
- If your characters sleep in beds, fill in how much faster they rest. It goes in steps of 2%. Leave it at 0 if you do not use beds.
- Click **Save**.

**Then log in, one game at a time.**

1. Click **Open game** in the first place.
2. Log in as you always do. If you use a password and Chrome asks to save it, say yes. Without that, the dashboard cannot log you in later.
3. Wait until you are in the game, and then do the next one.

You do this once. Each account keeps its own login, apart from your normal Chrome.

**More than four accounts?** Click **+ Team 2** at the top. A team is four accounts, and you can have three teams.

## 3. Your first load

1. Send a team out to hunt, as you normally do in the game.
2. Click **Load info to overview**.
3. Wait a few seconds. The button says "Loading...", then "Reading hunt stats...", and then "Loaded".
4. Open **Overview** and compare a few numbers with the game.

Are they the same? Then everything works. Are numbers missing? See [Questions](#17-questions).

## 4. A normal day

This is one way to use it:

1. **Before the hunt:** look at **Shopping** to see what each character needs. Buy it in the game yourself.
2. **Send the team out** in the game.
3. **During the hunt:** press **Load info to overview** whenever you want fresh numbers. Look at **Hunt stats** to see who does the damage.
4. **When you want to know when to stop:** use the **Planner**.
5. **Before you stop:** open **Places** and press **Save hunt report** if you want to keep or share the hunt.
6. **Afterwards:** compare your hunting grounds in **Places**, and your days in **Summary**.

You do not have to keep the games open. **Update** opens the closed ones, reads them, and closes them again.

## 5. The top bar

| Button | What it does |
|---|---|
| **Team 1**, **Team 2**, **Team 3** | Changes to that team. **Ctrl+1**, **Ctrl+2** and **Ctrl+3** do the same. The others keep hunting |
| **Load info to overview** | Reads the open games on show once: numbers, supplies and hunt stats |
| **Update** | Opens and logs in the closed games of this team one by one, reads all four, and closes again what it opened. Click it again to stop |
| **2 x 2** | The four games of one team |
| **1 large + 3** | One large game and three small ones |
| **All teams** | One open game of each team, side by side |
| **Overview** to **Shopping** | The pages below |
| **Minimize all** | Stops drawing the games to save CPU. The hunts go on |
| **Open all** | Opens the games on show and logs them in, one after the other |
| **Close all** | Closes the games. Your logins are kept |
| **More** | Settings, small windows, drawing speed and links |

If every game of a team was closed, **Update** leaves one of them open. In **All teams** it does one team after the other.

Above each game are small buttons to show it large, to close and reopen it, and to open or close it.

## 6. Overview

![The Overview page](overview.png)

All numbers of your characters in one table: XP per hour, profit per hour, total profit, loot, gold, time left, how long the supplies last, and the level now and at the end of the hunt.

- Below the table are **graphs** of XP and profit per hour. Choose 1 hour, 6 hours, 24 hours or 7 days.
- On the right are your **past hunts**.

The numbers only change when you press **Load info to overview** or **Update**. **Last reading** shows how old they are.

## 7. Hunt stats

Who does the damage, and with what.

![Hunt stats](hunt-stats.png)

At the top are the four characters with their damage per second (DPS) and their share of the team. Click one to see its details.

| Tab | What you see |
|---|---|
| **Damage dealt** | Every spell, rune and weapon: total damage, share, number of uses, average, best hit, criticals and DPS |
| **Damage taken** | Which monsters hurt you, and with what kind of damage |
| **Kills and use** | Monsters defeated, and the spells and fluids used, also per hour |
| **Team** | All four side by side: damage, taken, healed, and damage for each gold piece spent |

**How to load it:** press **Load info to overview** or **Update**, and it comes along for every game that is hunting. **Load hunt stats** on this page reads only the damage, for one team, and is quicker.

The dashboard unfolds "Hunt statistics" in the game for a moment to read it, and folds it again. It never presses "Reset".

**If a game is closed**, its total still comes from a team mate's game and is marked with `~`. Its spells can only be read from its own game.

## 8. Planner

![The Planner page](planner.png)

How much hunting time each character has left, and when it is back at 4, 6 and 8 hours.

- **Click a name** to update that character, or the whole team. A closed game is opened, read and closed again.
- **Start**, **Stop** and **Calculate** answer "what if?". Fill in when a hunt starts or stops, for example `01:00`, and press **Calculate**. Leave **Stop** empty to hunt until the time runs out. **Now** fills in the time of this moment.

Calculating changes nothing in the game.

The planner counts with Premium: 8 hours at most, and 8 hours of rest give back 6. Beds make that faster. Fill in your bed bonus in [Settings](#14-settings), otherwise it counts without beds.

## 9. Places and hunt reports

![The Places page](places.png)

Every place where your teams hunted, with XP and profit per hour to compare.

- Click the head of the XP or profit column to put the best one first.
- Click a place to see its hunts.
- Click a hunt to fill in the place yourself, or to say that there was a double XP event. Hunts with double XP are marked, so that they do not spoil the comparison.
- Click the supplies of a place for the shopping list for 8 hours there.

**Save hunt report** keeps a summary of the hunt that is going on: the place, how long, XP, profit, levels, and the code of each character's combat routine. To get that code, the dashboard opens the routine in each game for a moment.

**All reports** shows what you saved:

- **Copy text** copies one report, ready to paste in Discord.
- **Copy team** copies all hunting grounds of that team as one message, the best XP first.

Reports show the vocation, such as Knight or Druid, and not the name of your character.

## 10. Summary

![The Summary page](summary.png)

Profit, XP, levels and hours for each day or week, as a graph. Choose all teams, one team or one character, and click a column for the details of that day.

## 11. Shopping

A small window with what each character has to buy for the next hunt, and about what it costs.

- Choose **8 hours**, or the hunting time they have now.
- Click the place at the top to choose where they hunt next.
- Click a line when you have bought it, and it is crossed off.
- **Ready to go?** checks hunting time, supplies, gold and blessings.
- **Open list** shows it as a full page.

It works out how much is used per hour from your earlier loads. So load a team once in town and at least once during a hunt. The more often you load, the better it gets.

The dashboard never buys anything. You do that in the game.

## 12. Small windows

Three windows can stay on top of your games. Drag them to where you want them. You find them under **More**.

| Window | What it shows |
|---|---|
| **The numbers** | Time left, XP and profit of the team |
| **The shopping list** | What to buy, and whether the team is ready |
| **The hunt stats** | DPS of each character. Click a character for its best attacks. **Load** reads the damage again |

## 13. Alerts

A message in the corner of your screen, with a sound if you like, when:

- a hunt has ended
- the hunting time is almost up
- a supply is almost gone
- a character is fully rested

Click an alert to go to that game. In **Settings** you choose how early you are warned, and **Show a test** shows what it looks like.

For alerts about a hunt, its game has to be open. It may be minimized.

## 14. Settings

Click the name of an account, or **More > Settings**. You set the accounts for one team at a time.

| Setting | What it means |
|---|---|
| **Account name**, **Colour** | How the account looks in the dashboard |
| **Game size** | In percent. **Keep it at 70**, because the numbers are read best at that size |
| **Mute** | No sound from that game |
| **Logs in with** | **Google** or **Saved password** |
| **% faster rest in the beds** | Your bed bonus, in steps of 2%. For the planner |
| **Teams of four games** | One, two or three teams |
| **Open the games when the dashboard starts** | Opens them minimized |
| **Keep the dashboard on top** | Above all other programs |
| **Energy saver** | Draws at 30 pictures per second instead of 60 |
| **Alerts** | See [Alerts](#13-alerts) |

A change of size, mute or energy saver reopens the games.

## 15. Using less CPU

Four games at once are heavy, and twelve even more. From small to large effect:

1. Leave the **Energy saver** on.
2. Set **More > Drawing speed of games you only watch** to 10 or 5 pictures per second.
3. Press **Minimize all** when you do not need to see the games.
4. Close the games, and press **Update** when you want new numbers.

The hunts go on in all of these cases.

## 16. Words and signs

| Sign | What it means |
|---|---|
| `~` | Worked out, or seen through a team mate. Not read directly |
| `–` | Not known |
| `+` after an amount | At least this much |
| **k**, **m** | Thousand, million |
| **DPS** | Damage per second |
| **Profit** | Loot minus what the supplies cost |

## 17. Questions

**Numbers are missing or stay empty.**
Set the display scale of Windows to 100%, and the game size in Settings to 70. Close windows that are open inside the game, and load again. On some screens letters are drawn differently and cannot be read.

**A game does not log in by itself.**
Check **Logs in with** in Settings. For a password, Chrome has to fill in both fields by itself, so let Chrome save it. Google sometimes asks which account to use. Then you choose it once.

**It stops at "Your characters".**
That account has more than one character. Click the right one and **Enter Game** yourself.

**"Too many login attempts".**
The game only allows so many logins in a while. The dashboard waits two minutes and tries once more. If that fails too, wait some minutes before you try again.

**Does it play for me?**
No. It shows, reads and calculates. It can only click the few buttons listed under [What it clicks](../README.md#what-it-clicks).

**Can I change it, or let an AI assistant do that?**
Yes, the license allows it. Make your own copy, and let your assistant read [AGENTS.md](../AGENTS.md) first. That is a full handover with the rules, the files, and how to build and test. See also [Change it yourself](../README.md#change-it-yourself-also-with-an-ai-assistant). You do not need AI to use the dashboard.

**Is it allowed?**
Games have their own rules about extra programs and about using several accounts. Read the rules of Harmonia Idle and decide for yourself.

**Can it see my password?**
No. Chrome keeps it and fills it in. The dashboard only clicks **Log in** when both fields are filled.

**Where are my numbers?**
In `%USERPROFILE%\HarmoniaDashboard`. Paste that in the address bar of File Explorer. **Never share this folder**, because its `profiles` folder holds your logins.

**How do I move to a new computer?**
Install the dashboard there and start it once. Close it, and copy the files that end in `.xml` from the old folder to the new one. Leave out `profiles` and log in again on the new computer.

**How do I update?**
Close the dashboard, download the new zip and run **Install.cmd** again. Your settings, numbers and logins stay. The version before it is kept as `HarmoniaDashboard.old.exe`.

**My antivirus stops it.**
New programs without a paid signature are sometimes flagged, and it has happened with this one in Windows Defender. Do not turn your antivirus off. All the code is in this project, so you can check it, or have someone check it, before you decide.

**Something else is wrong.**
Look in `dashboard.log` in the same folder. It says what happened and when. If you post it somewhere, check it for names first.
