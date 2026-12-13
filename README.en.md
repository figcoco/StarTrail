# StarTrail · 星径

[简体中文](README.md) · **English** · [Detailed guide (Chinese)](docs/guide-zh-CN.md) · [Voice packs (Chinese)](Voices.md)

A Windows desktop companion for **魔兽世界：无限**, the Chinese WoW Forever client. A small Lua add-on displays a color strip containing your level, position and quest progress. StarTrail decodes it locally and can suggest a route, look up items and discuss talent choices. It displays advice, not game inputs.

## Download v1.6.1 · Windows x64

| Edition | Which one should I use? |
| --- | --- |
| **[Download Portable ZIP](https://github.com/figcoco/StarTrail/releases/download/v1.6.1/StarTrail-1.6.1-Portable-win-x64.zip)** (recommended, ~500 MiB) | Best for a first install or a new PC. Includes the .NET runtime, SenseVoice Mandarin dictation and local MeloTTS and Kokoro voices |
| [Download Lite ZIP](https://github.com/figcoco/StarTrail/releases/download/v1.6.1/StarTrail-1.6.1-win-x64.zip) (~16 MiB) | Requires the [.NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0). Uses Windows Chinese speech components instead of bundled speech models |

Both editions include the game add-on. **Extract the entire ZIP**, then launch `StarTrail.exe`. Existing StarTrailState 1.2.1 installations still work. [Release notes and SHA-256 checksums](https://github.com/figcoco/StarTrail/releases/tag/v1.6.1)

![StarTrail dashboard showing a sample Westfall route](docs/images/dashboard-en.png)

## First run

1. Launch `StarTrail.exe` and click **English** in the upper right. Switching languages reopens the panel and clears the current chat, but keeps saved preferences and notes. **Demo overlay** works without WoW, an account or a model.
2. Click **Install add-on** and select `_forever_` or `_forever_\Interface\AddOns`. Alternatively, copy [StarTrailState](StarTrailState) into AddOns. Restart WoW and enable it. Version 1.2.1 still works. Use `/ststate pos 0 0` to anchor the strip at the bottom left.
3. Use a windowed or borderless client, select its window and start tracking. With WoW in front, StarTrail normally processes a 480 × 110 region every four seconds. These local reads are not sent to a model frame by frame.
4. For AI features, select **Continue with ChatGPT** and sign in through your browser. Available models and usage depend on what your account grants. Disable **Auto-plan** and **AI banter** if you only want on-demand requests.
5. Open **Companion** and type, or try **Test mic**. The portable edition includes CPU-based SenseVoice Mandarin dictation and MeloTTS by default. English changes the UI, not the speech recognition language, game data or Chinese memory commands. The microphone does not start on launch.

| Shortcut in WoW | Action |
| --- | --- |
| `Ctrl + Alt + V` | Talk or cancel. Continuous mode allows up to six turns |
| `Ctrl + Alt + R` | Plan from current state text |
| `Ctrl + Alt + G` | Send one image of the selected game window for planning |
| `Ctrl + Alt + H` | Toggle the overlay without stopping tracking |

![Sample in-game overlay](docs/images/overlay-en.png)

## Microphone and volume

In **Companion**, select a microphone and use **Test mic** to check levels and local dictation. The bottom controls apply immediately and save automatically without affecting Windows or game volume.

- **Mic gain (0–300%)** defaults to 100%. Try 125% if quiet; lower it if audio clips. At 0%, the mic closes and the shortcut cannot reopen it.
- **Auto gain** boosts quiet speech before dictation. Turn it off for manual control only.
- **Playback (0–100%)** controls replies, route narration, event clips and previews. At zero, captions remain visible and new synthesis requests are skipped. **Reset** restores both levels to 100% and turns auto gain on without changing your device or voice.

## Gear and talent questions

Enable **Companion → WoW DB**. Try “What does 旋风之斧 give me, and where do I get it?” or “What should my warrior take next for solo leveling at my current level?”

![Example talent lookup and source link in the companion panel](docs/images/companion-en.png)

| Tool | Input and scope |
| --- | --- |
| `read_game_state` | Reads the selected game window’s strip. It includes class and level, not currently equipped gear or learned talents |
| `capture_game_window` | At most one screenshot per turn. The lower-left chat area is masked by default; the rest remains visible |
| `search_wow` | Finds items, quests, recipes, NPCs, instances and maps by Chinese name or ID. Retrieves details for a clear match or returns candidates |
| `lookup_talents` | Looks up class trees, point budgets, gates and prerequisites. Describe your build or show the talent panel for more specific advice |

[无限图鉴](https://wuxianwow.com/ai) is an unofficial database. Open the source link in chat to verify an [item](https://wuxianwow.com/item/6975) or a [talent tree](https://wuxianwow.com/talents/1). Database tools share a two-call budget per user turn; one tool call may perform both search and fetch. Automatic planning and proactive banter do not call these tools. Screenshots show the actual app with simulated data and sample replies.

## Build locally

Use **Windows 10 version 2004 or later, or Windows 11 x64**, the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) and access to NuGet. Clone or extract the source, then run PowerShell in the folder containing `StarTrail.csproj`:

```powershell
dotnet restore
dotnet build -c Release --no-restore
dotnet run -c Release --no-build
```

The basic build can show the UI and demo without Python, WoW, model weights or keys. It uses installed Windows Chinese speech components where available.

**Build a distributable ZIP** using Windows `curl.exe` and `tar.exe`. Choose one:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Portable
```

Find the unpacked app and ZIP under `artifacts\`. The smaller build requires the .NET 9 Desktop Runtime on the destination machine. `-Portable` includes the runtime, SenseVoice, MeloTTS, Kokoro and preview WAVs. The scripts download and verify model assets, cached under `obj\`. Extract the **whole folder** before launching. Optional Doubao 2.0 and 3.0 speech use a separate Volcengine key and are billed independently.

### Optional checks

On an interactive Windows desktop with Python 3.12 x64:

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-test.txt
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Verify -Python .\.venv\Scripts\python.exe
```

- `-Verify` runs Lua 5.1 fixtures and desktop checks. Screenshots and `verify.log` go to `obj\`. FFmpeg enables extra audio checks when installed.
- Add `-Portable -SpeechChecks` for additional speech tests with Windows Chinese voices. Generating the sample WAVs takes time.
- Optional live database check: `dotnet run -c Release -- --verify-db` from the repository root. It queries a sample item and a level 33 warrior tree, writing `obj\lookup.log` without using ChatGPT or character information.

## Data and source layout

- Depending on the feature, the model receives the question, game state, recent context, enabled relevant notes, tool results or permitted screenshots. Each tool round requires a follow-up model request. The chat screenshot toggle is separate from manual visual planning.
- Only database query fields (such as a game term, ID, category, class, level and tree) go to `wuxianwow.com` from the desktop client. Raw microphone audio is not sent to the chat model. Optional cloud speech sends the text to be read to the speech provider.
- Credentials, voice settings and memory are encrypted for the current Windows user under `%LOCALAPPDATA%\StarTrail`. Sign in again on each machine. No accounts, recordings, weights or database dumps are shipped in this repository.
- See [Windows.cs](Windows.cs) for startup, [GameAgent.cs](GameAgent.cs) for tool dispatch, [WowDatabase.cs](WowDatabase.cs) for the database adapter and [en.json](en.json) for English resources. See [NOTICE.txt](NOTICE.txt) and [Licenses](Licenses) for third-party components and references.
