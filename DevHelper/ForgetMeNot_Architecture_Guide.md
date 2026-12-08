# ForgetMeNot: Complete Architecture & User Guide

This file describes an older Unity layout that talked to Chatty. The app you run is the Windows window in this folder. How ForgetMeNot works now is in [ReadMe.md](../ReadMe.md) and [ForgetMeNotGreetSystem.md](ForgetMeNotGreetSystem.md).

**Version:** 1.0  
**Target Platform:** Unity (.NET Framework 4.7.1, C# 9.0)  
**Purpose:** Real-time Twitch chatter management for streamers

---

## Table of Contents

1. [Overview](#overview)
2. [Core Functionality](#core-functionality)
3. [Architecture & Scripts](#architecture--scripts)
4. [Green Button System](#green-button-system)
5. [Log Parsing & Filtering](#log-parsing--filtering)
6. [State Transitions](#state-transitions)
7. [UI Management](#ui-management)
8. [Persistence & Data Flow](#persistence--data-flow)
9. [Real-Time Synchronization](#real-time-synchronization)
10. [GameObjects & Prefabs](#gameobjects--prefabs)
11. [Setup & Configuration](#setup--configuration)

---

## Overview

**ForgetMeNot** is a Unity-based desktop application that monitors Twitch chat logs (via Chatty) in real-time and provides an intuitive UI for streamers to:
- Track unique chatters without cognitive load
- Quickly greet new viewers (green buttons)
- Mark departing chatters (goodbye buttons)
- Build and copy chat messages for interaction
- Maintain session continuity via JSON persistence

### Key Benefits
- **Automation**: Auto-detect new chatters, parse goodbyes, trigger audio cues
- **Efficiency**: Handle 500+ chatters with optimized UI updates
- **Customization**: Configure greeting/goodbye prefixes, bot lists, poll intervals via Inspector
- **Continuity**: Persist chatter states, peaks, and history across sessions

---

## Core Functionality

### 1. **Real-Time Log Monitoring**
- Polls Chatty log file every 0.5s (configurable)
- Detects new messages, joins, parts, user notices, notifications
- Parses IRC-style format with prefix stripping
- Handles date rollovers automatically

### 2. **Chatter Tracking**
- Maintains unique chatter list (HashSets for O(1) lookups)
- Categorizes by state: Green (ungreeted), Blue (greeted), Grey (goodbye), special (bot, streamer, self)
- Stores first message and full history per chatter
- Tracks in-channel presence via JOIN/PART or message detection

### 3. **Interactive UI**
- Scrollable chatter list with color-coded buttons
- Input fields for typing greetings/goodbyes
- Auto-build buttons (populate up to 20 nicks)
- Undo system for accidental actions
- Right-click modals for message history

### 4. **Audio & Logging**
- Beep for new ungreeted chatters (green)
- Beep for detected goodbye messages
- Internal logs for session tracking
- Per-chatter message history

### 5. **Persistence**
- Saves state to `forgetmenot_data.json` on quit
- Loads on startup to restore chatters, greetings, peaks
- Supports JSON versioning (v1 legacy, v2 current)

---

## Architecture & Scripts

### Script Hierarchy

```
ChattyLogWatcher.cs (Main Coordinator)
??? LogParser.cs (Log Reading & Parsing)
??? ChatterManager.cs (State Management)
??? UIManager.cs (UI Updates & Events)
??? PersistenceManager.cs (Save/Load JSON)
??? AudioManager.cs (Beep Playback)
??? UniqueChatterRow.cs (Individual Chatter Row)
```

### Script Responsibilities

#### **ChattyLogWatcher.cs** - Main Orchestrator
- **Role**: Coordinates all managers, handles Unity lifecycle
- **Key Methods**:
  - `Start()`: Initializes managers, loads persistence, starts log polling
  - `Update()`: Polls for new log lines, handles keyboard input
  - `OnApplicationQuit()`: Saves persistence
  - Event handlers: `OnNewChatter()`, `OnChatterMessage()`, `OnGoodbyeDetected()`
- **Dependencies**: All other managers

#### **LogParser.cs** - Log File Handler
- **Role**: Reads and parses Chatty log files
- **Key Methods**:
  - `CheckForNewMessages()`: Polls file for changes (called every frame)
  - `ProcessLogAtStartup()`: Replays entire log on startup
  - `ParseLine()`: Routes line to appropriate parser (JOIN, PART, message, etc.)
  - Parsing helpers: `ParseJoinPartNicks()`, `ParseUsernoticeNick()`, `StripIrcPrefixes()`
- **Events Raised**:
  - `OnNewChatter(string nick)`
  - `OnChatterMessage(string nick, string message)`
  - `OnGoodbyeDetected(string nick, string message, string priorHistory, string logLine)`

#### **ChatterManager.cs** - State Container
- **Role**: Maintains all chatter data and state
- **Data Structures**:
  - `UniqueChatters`: All chatters ever seen (HashSet)
  - `UsersInChannel`: Currently active chatters (HashSet)
  - `GreetedUsers`: Chatters you've welcomed (HashSet)
  - `GoodbyeUsers`: Chatters marked for farewell (HashSet)
  - `ChatterFirstMessage`: First message per chatter (Dictionary)
  - `ChatterMessageHistory`: All messages per chatter (Dictionary)
  - `HelloUndoStack`, `GoodbyeUndoStack`: Undo history (List of Lists)
- **Key Methods**:
  - `AddChatter()`, `AddMessage()`: Register chatter/message
  - `GreetChatter()`, `GoodbyeChatter()`: State transitions
  - `UndoHello()`, `UndoGoodbye()`: Undo actions
  - `WouldDisplayAsGreenChatter()`: Eligibility check
  - `IsBot()`, `IsStreamer()`, `IsMyNick()`: Classification

#### **UIManager.cs** - UI Controller
- **Role**: Updates UI, handles user interactions
- **Key Methods**:
  - `UpdateUI()`: Rebuilds chatter list, refreshes counts, updates panels
  - `PopulateUniqueChattersScrollView()`: Creates/updates chatter row prefabs
  - `RefreshHelloChatters()`, `RefreshGoodByeChatters()`: Updates greeted/goodbye lists
  - Event handlers: `OnChatterClicked()`, `OnHelloInputChanged()`, button clicks
  - Build methods: `OnBuildHelloClicked()`, `OnBuildGoodbyeClicked()`
- **UI References**: Input fields, buttons, scrolls, dropdowns, text elements

#### **PersistenceManager.cs** - Data Persistence
- **Role**: Serializes/deserializes chatter state
- **Key Methods**:
  - `LoadPersistence()`: Reads JSON, populates ChatterManager
  - `SavePersistence()`: Writes current state to JSON
  - Helper: `GetPersistencePath()` (returns path to forgetmenot_data.json)
- **Data Classes**:
  - `ForgetMeNotData` (v1, legacy)
  - `ForgetMeNotDataV2` (current, includes first messages & goodbye)

#### **AudioManager.cs** - Sound Handler
- **Role**: Plays audio cues
- **Key Methods**:
  - `PlayGreenChatterBeep()`: Beep for new ungreeted chatter
  - `PlayGoodbyeBeep()`: Beep for detected goodbye
  - `SetAllowGreenBeeps()`: Enable/disable green beeps (suppressed during startup replay)

#### **UniqueChatterRow.cs** - Chatter Row UI
- **Role**: Represents one chatter in the scroll list
- **Key Methods**:
  - `Init()`: Initialize button, text, colors, and event listeners
  - `SetButtonState()`: Change state (Green/Blue/Grey)
  - `SetInChannel()`: Mark as active/parted
  - `UpdateMessage()`: Refresh latest message text
  - `ApplyColors()`: Render colors based on state
- **Event Handlers**:
  - Left-click: Cycle state (Green ? Blue ? Grey ? Green)
  - Right-click: Open message history modal

---

## Green Button System

### What is a Green Button?

A **green button** is a clickable UI element representing an **ungreeted, active chatter** in the current stream. Green buttons allow streamers to quickly greet new viewers.

### Green Button Conditions

A chatter displays as a green button if **ALL** of the following conditions are true:

#### 1. **Exists in System**
```csharp
chatterManager.UniqueChatters.Contains(nick) ?
```
- Chatter was parsed from the log (message, notice, or join event)

#### 2. **Not Null or Empty**
```csharp
!string.IsNullOrEmpty(nick) ?
```
- Nick must have at least one character

#### 3. **Not a Bot**
```csharp
!chatterManager.IsBot(nick) ?
```
- Not in the `botNicks` list (e.g., StreamElements, SoundAlerts)
- Bots display as **Orange**

#### 4. **Not the Streamer**
```csharp
!chatterManager.IsStreamer(nick) ?
```
- Not hardcoded streamer nick (e.g., "BluKitsune9")
- Streamer displays as **Gold** and is pre-greeted

#### 5. **Not Your Own Nickname**
```csharp
!chatterManager.IsMyNick(nick) ?
```
- Not your Twitch account (from `myNickname` field)
- Self displays as **Cyan** and is inert (non-interactive)

#### 6. **Not Greeted**
```csharp
!chatterManager.GreetedUsers.Contains(nick) ?
```
- You haven't clicked or auto-greeted this chatter
- Greeted chatters display as **Blue**

#### 7. **Not Marked for Goodbye**
```csharp
!chatterManager.GoodbyeUsers.Contains(nick) ?
```
- You haven't marked this chatter as leaving
- Goodbye chatters display as **LightGrey**

#### 8. **Must Be In Channel**
```csharp
chatterManager.UsersInChannel.Contains(nick) ?
```
- Chatter is currently active (from JOIN log or message activity)
- Parted chatters display as **DarkGrey**
- **Critical Fix**: `chatterManager.UsersInChannel.UnionWith(chatterManager.UniqueChatters);` ensures all logged chatters are treated as in-channel

### Green Button Decision Tree

```
Is nick null/empty?
?? YES ? Skip (no display)
?? NO ? Continue

Is nick a bot?
?? YES ? Display Orange (skip green)
?? NO ? Continue

Is nick the streamer?
?? YES ? Display Gold (skip green)
?? NO ? Continue

Is nick your own nickname?
?? YES ? Display Cyan (skip green)
?? NO ? Continue

Is nick in goodbye users?
?? YES ? Display LightGrey (skip green)
?? NO ? Continue

Is nick in greeted users?
?? YES ? Display Blue (skip green)
?? NO ? Continue

Is nick in channel?
?? YES ? Display GREEN ?
?? NO ? Display DarkGrey (skip green)
```

### Example Scenarios

| Nick | Bot? | Streamer? | Self? | Goodbye? | Greeted? | InChannel? | Display Color |
|------|------|-----------|-------|----------|----------|------------|---------------|
| NewUser | No | No | No | No | No | **Yes** | ?? **GREEN** |
| StreamElements | **Yes** | No | No | No | No | Yes | ?? Orange |
| BluKitsune9 | No | **Yes** | No | No | No | Yes | ?? Gold |
| YourTwitchName | No | No | **Yes** | No | No | Yes | ?? Cyan |
| JohnDoe | No | No | No | **Yes** | No | Yes | ? LightGrey |
| Jane | No | No | No | No | **Yes** | Yes | ?? Blue |
| OldChatter | No | No | No | No | No | **No** | ? DarkGrey |

### Why Green Buttons Disappeared (Bug & Fix)

**Problem**: After startup, no green buttons appeared even though 577 chatters were loaded.

**Root Cause**: `UsersInChannel` was never populated from the log file. The parsing expected JOIN lines (which Chatty may not log for every chatter), so most chatters failed the "in channel" filter.

**Fix** (in `ChattyLogWatcher.Start()`):
```csharp
// Assume all chatters from log are in channel for display
chatterManager.UsersInChannel.UnionWith(chatterManager.UniqueChatters);
```

This treats all loaded chatters as active, ensuring green buttons display for ungreeted ones.

---

## Log Parsing & Filtering

### Log File Format

Chatty stores logs in: `%USERPROFILE%\.chatty\logs\`

Example filename: `2025-04-04_#BluKitsune9.log`

### Log Line Types

#### **1. Chat Message**
```
[14:32:15] <@moderator_nick> This is a chat message
[14:32:16] <user_nick> Regular chat text
```
- **Format**: `[HH:MM:SS] <nick> message`
- **Filtered by**: Contains `<` and `>`
- **Extracted**: Nick (with IRC prefix stripped), message
- **Action**: Added to `UniqueChatters` and `UsersInChannel`

#### **2. User Notice (Subscription, Raid, etc.)**
```
[14:35:20] [Usernotice] subscriber_nick New subscriber message
[14:36:10] [Usernotice] raider_nick Raided with 50 viewers
```
- **Format**: `[HH:MM:SS] [Usernotice] nick message`
- **Filtered by**: Contains `[Usernotice]`
- **Extracted**: Nick, message
- **Action**: Added to `UniqueChatters`

#### **3. Notification (Follow, Host, etc.)**
```
[14:40:05] [Notification] follower_nick New follower
[14:41:30] [Notification] host_nick Hosted the channel
```
- **Format**: `[HH:MM:SS] [Notification] nick message`
- **Filtered by**: Contains `[Notification]`
- **Extracted**: Nick, message
- **Action**: Added to `UniqueChatters`

#### **4. Join Event**
```
[14:45:00] JOIN: user1, user2, user3
```
- **Format**: `[HH:MM:SS] JOIN: nick1, nick2, nick3, ...`
- **Filtered by**: Contains `JOIN:`
- **Extracted**: Comma-separated nicks
- **Action**: Added to `UsersInChannel`

#### **5. Part Event**
```
[14:50:15] PART: user1, user2
```
- **Format**: `[HH:MM:SS] PART: nick1, nick2`
- **Filtered by**: Contains `PART:`
- **Extracted**: Comma-separated nicks
- **Action**: Removed from `UsersInChannel`

### Parsing Pipeline

```
Read Line from Log
    ?
?? Contains "JOIN:"? 
?  ?? YES ? ParseJoinPartNicks() ? Add to UsersInChannel
?  ?? NO ? Continue
?
?? Contains "PART:"?
?  ?? YES ? ParseJoinPartNicks() ? Remove from UsersInChannel
?  ?? NO ? Continue
?
?? Contains "[Usernotice]"?
?  ?? YES ? ParseUsernoticeNick() ? Extract nick & msg ? OnNewChatter, OnChatterMessage
?  ?? NO ? Continue
?
?? Contains "[Notification]"?
?  ?? YES ? ParseNotificationNick() ? Extract nick & msg ? OnNewChatter, OnChatterMessage
?  ?? NO ? Continue
?
?? Contains "<" and ">"?
   ?? YES ? Extract nick & msg ? StripIrcPrefixes() ? OnNewChatter, OnChatterMessage
   ?? NO ? Skip line
    ?
ChatterManager registers chatter
    ?
UIManager updates UI (if not in startup replay)
```

### IRC Prefix Stripping

During message parsing, IRC prefixes are removed:

```csharp
private static string StripIrcPrefixes(string raw)
{
    if (string.IsNullOrEmpty(raw)) return raw;
    raw = raw.Trim();
    int i = 0;
    while (i < raw.Length && Array.IndexOf(IrcPrefixChars, raw[i]) >= 0)
        i++;
    return i >= raw.Length ? "" : raw.Substring(i).Trim();
}
```

**Stripped characters**: `@`, `%`, `+`, `$`, `&`, `~`, `!`, `^`

**Examples**:
| Raw | Stripped |
|-----|----------|
| `@moderator_nick` | `moderator_nick` |
| `%vip_nick` | `vip_nick` |
| `+regular_nick` | `regular_nick` |
| `regular_user` | `regular_user` |

### Polling & Real-Time Detection

```csharp
// In LogParser.CheckForNewMessages()
pollTimer += Time.deltaTime;
if (pollTimer < pollIntervalSeconds) return;
pollTimer = 0f;

// Read only new lines since last check
long currentLength = new FileInfo(currentLogPath).Length;
if (currentLength <= lastFileLength) return;

FileStream fs = new FileStream(currentLogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
fs.Seek(lastFileLength, SeekOrigin.Begin);
// Parse new lines only
lastFileLength = fs.Position;
```

- **Poll Interval**: Default 0.5 seconds (configurable)
- **File Sharing**: `FileShare.ReadWrite` allows concurrent access with Chatty
- **Efficiency**: Only reads new lines (seeks to last known position)

---

## State Transitions

### Chatter State Machine

```
???????????????????????????????????????
?        Detected in Log              ?
?   (Added to UniqueChatters)         ?
???????????????????????????????????????
               ?
               ?
        ????????????????
        ?    GREEN     ?  (Ungreeted, in-channel)
        ?  (StateGreen)?
        ????????????????
               ?
          Click or Auto
               ?
               ?
        ????????????????
        ?    BLUE      ?  (Greeted/Hello sent)
        ?  (StateBlue) ?
        ????????????????
               ?
          Click or Auto
               ?
               ?
        ????????????????
        ?  LightGrey   ?  (Goodbye marked)
        ?(StateLightGrey)
        ????????????????
               ?
          Click or Undo
               ?
               ?
        (Back to GREEN or removed from display)
```

### Transition Triggers

#### **Green ? Blue** (Greeting)
**Triggers**:
1. **Manual Click**: Left-click green button in UI
2. **Input Field**: Type `@nick` in hello input field
3. **Build Button**: Click "Build Hello" to populate 20 ungreeted chatters
4. **Auto-Detection**: If LogParser detects "Hello @nick" in your own messages

**Code**:
```csharp
chatterManager.GreetChatter(nick);  // Adds to GreetedUsers
chatterManager.HelloUndoStack.Add(new List<string> { nick });
```

**Visual**: Button turns Blue, message text dims

#### **Blue ? Grey** (Goodbye)
**Triggers**:
1. **Manual Click**: Left-click blue button cycles to grey
2. **Input Field**: Type `@nick` in goodbye input field
3. **Build Button**: Click "Build Goodbye" to populate 20 greeted, in-channel chatters
4. **Auto-Detection**: If LogParser detects goodbye triggers ("bye", "goodbye", etc.) in chatter's message

**Code**:
```csharp
chatterManager.GoodbyeChatter(nick);  // Removes from GreetedUsers, adds to GoodbyeUsers
chatterManager.GoodbyeUndoStack.Add(new List<string> { nick });
```

**Visual**: Button turns LightGrey, message turns grey

#### **Grey ? Green** (Unmark Goodbye)
**Trigger**:
1. **Manual Click**: Left-click grey button cycles back to green

**Code**:
```csharp
chatterManager.GoodbyeUsers.Remove(nick);
chatterManager.GreetedUsers.Remove(nick);  // Not re-added to greeted
```

**Visual**: Button turns Green

#### **Any ? Undo**
**Triggers**:
1. **Undo Hello Button**: Reverts last greeting
2. **Undo Goodbye Button**: Reverts last goodbye

**Code**:
```csharp
chatterManager.UndoHello();    // Pops HelloUndoStack, removes nicks from GreetedUsers
chatterManager.UndoGoodbye();  // Pops GoodbyeUndoStack, restores to GreetedUsers
```

### Special States (Non-Cycling)

| State | Color | Trigger | Interactive |
|-------|-------|---------|-------------|
| Bot | Orange | Nick in `botNicks` list | ? No |
| Streamer | Gold | Nick == "BluKitsune9" | ? No |
| Self | Cyan | Nick == `myNickname` | ? No |
| Parted | DarkGrey | Nick not in `UsersInChannel` (PART log) | ? No |

---

## UI Management

### Main UI Components

```
Canvas
??? HelloPanel
?   ??? searchInputField (filters chatter list)
?   ??? uniqueChattersScrollView (main chatter list)
?   ?   ??? uniqueChattersPrefab (instantiated rows)
?   ??? helloInputField (user types greeting)
?   ??? helloCopyButton (copy to clipboard)
?   ??? helloScrollView (shows greeted nicks)
?   ??? blu9HiiButton (add emote to hello)
?   ??? buildHelloButton (populate 20 greens)
?   ??? helloDropdown (select greeting prefix)
?   ??? totalChattersText, totalHellosText (counts)
?
??? GoodbyePanel
?   ??? userGoodByeInputField (user types goodbye)
?   ??? goodbyeCopyButton (copy to clipboard)
?   ??? goodByeScrollView (shows goodbye nicks)
?   ??? blu9ByeeButton (add emote to goodbye)
?   ??? buildGoodbyeButton (populate 20 blues)
?   ??? goodByeDropdown (select goodbye prefix)
?   ??? totalGoodbyesText (count)
?
??? Shared
    ??? helloTabButton (show HelloPanel)
    ??? goodbyeTabButton (show GoodbyePanel)
    ??? resetJsonButton (clear all data)
    ??? undoHelloButton (undo last greeting)
    ??? undoGoodbyeButton (undo last goodbye)
    ??? chattersLogScrollView (event log, optional)
    ??? chatterLogModal (right-click history modal)
```

### UIManager Update Flow

```
UpdateUI()
    ?
?? PopulateUniqueChattersScrollView()
?  ?? Filter chatters by search term
?  ?? Sort by tier (bots, non-greeted, greeted, special)
?  ?? Destroy old rows, instantiate new ones
?  ?? Call BuildChatterRow() for each filtered chatter
?      ?? Create prefab instance
?      ?? Call UniqueChatterRow.Init()
?          ?? Set button state, colors, event listeners
?
?? RefreshHelloChatters()
?  ?? Populate helloScrollView with greeted nicks
?
?? RefreshGoodByeChatters()
?  ?? Populate goodByeScrollView with goodbye nicks
?
?? RefreshCounts()
   ?? Update text: "Chatters: 577", "Hellos: 42 / 50 / 100", "Goodbyes: 5"
```

### User Interactions

#### **Left-Click Chatter Button**
```
UniqueChatterRow.Init() adds listener:
    button.onClick.AddListener(() => _onChatterClicked(nick, this))

?
UIManager.OnChatterClicked(nick, row)
    ?? If grey: Remove from GoodbyeUsers
    ?? If blue: Remove from GreetedUsers, add to GoodbyeUsers
    ?? If green: Add to GreetedUsers

?
UIManager.UpdateUI() (refresh entire UI)
```

#### **Right-Click Chatter Button**
```
EventTrigger added in UniqueChatterRow.AddRightClickHandler()
    ?? Detects PointerEventData.InputButton.Right
    ?? Calls _onOpenChatterLog(nick)

?
UIManager.OpenChatterLogModal(nick)
    ?? Display modal with chatter's message history
```

#### **Type in Input Fields**
```
helloInputField.onValueChanged.AddListener(OnHelloInputChanged)

?
UIManager.OnHelloInputChanged(text)
    ?? Parse nicks from text (regex: @nickname)
    ?? For each nick: chatterManager.GreetChatter(nick)
    ?? UIManager.UpdateUI()

?
(Similar for userGoodByeInputField ? OnGoodbyeInputChanged)
```

#### **Build Buttons**
```
OnBuildHelloClicked()
    ?? Filter: ungreeted + in-channel + not-bot/streamer/self
    ?? Take up to 20
    ?? Get prefix from helloDropdown
    ?? Assemble: "Hello @nick1 @nick2 ... @nick20 blu9Hii"
    ?? Set helloInputField.text

?
(Similar for OnBuildGoodbyeClicked)
```

#### **Copy Buttons**
```
OnHelloCopyClicked()
    ?? Copy helloInputField.text to GUIUtility.systemCopyBuffer
    ?? Flash button green briefly

?
(Similar for OnGoodbyeCopyClicked)
```

#### **Reset Button**
```
OnResetJsonClicked()
    ?? chatterManager.ClearAll()
    ?? Clear input fields
    ?? Reset button colors
    ?? chatterManager.EnsureStreamerInHellos()
    ?? UIManager.UpdateUI()
```

#### **Undo Buttons**
```
OnUndoHelloClicked()
    ?? chatterManager.UndoHello()
    ?? UIManager.RefreshHelloChatters()
    ?? UIManager.RefreshGoodByeChatters()
    ?? UIManager.UpdateUI()

?
(Similar for OnUndoGoodbyeClicked)
```

#### **Tab Buttons**
```
OnHelloTabClicked()
    ?? helloPanel.SetActive(true)
    ?? goodbyePanel.SetActive(false)

?
OnGoodbyeTabClicked()
    ?? helloPanel.SetActive(false)
    ?? goodbyePanel.SetActive(true)
```

---

## Persistence & Data Flow

### JSON Format (v2)

**File**: `forgetmenot_data.json` (in build folder or persistent data path)

**Structure**:
```json
{
  "channel": "_#BluKitsune9",
  "chatters": ["nick1", "nick2", "nick3", ...],
  "greeted": ["@nick1", "@nick2", ...],
  "goodbyes": ["@nick3", ...],
  "firstMessages": ["First message of nick1", "First message of nick2", ...],
  "peakHellos": 150,
  "dailyPeakHellos": 42,
  "dailyPeakDate": "2025-04-04"
}
```

### Save & Load Flow

#### **Load (On Startup)**
```
ChattyLogWatcher.Start()
    ?
PersistenceManager.LoadPersistence()
    ?? Read forgetmenot_data.json
    ?? Verify channel matches (e.g., "_#BluKitsune9")
    ?? Populate ChatterManager:
    ?  ?? UniqueChatters += chatters list
    ?  ?? GreetedUsers += greeted list (strip @)
    ?  ?? GoodbyeUsers += goodbyes list (strip @)
    ?  ?? ChatterFirstMessage[nick] = firstMessages[i]
    ?  ?? PeakHellos = peakHellos
    ?  ?? DailyPeakHellos = dailyPeakHellos (if today's date matches)
    ?  ?? DailyPeakDate = dailyPeakDate
    ?? Log: "Loaded 577 chatters, 42 hello, 5 goodbye"
```

#### **Save (On Quit)**
```
ChattyLogWatcher.OnApplicationQuit()
    ?
PersistenceManager.SavePersistence()
    ?? Collect current state:
    ?  ?? chatters = UniqueChatters.ToList()
    ?  ?? greeted = GreetedUsers.ToList()
    ?  ?? goodbyes = GoodbyeUsers.ToList()
    ?  ?? firstMessages = ChatterFirstMessage values
    ?  ?? peakHellos = PeakHellos
    ?  ?? dailyPeakHellos = DailyPeakHellos
    ?  ?? dailyPeakDate = DateTime.Now.ToString("yyyy-MM-dd")
    ?? Serialize to JSON
    ?? Write to forgetmenot_data.json
    ?? Log: "Saved 577 chatters, 42 hello, 5 goodbye"
```

### Data Continuity

- **Session Restart**: Load from JSON resumes previous session state
- **Date Rollover**: `DailyPeakDate` and `DailyPeakHellos` reset if date changes; `PeakHellos` tracks all-time high
- **Channel Mismatch**: If channel suffix changes, data is discarded (prevents cross-channel pollution)

---

## Real-Time Synchronization

### Update Cycle

```
ChattyLogWatcher.Update() [Every Frame]
    ?
LogParser.CheckForNewMessages()
    ?? pollTimer += Time.deltaTime
    ?? If pollTimer >= pollIntervalSeconds (0.5s):
    ?  ?? Read log file (FileShare.ReadWrite)
    ?  ?? Seek to lastFileLength (only new data)
    ?  ?? Parse each new line
    ?  ?  ?? Raise OnNewChatter, OnChatterMessage, OnGoodbyeDetected
    ?  ?? Update lastFileLength
    ?? Reset pollTimer

?
ChattyLogWatcher.OnNewChatter(nick)
    ?? ChatterManager.AddChatter(nick)
    ?? If not startup replay && would display green:
    ?  ?? AudioManager.PlayGreenChatterBeep()
    ?? Mark scrollViewPopulated = false

?
ChattyLogWatcher.OnChatterMessage(nick, message)
    ?? ChatterManager.AddMessage(nick, message)

?
ChattyLogWatcher.OnGoodbyeDetected(nick, message, ...)
    ?? (Optional logic)
    ?? If not startup replay:
       ?? AudioManager.PlayGoodbyeBeep()

?
UIManager.UpdateUI()
    ?? PopulateUniqueChattersScrollView() (if scrollViewPopulated = false)
    ?? RefreshHelloChatters()
    ?? RefreshGoodByeChatters()
    ?? RefreshCounts()
```

### Synchronization Mechanisms

1. **Event-Driven**: LogParser raises events for new chatters/messages
2. **Polling-Based**: File system polled every 0.5s for changes
3. **Incremental Updates**: Only new log lines parsed; UI refreshes only when necessary
4. **Caching**: Filtered chatter lists cached to reduce LINQ overhead
5. **Thread Safety**: File reads use `FileShare.ReadWrite` for concurrent Chatty access

### Performance Optimizations

| Issue | Solution |
|-------|----------|
| Parsing entire file every frame | Use `FileStream.Seek()` to read only new lines |
| Rebuilding UI for every chatter | Check if rebuild needed; reuse rows where possible |
| LINQ queries every frame | Cache filtered lists; invalidate on search change |
| Audio playback lag | Suppress beeps during startup replay; load clips at startup |
| JSON serialization overhead | Save only on quit; load once at startup |

---

## GameObjects & Prefabs

### Main GameObject: ChattyLogWatcher

**Hierarchy**:
```
Scene
??? ChattyLogWatcher (GameObject)
    ??? ChattyLogWatcher script (main)
    ??? UIManager script (attached or separate)
    ??? AudioManager script (attached or separate)
    ??? AudioSource component (for clip playback)
```

**Inspector Fields**:
```
File Settings:
  logFolder: (empty = %USERPROFILE%\.chatty\logs)
  channelSuffix: "_#BluKitsune9"
  myNickname: "YourTwitchName"
  pollIntervalSeconds: 0.5
  processEntireFileOnStartup: false

Greeting/Goodbye Prefixes: (Lists in Inspector)
  greetingPrefixes: [ "Hello ", "hi ", "hey " ]
  goodbyePrefixes: [ "Bye ", "Goodbye ", "seeya ", "see ya " ]

Bots: (Case-insensitive)
  botNicks: [ "StreamElements", "SoundAlerts" ]

UI References: (Drag-drop in Inspector)
  searchInputField
  helloInputField
  helloCopyButton
  userGoodByeInputField
  goodbyeCopyButton
  ... (and 30+ more fields)

Audio:
  greenChatterBeepClip: (or load from Resources/Sounds/pointsmoothbeep)
  chatterGoodbyeBeepClip: (or load from Resources/Sounds/chattergoodbye)
  goodbyeSoundTriggers: [ "blu9Byee", "bye", "goodbye", ... ]

ChatterLogModal: (if using message history modal)
  chatterLogModal: (drag prefab)
```

### Prefab: uniqueChattersPrefab

**Structure**:
```
Button (Image component, interactable)
??? TextMeshProUGUI (Nick name, e.g., "@username")
??? TextMeshProUGUI (Latest message, truncated)
```

**Components**:
- **Button**: Clickable element; color changes by state
- **Image**: Background; colored Green/Blue/Grey/etc.
- **UniqueChatterRow**: Script handling state/colors/events
- **EventTrigger** (added at runtime): Right-click detection for modal

**Color States**:
| State | Color | RGB |
|-------|-------|-----|
| Green | Ungreeted | (0.2, 0.8, 0.2, 1) |
| Blue | Greeted | (0.2, 0.4, 1, 1) |
| LightGrey | Goodbye | (0.7, 0.7, 0.7, 1) |
| DarkGrey | Parted | (0.35, 0.35, 0.35, 1) |
| Orange | Bot | (1, 0.6, 0.2, 1) |
| Gold | Streamer | (1, 0.84, 0, 1) |
| Cyan | Self | (0.2, 0.8, 0.9, 1) |

### Prefab: ChatterLogModal (Optional)

**Purpose**: Displays per-chatter message history when right-clicking a row

**Components**:
- **Panel** (overlay)
- **CloseButton**
- **ScrollRect** with message log (TextMeshProUGUI)
- **ChatterLogModal** script

---

## Setup & Configuration

### Initial Setup

#### 1. **Install Chatty**
- Download: https://chatty.github.io/
- Configure to log chat to `%USERPROFILE%\.chatty\logs\`

#### 2. **Create Unity Scene**
- Create a Canvas and UI elements (see [GameObjects & Prefabs](#gameobjects--prefabs))
- Create `uniqueChattersPrefab` prefab (Button + 2x TextMeshProUGUI)
- Create (optional) `ChatterLogModal` prefab

#### 3. **Attach Scripts**
- Add `ChattyLogWatcher` script to main GameObject
- Add `UIManager`, `AudioManager` (or auto-instantiate in Start)
- Assign all UI references in Inspector

#### 4. **Configure Inspector Fields**
```
Channel Suffix: "_#YourChannelName"  (must match Chatty log filename)
My Nickname: "YourTwitchName"
Bot Nicks: (add any bots you encounter)
Greeting Prefixes: [ "Hello ", "Hi ", "Hey " ]
Goodbye Prefixes: [ "Bye ", "Goodbye ", "See ya " ]
Goodbye Sound Triggers: [ "bye", "goodbye", "seeya", "gn" ]
```

#### 5. **Audio Clips**
- Place `pointsmoothbeep.mp3` and `chattergoodbye.mp3` in `Assets/Resources/Sounds/`
- Or drag clips directly to Inspector fields

### Runtime Configuration

**Inspector Adjustments** (no restart needed):
- `pollIntervalSeconds`: Increase for slower machines, decrease for responsive parsing
- `processEntireFileOnStartup`: Set to true if testing with static log files
- `greetingPrefixes`, `goodbyePrefixes`: Add custom phrases
- `botNicks`: Add new bots as encountered

---

## Troubleshooting

### No Green Buttons Appearing

**Problem**: 577 chatters loaded, but no green buttons visible.

**Cause**: `UsersInChannel` was empty (JOIN lines not logged, or log parsing didn't populate it).

**Solution**: Ensure the fix is in place:
```csharp
// In ChattyLogWatcher.Start() after startup replay
chatterManager.UsersInChannel.UnionWith(chatterManager.UniqueChatters);
```

### Audio Beeps Not Playing

**Problem**: No sound when new chatters join.

**Possible Causes**:
1. Audio clips not assigned or not found in Resources/Sounds/
2. `allowGreenBeeps` set to false (check `audioManager.SetAllowGreenBeeps(true)` is called)
3. Muted game audio or system volume

**Solution**:
- Check Console for warnings: `"Clip not loaded"`
- Assign clips manually in Inspector
- Enable beeps in code: `audioManager.SetAllowGreenBeeps(true)`

### Input Fields Not Updating

**Problem**: Typing in hello/goodbye fields doesn't update chatter states.

**Possible Causes**:
1. Input field listener not registered (`onValueChanged.AddListener`)
2. `_suppressInputSync` flag stuck as true
3. Chatter nick not in `UniqueChatters` (parsing didn't detect them)

**Solution**:
- Check Console for parsing errors
- Verify UIManager.Start() completed
- Manually add test nicks via Inspector

### Persistence Not Saving/Loading

**Problem**: Data lost when restarting app.

**Possible Causes**:
1. `forgetmenot_data.json` path wrong (check build folder vs. persistent data path)
2. Channel suffix mismatch (`_#BluKitsune9` vs. `_#blukitsune9`)
3. JSON parse error (incompatible v1 format)

**Solution**:
- Check Console for `[ForgetMeNot] Saved` / `Loaded` logs
- Verify channel suffix matches log filename exactly
- Delete corrupt JSON and restart (fresh start)

### UI Not Updating After State Changes

**Problem**: Clicked a green button, but UI doesn't refresh.

**Possible Cause**: `UIManager.UpdateUI()` not called after state change.

**Solution**:
- Verify `scrollViewPopulated = false` is set after changes
- Check that `chatterManager` reference is assigned
- Inspect Console for errors during UpdateUI()

---

## Code Example: Adding a New Chatter Manually

```csharp
// In UIManager or wherever convenient
void AddChatterManually(string nick)
{
    chatterManager.AddChatter(nick, "Manual entry");
    chatterManager.UsersInChannel.Add(nick);

    scrollViewPopulated = false;
    UpdateUI();
}
```

---

## Code Example: Custom Greeting Prefix

```csharp
// In UIManager.PopulateHelloDropdown()
private void PopulateHelloDropdown()
{
    if (helloDropdown == null) return;
    helloDropdown.ClearOptions();
    var opts = new List<string> 
    { 
        "Hello ", 
        "hi ", 
        "hey ",
        "Yo ",  // Custom
        "Welcome " // Custom
    };
    helloDropdown.AddOptions(opts);
    helloDropdown.RefreshShownValue();
}
```

---

## Summary

ForgetMeNot is a feature-rich, modular streamer tool that:

1. **Monitors** Chatty logs in real-time via polling
2. **Parses** IRC-style events (messages, joins, parts, notices)
3. **Tracks** chatters dynamically (unique set, in-channel, states)
4. **Displays** green buttons for ungreeted, active viewers
5. **Manages** greeting/goodbye workflows with undo support
6. **Persists** state across sessions via JSON
7. **Provides** interactive UI for quick chat management
8. **Triggers** audio cues for social interactions

Key strength: **Modular architecture** separates parsing, state, UI, and persistence, making it maintainable and extensible.

---

## Glossary

| Term | Definition |
|------|-----------|
| **Chatter** | A unique Twitch user who has appeared in chat |
| **Green Button** | UI element for ungreeted, active chatter |
| **State** | Chatter's greeting status (Green, Blue, Grey, Special) |
| **Greeted** | Chatter you've welcomed (Blue state) |
| **Goodbye** | Chatter marked as leaving (Grey state) |
| **In Channel** | Chatter currently active (present, not parted) |
| **Undo Stack** | List of recent greetings/goodbyes for reversal |
| **Peak** | Highest count of greeted chatters (daily & all-time) |
| **Persistence** | Saving/loading chatter state to JSON |
| **Polling** | Periodic checking for new log file lines |
| **IRC Prefix** | Character modifiers (e.g., @, %) indicating user roles |

---

**End of Document**
