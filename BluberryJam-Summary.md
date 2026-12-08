# BluberryJam 1.0

BluberryJam reads Twitch and YouTube live chat together. Windows is a window. Android is a phone app. You still type in your chat client.

The behavior is written in [ReadMe.md](ReadMe.md). The interactive guide is [DevHelper/BluberryJam-guide.html](DevHelper/BluberryJam-guide.html). That guide matches this copy. The published page at https://angelbrace.github.io/BluberryJam-Guide/ is the same guide.

## What is in this copy

- 'Browser' opens the stream and keeps its own logins, history, bookmarks, and extensions. Bookmarks starts with Google, Twitch, YouTube, Discord, Slither, Moonlander, Pac-Man, Torus, and BluberryJam.
- The live message strip is All. Twitch or YouTube alone is the chat tab. YouTube chat asks for new lines on YouTube’s own timer. The video stays on Twitch. The YouTube page opens for the web view and for sending. 'Twitch Chat' and 'YouTube Chat' are the live rooms. 'Twitch IRC Chat' reads the same channel over IRC, with Twitch badges or IRC marks. IRCMonitor is the raw log inside 'Twitch IRC Chat' and opens on the newest line. IRC writes only the lines it receives.
- Scroll up and the list stays put while new lines arrive. Scroll to the end, or press Latest, and it follows again. Every panel wraps to its own width.
- 'Highlights' has Highlights, Channel, Me, System, StreamElements, Greetings, Partings, Gifts/Subs, Links, Redeems, Raids, Bits, Announcements, Moderation, Follows, Polls, Predictions, Hype Train, and Timers. System keeps the notice text, such as Nick gifted 5 subs. The gift button stays on Gifts/Subs. Shift+left-click clears a row or a gift button. A plain click on a gift button still puts the reply in the chat line.
- 'ForgetMeNot' columns are Green - Arrivals, Blue - Greeted, Magenta - Parted, and Grey - Unknowns. A parted name stays parted when they speak. A hello brings them back to Greeted and the hello count stays. Parted names highlight their chat bubbles and paint their Twitch IRC rows. Arrivals outline both and stay green until you say hello, including after a restart and a new day's log. The latest line from the last chatter who spoke is outlined in blue, and a bot line is skipped. On an offline day a name stays green until you greet them, then stays blue. Each name has one color. The time on the ForgetMeNot panel stays where you set it. Choose an hour, then press Set. That starts a 24-hour day. At that time the next day, the other buttons clear. A live Twitch stream holds the day, and the buttons stay until 15 minutes after the stream ends. Shift+Reset rebuilds the buttons and Highlights from the log. A plain Reset does not. A Hello you said makes a blue button. A Goodbye makes a magenta button. Each person counts as one hello for the session. The columns start empty. The log file starts at midnight.
- 'Setup' stores the rooms, readability, message rows, and one reply for each Twitch notice. Test plays that row's chord.
- Signing in does not use a pasted OAuth token on Windows. EventSub and IRC each show a code to enter at twitch.tv/activate. They share one Twitch client id and keep separate tokens. Android EventSub uses that same code. Android IRC pastes the AccessToken from `Documents\BluberryJam\irc-auth.json`. The steps are in the guide under Signing in to Twitch.

## Run

- Windows: BluberryJam.exe in the BluberryJam folder.
- Android: install the new app over the one already on the phone. The steps are in [DevHelper/Install-BluberryJam-Android.md](DevHelper/Install-BluberryJam-Android.md).
