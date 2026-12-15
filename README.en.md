# StarTrail · 星径

[简体中文](README.md) · **English** · [Detailed guide (Chinese)](docs/guide-zh-CN.md) · [Voice packs (Chinese)](Voices.md)

A Windows game companion. **Any game** supports on-demand screenshots of a selected window, web search, voice and text chat, custom personas and separate chat histories. **WoW: Infinite** adds leveling guidance, quest tracking, event banter and a game database for the Chinese 魔兽世界：无限 client. StarTrail offers advice, not game inputs.

## Download v2.3.1 · Windows x64

| Edition | Which one should I use? |
| --- | --- |
| **[Download Portable ZIP](https://github.com/figcoco/StarTrail/releases/download/v2.3.1/StarTrail-2.3.1-Portable-win-x64.zip)** (recommended, ~515 MiB) | Best for a first install or a new PC. Includes the .NET runtime, SenseVoice Mandarin dictation as well as local MeloTTS, Kokoro and BGE semantic retrieval |
| [Download Lite ZIP](https://github.com/figcoco/StarTrail/releases/download/v2.3.1/StarTrail-2.3.1-win-x64.zip) (~18 MiB) | Requires the [.NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0). Uses Windows Chinese speech components instead of bundled speech models |

Both editions include the game add-on. **Extract the entire ZIP**, then launch `StarTrail.exe`. Existing StarTrailState 1.2.1 installations still work. [Release notes and SHA-256 checksums](https://github.com/figcoco/StarTrail/releases/tag/v2.3.1)

**Upgrading from 1.x?** Close the old app and extract this release manually into a new folder. Existing settings, sign-ins and memories stay with the same Windows account. From 2.0, go to **Settings → Language & updates** for English or Chinese and startup checks. When GitHub has a newer stable release, choose **Update & restart** to download the same edition, verify its size, SHA-256 and version, and launch from a new sibling folder. The old folder stays in place; point your shortcuts to the new one.

![Any game: web search with a clickable source, demo](docs/images/companion-en.png)

## Getting started

1. Open **Settings → Models & accounts** at the bottom left. Sign in with ChatGPT or choose an API provider and enter a base URL, model ID and key. Enable images only for models that accept them. Test the connection, then **Save and use**. Model APIs, search and cloud speech are billed separately from ChatGPT.
2. Go back to **Any game**. Select the game window manually and use Preview to see the full window, including the lower-left corner. No plug-in or periodic capture is needed. Text chat and web search also work without a selected window.
3. Type or click Talk. Both modes can look up game guides and everyday topics without a selected window. Try “Look up the opening hours of the British Museum.” **Tools & search** lets you disable screenshots or web search and switch from public Exa MCP to Tavily or Brave with your own search key.
4. In **Voice & microphone**, select a mic, test dictation and choose a voice. Mic gain and playback are independently adjustable from **0–300%**. 100% is the original level. Conversation defaults to **6 turns**, counting the initial utterance. Enter **1–999** and press Enter or leave the field, or enable **Unlimited turns**. To keep chatting, enable **Conversation** and **Unlimited turns**, then disable **Stop listening after 7 seconds of silence**. Click **Talk** to start. Silence is handled locally without chat requests. Speak during voice replies to interrupt while turns remain. **All speech except previews** also enables the mic for typed replies, banter and route narration when the game or StarTrail is in front. Speech recognition is optimized for Mandarin.

   **Pause timing** defaults to Natural. SenseVoice uses local Mandarin phrase-ending cues to wait about 1.4–3.6 s; Windows dictation waits about 2.4 s. Choose Patient (4 s) for longer pauses or Quick (1.1 s) for short commands. Temporary transcripts stay on the device. Echo filtering compares the microphone with StarTrail’s own audio, not the full system output.
5. Choose a persona in the sidebar. Click its compose icon to start a new chat, select any nested title to resume, or search by persona or chat title.

**Switching apps:** While the selected game is running, the overlay and an active voice chat stay on by default when you switch apps, take screenshots or minimize the game. The mic keeps transcribing and sending turns. Automatic WoW sampling pauses until you return. Use **Settings → Capture & overlay** to opt out.

## Personas and chat history

Choose from six presets: StarTrail, Lan, Flint, Sunny, Sage and Breeze. **New persona** opens an editor where you can start from any preset or custom persona. Give it a name, speaking style and greeting. Copies inherit no conversations or memories. Use **…** beside a preset to make a copy or beside a custom persona to edit or delete it.

**Give each persona a voice.** Choose a speaker in **New persona** or **… → Voice**, then test and save it. All six presets can have their own voices. Copies inherit the template’s voice and can change it independently. Existing personas use **Use global voice** by default. Chats and event banter follow the persona; route narration uses the global selection.

![Create a new persona from a template](docs/images/persona-en.png)

- Completed text and voice exchanges are saved automatically. The first question becomes the title. Rename or delete the active chat in its header. Start a fresh chat or reopen one to restore recent messages and retrieve relevant earlier exchanges from that chat.
- In [Settings → History & memory](docs/images/history-en.png), turn off automatic history for temporary chats without deleting existing threads. Pinned memories have a separate switch and can be shared across chats in the same persona and notebook. Existing pins stay with StarTrail. If memory was off before the upgrade, automatic history starts off too.
- History is separated by account or provider endpoint, persona, game mode and notebook. Changing only the API key for the same provider and address uses the same history. Local history stores text, voice transcripts and source links, not recordings or screenshots.

![Voice settings and adjustable conversation limit](docs/images/voice-en.png)

## Four memory layers and token presets

**Settings → History & memory** manages recent role-based messages, rolling thread digests, learned preferences, and relationship context such as names, shared experiences and conversational habits. Original pins stay separate.

| Preset | Recent turns | Digest every | Estimated history tokens |
|---|---:|---:|---:|
| Economy | 6 | 20 | 3,600 |
| **Balanced (default)** | 20 | 15 | 12,000 |
| Immersive | 50 | 10 | 30,000 |
| Custom | 1–100 | 5–50 | 1,500–60,000 |

- The estimate covers history text only. Tool calls, images, pins, the current question and replies are separate. Long turns reduce the effective window. This is not a billing cap or a mic turn limit.
- With history enabled, automatic learning, AI digests and sharing are on by default. **Each AI digest sends text from the current thread and its previous digest to the selected model in one extra request.** Switch AI digests off for local summaries. No bulk processing of all past chats on upgrade.
- Digests and messages stay in one chat. Extracted preferences and relationship notes can be shared within the same persona, account, mode and notebook. Disable sharing to keep those separate too. Deleting an automatic note does not erase the source chat.
- Portable runs [BGE semantic retrieval](https://huggingface.co/BAAI/bge-small-zh-v1.5) on the CPU when needed. Lite uses keyword matching. Neither needs an embedding service.

![Memory settings and estimates](docs/images/history-en.png)

## Model connections

[Model settings](docs/images/model-en.png) · [Tool settings](docs/images/tools-en.png)

Alongside ChatGPT, use **OpenAI Chat Completions-compatible** endpoints. Presets include OpenAI, DeepSeek, Claude, Gemini, OpenRouter, Qwen, Doubao Ark, Kimi, Zhipu, SiliconFlow, MiniMax, Hunyuan, Qianfan, Grok, Mistral, Groq, Together, Azure OpenAI, Ollama, LM Studio and a custom entry.

- Enter the model or deployment ID and regional base URL available on your account. Use a compatible endpoint, not a provider-specific native protocol. Tool reliability and image input depend on the model. Remote endpoints require HTTPS. Local loopback permits HTTP and an empty key. Changing the address requires re-entering the key.
- Testing sends a short text request, not an image or a tool call. One configuration is saved per provider. Switching to an API disables automatic WoW planning and AI event banter until you opt in again.

## WoW module

Select **WoW: Infinite**. In **Settings → WoW settings**, install StarTrailState into `_forever_` or its `Interface\AddOns` folder, then restart WoW. In the foreground, tracking samples the bottom-left 480 × 110 area locally about every four seconds. Planning waits for the complete quest log. Type `/ststate pos 0 0` to align the stripe to the bottom-left corner.

![Demo leveling route](docs/images/dashboard-en.png)

[Overlay example](docs/images/overlay-en.png) · Ask about gear or talent choices and check the linked [unofficial database](https://wuxianwow.com/ai) sources. These game-specific features are absent in Any game mode.

| Shortcut | Action |
| --- | --- |
| `Ctrl + Alt + V` | Start talking; press again to stop |
| `Ctrl + Alt + G` | Ask to see the screen in Any game; plan from a screenshot in WoW |
| `Ctrl + Alt + H` | Show/hide the overlay. Hiding it stops the mic but keeps WoW tracking enabled. |
| `Ctrl + Alt + R` | WoW only: plan from text state |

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

Find the unpacked app and ZIP under `artifacts\`. The smaller build requires the .NET 9 Desktop Runtime on the destination machine. `-Portable` includes the runtime, SenseVoice, MeloTTS, Kokoro, BGE and preview WAVs. The scripts download and verify model assets, cached under `obj\`. Extract the **whole folder** before launching. Optional Doubao 2.0 and 3.0 speech use a separate Volcengine key and are billed independently.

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

- `dotnet run -c Release -- --verify-web` exercises public search and GitHub checks. With `-Verify` each packaged EXE also checks its ZIP digest, extraction layout and version without launching a second copy.

## Data and source layout

- Your selected model receives the question, persona name and style, recent messages, thread digest, relevant previous messages, enabled learned notes and pins and tool results. Each tool round can add a model request. Limit: one screenshot and one web search per user turn. Only the selected window is captured. Any game keeps the entire window visible. Only WoW masks the lower-left 36% of the width and 30% of the height by default. Preview the window to check for personal information. Manual WoW screenshot planning is separate from chat permissions.
- Search services receive model-generated keywords. WoW database calls include game queries such as item names and classes. Mic audio stays local. Cloud speech receives text to read. Accounts, keys, voice settings, personas, histories and pinned memories use Windows current-user DPAPI under `%LOCALAPPDATA%\StarTrail`. Configure them again on another computer.
- [Core](Core/GameModule.cs) · [Tool loop](Core/GameAgent.cs) · [WoW module](Modules/WoW) · [API, search & updates](Infrastructure) · [Desktop entry](Windows.cs) · [Localization](en.json) · [Dependencies](NOTICE.txt) · [Licenses](Licenses)
