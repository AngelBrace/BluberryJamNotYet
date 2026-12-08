# BluberryJam Improvements

A summary of the work on BluberryJam (Twitch + YouTube chat, .NET 8 WPF, WebView2).  
Repo: https://github.com/AngelBrace/BluberryJamNotYet

## Chat feed

- EventSub is the Twitch feed. Device login, token in `Documents/BluberryJam/eventsub-auth.json`. IRC is a second device login (`chat:read` `chat:edit`) in `irc-auth.json`. Android EventSub uses the same code. Android IRC pastes the Windows AccessToken. The guide section is Signing in to Twitch.
- Subscribes to chat, title changes, stream online/offline, chat clear, and chat settings.
- Badges resolve from Helix global and channel endpoints.
- Emote names load once on connect (Twitch global, channel, BTTV global, BTTV channel) and cache to `Documents/BluberryJam/emote-cache.json`.
- YouTube stays on its scraper, updated for current live-chat renderers.
- EventSub and IRC retry on a fixed 60 second wait. Connect clicks share a 60 second cooldown.
- Whispers were explored and shelved. The PC app does not need them.

## Message buttons

- The screen holds the last 1000 messages. That is a window, not the count. The log can be much longer.
- A button is static once it is made. Its message number and its word count are stamped at creation and never rewritten.
- Word count is the words in that one line.
- All, Twitch, YouTube, and IRC rows use the same stamp. IRC stamps its word count when the row is created.
- Page Up and Page Down move the active list by about 90% of the view.
- A chat list builds only the rows on screen, plus four spare rows above and below. A row that leaves is reused for the next one.
- Each word is one element. A name or a link is one button, and an emote is one picture.
- One wheel notch up stops the follow. The list holds that message while new lines arrive and old ones trim.
- Each panel wraps to its own width. Resizing one window does not redraw the others.
- Logs are append-only. Each feed writes its own lines. No day rewrite. IRC fills gaps from Messages (EventSub and the splash read) without writing those lines into the IRC log file.

## Search

- One search box. `@Nickname` finds a nick. Plain text finds words.
- Commit only: Enter, Up, or Down. Typing alone does nothing.
- A green checkmark sits on the current match, at the end of the row.
- Ctrl+Up and Ctrl+Down move between checks.
- Clearing the box drops the highlights.
- Search strips are on the Duo Twitch and Duo YouTube panes as well.

## Highlights

- Words match whole words only, after NFC normalize. `ace` does not match Mace, Space, Acertain, or Spacer.
- Greetings and Partings are their own tabs, with their own chimes. A hello or goodbye with no `@name` goes to the tab.
- Me and Also Known As are painted in the line, like a highlight word. Your own nick keeps its normal color.
- Channel name paints green when that toggle is on.
- Highlights and chimes only come from the chat you are watching. A YouTube line stays quiet while Twitch or IRC is the open window.
- System keeps the notice text. The gift button stays on Gifts/Subs. Shift+left-click clears a highlight row or a gift button. A plain click on a gift button still puts the reply in the chat line. Redeems, polls, predictions, hype trains, and the separate cheer feed need the channel owner. Chat, raids, announcements, public cheers, and moderation notices still show for a normal viewer.

## ForgetMeNot

- Set starts a 24-hour day. At that hour the next day, the other buttons clear. A live Twitch stream holds the day, and the buttons stay until 15 minutes after the stream ends.
- Shift+Reset rebuilds the buttons and Highlights from the log. A plain Reset does not.
- The channel owner is always button 1 in the blue Greeted column. The button is gold while they are in the room, and blue when they are not.
- Copy/Enter chooses the green button. Copy copies the line. Enter sends it.
- Green is a new arrival. Blue is a hello. Magenta is a goodbye.
- A newbie with no badges is caught the same as anyone else. A gift sub does not hide them.
- Panel buttons stay a fixed height. Clear, Desktop, and X sit on the top row.

## Layout and windows

- Tab order: Web, Chat, Messages, Highlights, ForgetMeNot, Bubbles, ScratchPad, with bars between groups.
- Float windows are standard resizable windows, so Windows 11 Snap Layouts work. Min size 320x240.
- Desktop restores each panel to where you last put it.
- A click plays when a panel snaps to an edge or to another panel.
- Title bar is dark on Windows 11 and on Windows 10.
- Setup is reachable from any floated panel and from Desktop. Ctrl+Shift+S opens it.
- Ctrl+Shift+F floats the current tab. Ctrl+Shift+X docks it.

## Composer and browser

- BluberryJam Twitch and YouTube composers use a rounded bar, like IRC and the Twitch box.
- Enter and Send jump the open chats to the end, after the new line has laid out.
- Bubble button on the tab strip. Chat and Word open in their own windows, not the stream browser.
- Bubble pages pack the current list once. They do not follow live chat.
- Bubble bookmarks rewrite to the folder the exe is in, so an old Debug path is replaced.
- Browser loads four unpacked extensions: uBlock Origin, SponsorBlock, Dark Reader, Return YouTube Dislike.

## Notes and nick menu

- Right-click a nick in chat or in the nick list, or any @name in a chat line, opens the same menu. Your own nick does not. Shift+right-click a ForgetMeNot name opens that menu.
- Nicklist badges have a tooltip.
- One card per nick. It shows the color, the word count, first and last seen, and the badges. Also known as is the same list as the ScratchPad note. Friend, Nice, and Naughty sit on the card.
- It shows `@nick`, follows the theme, and Esc closes it.
- Saved in `Documents/BluberryJam/notes.json`.
- Current Messages title is `@nick Current Messages`, with Words spoken on the right in small grey.

## Guide

- `DevHelper/BluberryJam-guide.html` matches the current app: EventSub, commit search, float keys, ForgetMeNot.
- Chat Bubbles and Word Bubbles are bookmarks. Both use the same spiral packer and the BluberryJam dark theme.
- The HTML files copy next to the exe on build, and the app also looks in DevHelper.
