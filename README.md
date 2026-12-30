# VRC Soundboard

Plays sounds on a chosen audio device from a hotkey or an avatar action in VRChat.

![The main window, with example sounds, hotkeys and VRChat triggers](docs/main.png)

## Requirements
- 64-bit Windows 10 or 11 (N editions also need Microsoft's Media Feature Pack).
- VRChat running on the same PC, on desktop or in PC VR. Standalone Quest is not supported.
- A virtual audio mixer such as [Voicemeeter](https://vb-audio.com/Voicemeeter/), so your mic and the sounds reach VRChat together.

## Install
1. Download `VRCSoundboard.exe` from the Releases page, or build it (see the end).
2. Put it in a normal folder such as one in Documents. It saves its settings next to itself, so Program Files may not work.
3. Run it. The program is not signed, so Windows may warn about an unknown publisher.

No sounds are included; drag your own audio files into the window.

## Mixing with your microphone (Voicemeeter)
- Set the soundboard's output to a Voicemeeter virtual input, for example `VAIO3 IN` in Voicemeeter Potato.
- Turn on **B1** on that strip and on your microphone's strip, so B1 carries both.
- In VRChat set the microphone to **Out B1 (VB-Audio Voicemeeter VAIO)** and turn off its noise suppression, which can filter sounds out.
- To hear the sounds yourself, turn on A1 on the soundboard's strip or pick a second device in "Also play on".

## Avatar actions
1. In VRChat: Action Menu > Options > OSC > Enabled.
2. Add a sound, press **Pick...**, do the action on the avatar, choose the entry that appears in bold.

- Only things that change an avatar *parameter* can be detected (toggles, emotes, gestures, contacts/PhysBones with a parameter).
- Triggers go by parameter name, so they work on every avatar that uses the same name.
- A sound can have several triggers; any one of them plays it. Press *Add* next to the trigger list in Edit. The boxes below the list change the selected trigger.
- *Only while* adds a second condition that must be true at the same time, in either order. With the stop option, the sound stops when either one ends. With a fixed OSC port, the second action must have changed once before its value is known.
- A sound stops when its action ends. Untick *Stop the sound when its trigger is no longer true* in Edit to let it play to the end. With several triggers, the one that started the sound counts. The list shows these with (hold).
- *Delay before playing* waits that long after the action. With the stop option ticked, the action has to last that long or nothing plays.
- *Ignore repeats for* is the minimum time between two avatar triggers of the same sound.
- For 2 seconds after an avatar loads, triggers are ignored so saved toggles don't all play.
- VRChat finds the app by itself (OSCQuery), so it runs alongside face tracking. Options has a fixed port 9001 fallback.

<img src="docs/edit.png" width="450" alt="The Edit window, with the hotkey and avatar action settings of one sound">

## Groups
One entry can hold several sounds that share a trigger or hotkey; each trigger plays one of them.

- Make one: select several entries (Ctrl+click) and press **Group**, add files in **Edit**, or add several files at once and answer Yes.
- **Play order** in Edit: *Shuffle* plays every sound once before any repeats and never plays the same one twice in a row. *In order* goes from the top.
- The round is remembered when the app is closed normally. Each sound also has its own volume. **Ungroup** splits a group.

## Right-click menu
Right-clicking the list offers the same commands as the buttons at the bottom, plus *Duplicate*, *Copy to profile* and *Remove all VRChat triggers* (asks first; hotkeys are kept).

<img src="docs/menu.png" alt="The right-click menu of the sound list">

## Duplicating
Right-click sounds and choose *Duplicate*, or press Ctrl+D. The copy keeps everything except the hotkey, since a key can only belong to one entry. Until you change its trigger, both play together.

## Volume leveling
Every sound is brought to about the same loudness (-16 LUFS, by its loudest 0.4 s). The volume sliders work on top of that. The files are not changed. Turn it off with Options > Level volumes automatically.

## Silence at the start
Silence at the start of a file (more than 30 dB below its peak) is skipped so sounds play right away. The files are not changed. Turn it off with Options > Skip silence at the start of sounds.

## Profiles per avatar
A profile is a full set of sounds, hotkeys and triggers. The first one, Default, is used for every avatar without its own.
- *New...* makes one, as a copy of the current profile or empty, and can link it to the avatar you are wearing.
- When you change avatar, the soundboard switches to that avatar's profile. Turn this off with Options > Switch profile when I change avatar.
- One profile can be used for several avatars, and one avatar can have several profiles: wear the avatar, select the profile, press *Use this profile for this avatar*. With several, the one you last used on that avatar is opened.
- To change between an avatar's profiles without the desktop, set a hotkey or avatar action under Options > *Switch between an avatar's profiles*. Each use goes to the next one, and a voice only you hear says its name. *Bind in VR* works for this too.
- Sounds that stop when their action ends also stop when the profile changes.
- Right-click sounds in the list and use *Copy to profile* to copy them to another profile.
- Devices, master volume and the stop-all hotkey are shared by all profiles.

## Binding while in VR
Press **Bind in VR...**, tick the sounds, press Start and put the headset on. A voice says when to move normally, then names each sound; do its action twice. It saves each one and plays the sound so you can check.

<img src="docs/bind.png" width="450" alt="The Bind in VR window, with two sounds ticked">

- To set up or change just some sounds, select them in the main list first, or right-click them and choose *Bind in VR*. Only those are ticked. With nothing selected, every sound without a trigger is.
- *New trigger* sets whether the new trigger is added or replaces an old one. A sound with exactly one trigger has it replaced unless you choose otherwise.
- *Start after* is how long you have to put the headset on (0 to 300 seconds). It is remembered.
- The voice and previews play on "Also play on" if set, otherwise the Windows default device, never on the soundboard output.
- During "move normally", don't touch any contacts you want to use: whatever changes then is ignored for the rest of the session.
- A sound with no clear action is skipped after 45 seconds.
- *Listen for* chooses what counts: avatar actions, movements (crouch, lie down, jump, walk, run, sit in a seat, AFK) or hand gestures. For the last two, go back to normal after each repeat. One session uses one kind.
- VRChat only reports those movements. Raising an arm, nodding or kicking needs a contact or PhysBone with a parameter on the avatar.

## Notes
- Formats: WAV, MP3, M4A/AAC, FLAC, WMA. Not OGG/Opus.
- Closing the window keeps it running in the tray; right-click the tray icon to exit.
- Tick *Stop the sound when the hotkey is released* to play a sound only while its hotkey is held down. This is separate from the avatar stop option.
- Uses normal Windows hotkeys (no keyboard hook, no AutoHotkey).
- `settings.xml` and `VRCSoundboard.log` are next to the exe. Sounds are played from where they are, so don't move the files.

## Building
Run `src\build.ps1` in PowerShell. It uses the C# compiler that comes with Windows, so nothing else has to be installed. The finished `VRCSoundboard.exe` appears in the main folder.

When rebuilding, exit the soundboard first if it's running (right-click its tray icon), because Windows can't replace a program that's open.

Not affiliated with VRChat or VB-Audio.
