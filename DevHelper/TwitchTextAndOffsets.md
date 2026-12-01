# Twitch text and the BluberryJam shadow

Twitch colors the username. The message text stays the theme color: light on a dark chat, dark on a light chat. Twitch's own site does not draw a hard black outline around those letters. That outline shows up in overlays (OBS, Streamlabs, StreamElements) as a fixed black `text-shadow`, usually one pixel up, down, left, and right.

Readable Colors are already in BluberryJam. `ReadableName` lightens a dark nick on a dark theme and darkens a light nick on White or Pink. That adjustment is drawn here. It does not change the color Twitch stored, and it does not draw a shadow. IRC Chat Settings has the Readable Colors switch. A web-only line still runs through the same pass when BluberryJam paints the row.

## What fits BluberryJam

Chat text is a `TextBlock` per word inside the chat row. The nickname is a button. WPF has no `text-shadow`. A custom element that draws the same string nine times would replace those blocks, so wrapping, italic Arrival text, highlight chips, and the nick button would have to be rebuilt.

The shadow that fits is one black copy of the letter, shifted 1 pixel down and to the left, with no blur. The light comes from above and off to the right, so the dark copy sits behind the letter. It sits on the message text and the nickname. The clock, emotes, and orange highlight chips stay plain. On White or Pink the copy is dark gray so it still sits behind the letter.

Text shadow in Setup, under Message buttons and next to Nick tint, turns this on. It starts off. It is not a second settings window, and it is not the eight-direction outline.

## Where the switch applies

The shadow is for BluberryJam rows: All, Twitch, YouTube, Twitch IRC, Highlights, and LogViewer. Twitch's own web chat page keeps Twitch's drawing. Turning IRC off leaves Twitch Chat on that page, so this switch does not change the web page.
