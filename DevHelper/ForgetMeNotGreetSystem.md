# ForgetMeNot Greeter

One board per platform. Twitch and YouTube are separate. A person is a button. The color is the state.

## The colors

| Color | Meaning |
|-------|---------|
| Green | Spoke, and you have not greeted them |
| Blue | You said hello to them |
| Magenta | You said goodbye to them |
| Grey | Unknown / cleared |

A button moves. It does not stack. Green becomes blue when you hello them, blue becomes magenta when you goodbye them.

## How a line is read

`NotePresence` is the door. Every live line and every line in a Set rescan goes through it.

| Line | What happens |
|------|----------------|
| A person types any word or emote | `NoteArrival`. First time they are seen, they are green |
| Empty line | Ignored |
| A bot (StreamElements, Nightbot, and the rest) | Not a person. The text is scanned for names |
| A system notice | Scanned for mentioned names |
| You | `NoteOwnLine`. Not a green arrival |

Badges are never checked. A new account with nothing next to the name is treated the same as a subscriber.

## Your own line

`NoteOwnLine` looks at the Hello and Goodbye word lists from Setup.

| Your line | Result |
|-----------|--------|
| Contains a Hello word and `@names` | Those names turn blue |
| Contains a Goodbye word and `@names` | Those names turn magenta. If you never hello'd them, they are hello'd first |
| Hello or goodbye with no `@name` | Nothing changes on the board. That line goes to the Greetings or Partings highlight tab instead |
| No hello or goodbye word | Ignored by the greeter |

The words are whole words. `hi` does not match inside `this`.

## Set

Choose an hour and press Set. That starts a 24-hour day. At that same hour the next day, the other buttons clear. A live Twitch stream holds the day. The buttons stay until 15 minutes after the stream ends. Set a time to start them again.

Shift+Reset rebuilds the buttons and Highlights from the log. A plain Reset does not.

The channel owner is always button 1 in the blue Greeted column. The button is gold while they are in the room, from the IRC name list, a join, or a chat line, and blue when they are not.

Copy/Enter chooses the green button. Copy copies the line. Enter sends it to the open chat. Shift+right-click a name opens the @nickname menu.

## Midnight

The log file still starts at midnight. The greeting day follows the hour you set, not midnight, unless a live stream is holding that day.

## What does not affect it

| Thing | Effect |
|-------|--------|
| A gift sub at the same moment | Its own line. Does not replace a person's chat line |
| A line before the set hour | Dropped by the window |
| You | Never a green button |
| Highlights and chimes | A live line still files on its own. Shift+Reset rebuilds Highlights with the buttons |

## Where it lives

| Piece | File |
|-------|------|
| The board, colors, hello and goodbye | `ForgetMeNot/Board.cs` |
| Set, midnight, the window hour | `MainWindow.xaml.cs` |
| Hello and Goodbye word lists | Setup, saved with the rest of the settings |

