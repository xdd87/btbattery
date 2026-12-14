# btbattery
app that sits in your taskbar displaying media info,your bluetooth devices charge level and cpu,gpu,ram load 

!!!!!i couldnt figure out how to add exe here,so download .cs and build in one folder and launch build,after that exe will appear in the same folder!!!!!

BtBattery — Bluetooth battery, player and volume on the taskbar (Windows 11 and 10)
==================================================================================

WHAT IT IS
----------
A small program that lives next to the taskbar and always shows:
  • the battery level of connected Bluetooth devices (headphones, etc.);
  • the title and artist of the track that is playing right now (as a scrolling line),
    the album cover and a thin line showing how much of the track has played (you can
    click it to seek);
  • player buttons: previous, pause/play, next;
  • thin visualizer lines that move to the sound;
  • a volume slider and a "mute" button.
It looks like a native Windows 11 element: colors, font, rounded corners and the accent
color are taken from the system, and all colors can be changed in the settings. It also
works on Windows 10. It uses very little memory. It does not use the internet and does
not send anything anywhere.


REQUIREMENTS
------------
  • Windows 11 (best) or Windows 10 (the track title line needs version 1809 or newer).
  • Nothing else needs to be installed: .NET Framework 4 is already part of Windows 10 and 11.


WHAT'S IN THE FOLDER
--------------------
  BtBattery.exe   — the ready-to-run program; this is what you launch.
  BtBattery.cs    — the source code (you can open it in Notepad and see what it does).
  build.bat     — rebuilds BtBattery.exe from the source code (only needed if the
                  ready-made exe does not start).
  README.txt    — this guide.


HOW TO START
------------
1. Unpack the folder to a permanent place, for example "Documents\BtBattery".
   Do not run it from inside an archive and do not keep it in "Downloads": if the file
   is later deleted or moved, autostart will stop working.

2. Double-click BtBattery.exe.
   If Windows says "Windows protected your PC" (SmartScreen):
   click "More info" → "Run anyway". This happens with any program that has no digital
   signature; the program's code is right next to it, so you can check it.

3. A bar will appear, and in the tray (the area near the clock, possibly behind the "^"
   arrow) there will be a blue icon with three stripes. Right-click it to open the menu,
   double-click it to open the settings.
   P.S i couldnt figure out how to add exe here,so download .cs and build in one folder and launch build,after that exe will appear in the same folder

If the ready-made exe does not start: double-click build.bat. It will build BtBattery.exe
with the compiler built into Windows (you should see "Done: BtBattery.exe"), then run
BtBattery.exe.


HOW TO USE
----------
  • Move the bar: hold the left mouse button on an empty spot of the bar and drag it
    wherever is convenient (for example, onto the taskbar). The position is remembered.
  • Lock the bar so you don't move it by accident: right-click the bar → Lock position.
    A locked bar cannot be dragged; to allow moving again, right-click the bar →
    Unlock position. The buttons and the slider keep working while it is locked.
  • Volume: click or drag on the slider; the mouse wheel over the slider changes the
    volume in steps of 2%. The speaker icon to the left of the slider mutes and unmutes
    the sound. It controls the device that Windows has selected for audio output.
  • Player: the ⏮ ⏯ ⏭ buttons work like the media keys on a keyboard — the command goes
    to the player that Windows considers active (Spotify, a browser, etc.).
    The thin line under the title shows how much of the track has played (if the player
    reports the track length); clicking the line seeks to that spot (if the player allows it).
    The album cover is shown under the buttons if the player provides it.
    Double-clicking the cover with the left button opens the app the track is playing from
    (a browser opens as a whole, you cannot pick a tab).
    While nothing is playing and there is no player, the line, cover, progress line and
    buttons are hidden.
  • Visualizer lines move to any sound currently going through the output device selected
    in Windows. This is the overall loudness, not individual frequencies.
  • Device battery: shown only for devices that report it to Windows themselves. If the
    percentage is visible in "Settings → Devices → Bluetooth", the program will show it too.
  • Notifications: when the battery drops to the chosen level (15% by default, and once
    more at 5%), a warning with a sound appears. When a Bluetooth device connects or
    disconnects, a short notification appears (checked about every 20 seconds).
  • In fullscreen games and videos the bar hides by itself and comes back afterwards.


SETTINGS (double-click the tray icon, or menu → Settings...)
------------------------------------------------------------
  Language         — language of the settings window, menu and notifications: Russian (default) or English.
  Transparency     — how opaque the bar is: from 30% (almost transparent) to 100% (solid).
  Transparent background — removes the bar's background entirely, leaving only the text,
                     icons and buttons (off by default). You then have to drag the bar by
                     its text or icons.
  Theme            — Auto (follow Windows), Dark, Light or Custom colors.
  Layout           — arrangement:
                       Auto        — the program detects where your taskbar is;
                       Vertical    — as a column, for a taskbar on the side;
                       Horizontal  — as a row, for a taskbar at the bottom.
  Your colors      — your own colors: background, text and accent (slider, lines, track
                     progress line). Click a colored square and pick a color. Everything
                     else is derived automatically. Reset colors restores the defaults.
  Show equalizer lines   — show the visualizer lines or not.
  Show album cover       — show the album cover or not.
  Player size N%         — size of the player (track title, progress line, buttons, cover),
                           from 50 to 200%. Battery and volume keep their size. If the player
                           is larger than 100%, the bar becomes wider (on the side) or taller
                           (at the bottom).
  Lock position    — lock the bar (to unlock: right-click the bar).
  Run at startup   — start together with Windows.
  Low battery alert at N%  — low battery warning and its level.
  Notify when a Bluetooth device connects / disconnects — connection notifications.
All changes are applied immediately.


RIGHT-CLICK MENU (tray icon or the bar itself)
----------------------------------------------
  Lock position / Unlock position — lock or unlock the bar.
  Settings...      — the settings window.
  Reset position   — put the bar back in its default place (unavailable while it is locked).
  Refresh now      — refresh device battery levels right now.
  Run at startup   — start together with Windows (checkmark = on).
  Diagnostics      — opens a report for troubleshooting (you can send it to the author).
  Exit             — close the program.


IF SOMETHING DOES NOT WORK
--------------------------
  • The headphone battery is not shown.
    Make sure the headphones are connected and that "Settings → Bluetooth" shows a
    percentage for them. If it is not there, the program cannot show it either. Some
    devices do not report their battery at all.
  • No track title, buttons, cover or progress line.
    You need Windows 10 1809+, and the player must report the track to the system
    (Spotify, browsers and most players do). The progress line only appears if the player
    reports the track length, and the cover only appears if the player provides it.
    Seeking does not work in every player. If that does not help, Diagnostics, the
    "Now playing" section will show the reason.
  • The bar disappeared or is in the wrong place.
    Right-click the tray icon → Reset position. If it disappeared in a game, that is
    normal: it hides in fullscreen mode.
  • The theme does not match the taskbar color.
    In the settings choose Theme manually (Dark or Light) or set your own colors via
    Custom colors. The Windows taskbar is semi-transparent, so the exact shade may differ slightly.
  • The bar does not move.
    It is most likely locked: right-click the bar → Unlock position.
  • It is already running but nothing is visible.
    The program runs as a single instance only. Check the tray icon (behind the "^" arrow)
    or close BtBattery.exe in Task Manager (Ctrl+Shift+Esc) and start it again.


HOW TO UNINSTALL
----------------
  1. Settings → Run at startup (uncheck it if it was checked) → Exit in the tray menu.
  2. Delete the program's folder.
  3. Optional: the settings are stored in the registry, under
     HKEY_CURRENT_USER\Software\BtBattery (a couple of bytes, you can leave it).
