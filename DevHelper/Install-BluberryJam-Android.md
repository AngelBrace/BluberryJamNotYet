# Install BluberryJam on Android

BluberryJam 1.0 for Android is the file `BluberryJam.apk`. It is not on the Play Store. The phone must be Android 8 or newer. The app opens on Chat. Chat, YouTube, and Stream open from UI at the top, next to Setup. Each one is a full finger target.

Chat is BluberryJam's own list, with a color around each name and a Chat box under the lines. A new line moves that list to the latest message when you are already at the bottom. Twitch's web chat and YouTube chat do the same. In Setup, Twitch switches that same stop to the web page. YouTube is the live chat page. Stream plays the channel as a 16:9 picture. It does not open the Twitch page, so the app prompt does not appear. Swipe right from Chat for the full picture, and swipe left to come back. Video on Chat hides the picture and keeps the sound. Tap Video again and the picture returns. Setup can open Stream already full. IRC is in Setup, and it sends after the sign-in there. All, the logs, Chat Bubbles, Word Bubbles, Highlights, and the scratch pad are in Setup too. 'Chat Bubbles' draws 100 lines at a time, and its slider looks back to the start. 'Word Bubbles' takes a still picture when you open it. How many starts at 40 and goes up to 1000. 'Highlights' keeps today's matching lines, oldest first, with the name and the time. Log Viewer can open a saved day, and that page has its own Chat Bubbles and Word Bubbles. Closing Log Viewer closes those views. In 'Setup', Text sets the message size, starting at 14, and the arrows set the row height. A sample row shows the size, and that choice is remembered.

YouTube chat asks YouTube for new lines on YouTube's own timer, the same way the Windows app does, so it keeps going when the YouTube page would time out. The YouTube page stays open for sending. Twitch chat can come from EventSub. In Setup, under Twitch EventSub, paste your Twitch client id and tap Connect. A code appears. Tap Open twitch.tv/activate, sign in, and enter that code. The login stays on the phone and renews itself. Chat lines then come straight from Twitch, and the Chat box sends through EventSub. Sign out puts Twitch chat back on the page. Times show as hour, minute, and second.

## Copy the file to the phone

Put `BluberryJam.apk` somewhere the phone can open it. Any one of these is enough:

- A USB cable, then copy the file into the phone's Download folder
- Email, Google Drive, or a message, then download the file on the phone

Leave the name as `BluberryJam.apk`.

## Allow the install

1. On the phone, open the Files app, or tap the download when it finishes.
2. Tap `BluberryJam.apk`.
3. If Android says the phone is not allowed to install unknown apps from this source, tap **Settings**.
4. Turn on **Allow from this source** for the app that opened the file. That is usually Files, Chrome, or Drive.
5. Go back. The install screen should be waiting.

You only allow the app that is opening this file. You do not turn on unknown apps for the whole phone.

Play Protect may say it does not recognize the app. That is normal for a personal install. Continue only if you trust the file you were given.

## Install

1. Tap **Install**.
2. When it finishes, tap **Open**, or find **BluberryJam 1.0** in the app list.
3. The app opens on Chat. In 'Setup', enter the Twitch channel. BluberryJam is already chosen. Twitch there switches Chat to the web page.
4. YouTube is the live chat page. Stream plays the Twitch channel. Logs and IRC are in Setup.

## Update an install that is already there

Install the new `BluberryJam.apk` over the BluberryJam that is already on the phone. Follow the same steps as the first install. Tap **Update** or **Install** when Android offers it.

Do not uninstall first. Logs, the scratch pad, and the saved rooms stay when the new file replaces the same app.

BluberryJam 1.0 also installs over DuoChat as an update. On first start it moves the DuoChat folder to BluberryJam and renames the daily logs to `BluberryJam-date`.

If Android refuses and says the package conflicts with an existing app, the phone already has a BluberryJam that was signed with a different key. Replacing that copy requires an uninstall, and uninstalling deletes the logs.

## Remove the app

Uninstall BluberryJam from the phone's app settings when you want it gone. That deletes the app's BluberryJam folder, including the daily logs, the scratch pad, and the saved rooms.
