# Install BluberryJam on Windows

BluberryJam 1.0 for Windows is the setup file `BluberryJam-1.0.0-Setup.exe`. One run copies BluberryJam into Program Files, adds a Start menu shortcut, and offers to launch the app. Your logs, emotes, and settings stay in `Documents\BluberryJam` and are not removed when you install over an older copy or uninstall the program files only.

## Build the installer

The app is still 1.0. The setup file is still `BluberryJam-1.0.0-Setup.exe`.

1. Install [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) if you build from source.
2. Install [Inno Setup](https://jrsoftware.org/isinfo.php) 6 or 7 (free).
3. In PowerShell, publish the app:

```powershell
dotnet publish "D:\BluberryJamBeta\BluberryJam.csproj" -c Release -r win-x64 --self-contained true -o "D:\BluberryJamPublish"
```

4. Compile `D:\BluberryJamBeta\BluberryJamMaker.iss` in Inno Setup. The finished setup is `BluberryJam-1.0.0-Setup.exe`.

Give that file to anyone who needs BluberryJam. They double-click it, accept the prompts once, and BluberryJam is installed.

## Install on a PC

1. Close BluberryJam if it is running.
2. Double-click `BluberryJam-1.0.0-Setup.exe`.
3. Follow the wizard (Next → Install). Administrator approval is normal for Program Files.
4. Optional: check **Create a desktop shortcut**.
5. Leave **Launch BluberryJam** checked at the end, or start it from the Start menu.

## Sign in to Twitch

You do not copy an OAuth token. BluberryJam asks Twitch for one after you approve a short code.

1. In Setup, paste the Twitch client id. One id works for every copy of BluberryJam. It is not your Twitch password. If you are making it yourself, register an application named BluberryJam at https://dev.twitch.tv/console/apps, set the OAuth Redirect URL to `http://localhost`, and copy the Client ID only. Leave the client secret alone.
2. Click **EventSub**. This is the chat BluberryJam shows. A code appears and the browser opens https://www.twitch.tv/activate. Sign in as the account you chat as, enter the code, and click Authorize. The status line says EventSub connected as your name. After an update, click EventSub again so Twitch can grant newer permissions. A missing permission does not stop chat.
3. IRC is optional and is a second login with the same client id. Click **Connect** on Twitch IRC Chat, or in Setup. Enter that code at the same page. Approving EventSub does not approve IRC.
4. Another try waits 60 seconds. On IRC, clicking Connect while its code is showing cancels that login.

The full notes, including how the phone uses the Windows IRC sign-in, are in the guide at https://angelbrace.github.io/BluberryJam-Guide/.

## WebView2

Twitch Chat and YouTube Chat need the **Microsoft Edge WebView2 Runtime**. Most Windows 10 and 11 PCs already have it. If chat pages stay blank after install, download and run the Evergreen bootstrapper from Microsoft:

https://go.microsoft.com/fwlink/p/?LinkId=2124703

## Uninstall

Windows **Settings → Apps → Installed apps → BluberryJam → Uninstall**. That removes the program under Program Files only. `Documents\BluberryJam` is left on disk.

## Developer publish only (no installer)

```powershell
dotnet publish "D:\BluberryJamBeta\BluberryJam.csproj" -c Release -r win-x64 --self-contained true -o "D:\BluberryJamPublish"
```

Run `D:\BluberryJamPublish\BluberryJam.exe` directly from that folder. Compiling `BluberryJamMaker.iss` is what builds the setup file.