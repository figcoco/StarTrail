# 星径 StarTrail

**简体中文** · [English](README.en.md) · [使用手册](docs/guide-zh-CN.md) · [语音设置](Voices.md)

在 Windows 上边玩边聊。**通用游戏**模式可以看你选中的窗口、联网查攻略、语音问答，支持自定义人设和多段独立对话；**魔兽世界：无限**模块在此基础上增加升级规划、任务进度、事件陪聊和无限图鉴。星径只提供建议，不操作游戏。

## 下载 v2.3.1 · Windows x64

| 选择版本 | 适合谁 |
| --- | --- |
| **[下载完整便携版 ZIP](https://github.com/figcoco/StarTrail/releases/download/v2.3.1/StarTrail-2.3.1-Portable-win-x64.zip)**（推荐，约 515 MiB） | 首次使用或换电脑。内置 .NET、SenseVoice、MeloTTS、Kokoro 和本机语义检索模型 |
| [下载轻量版 ZIP](https://github.com/figcoco/StarTrail/releases/download/v2.3.1/StarTrail-2.3.1-win-x64.zip)（约 18 MiB） | 已安装 [.NET 9 桌面运行时 x64](https://dotnet.microsoft.com/download/dotnet/9.0)。使用 Windows 中文语音组件，不含离线语音模型包 |

两个版本都包含游戏插件。下载后**完整解压**，打开 `StarTrail.exe`。已有 1.2.1 版状态插件可继续使用。[更新说明与 SHA-256 校验值](https://github.com/figcoco/StarTrail/releases/tag/v2.3.1)

**从 1.x 升级：** 先关闭旧版，手动下载这次更新，解压到新目录。沿用当前 Windows 用户的设置、账号和记忆。2.0 起可在「设置 → 语言与更新」切换中英文和管理启动检查。发现 GitHub 新稳定版时，点「更新并重启」下载同类型 ZIP，核验大小、SHA-256 和版本，在原目录旁解压启动。旧目录保留，原有快捷方式请改指向新目录。

![通用模式：联网搜索示例和可点击的来源](docs/images/companion.png)

## 第一次使用

1. 左下角打开 **设置 → 模型与账号**。可用已有 ChatGPT 连接，或选 API 服务商，填基础地址、模型 ID 和密钥。只为支持图片的模型打开图片输入。先测试，再点「保存并启用」。API、搜索和云语音各自计费，和 ChatGPT 套餐分开。
2. 点「返回游戏」，选择 **通用游戏**。手动选游戏窗口，点「本地预览」即可检查完整画面，左下角也会保留。通用模式不定时采集，也不要求安装插件。只聊天或查攻略可以不选窗口。
3. 打字或点「说一句」。通用和魔兽模式都能查游戏攻略和其他公开资料，例如「帮我查查杭州博物馆的开放时间」，不用选游戏窗口。**设置 → 工具与搜索** 中可以分别关闭看图、联网搜索，或把默认的 Exa 公共 MCP 换成 Tavily / Brave（各需密钥）。
4. **设置 → 语音与麦克风** 可以选设备、测麦、换声音。麦克风增益和播放音量均可独立调到 **0–300%**，100% 为原始音量。连续对话默认 **6 轮**，第一句算一轮。可输入 **1–999**，按回车或离开输入框保存，或打开 **不限轮数**。想一直聊，打开 **连续对话** 和 **不限轮数**，再关掉 **静音 7 秒后自动停止监听**。点「说一句」开始。安静时只在本机等声音，不为静音请求模型。**说话打断** 默认对还有剩余轮次的语音对话开启。选择「全部朗读」后，当游戏或星径在前台时，文字回复、事件搭话和路线播报也会开麦（不含试听）。

   **断句节奏** 默认选「自然」。SenseVoice 根据中文句尾在本机等待约 1.4–3.6 秒，Windows 听写约 2.4 秒。习惯边想边说可选「慢说」（4 秒），短指令可选「快速」（1.1 秒）。中间的听写草稿只留在本机。
5. 点左侧 **人设** 下的名字切换搭档。每行右侧的写字图标都能在该人设下新建对话。点缩进显示的历史标题就能续聊，或用放大镜搜人设和标题。

**切出游戏**：选定的游戏仍在运行时，按 Win、截图或最小化游戏，悬浮窗与已开启的语音对话默认保留。麦克风会继续听写并发送，自动读取游戏状态则暂停。按 `Ctrl + Alt + H` 隐藏并关麦，或在「设置 → 画面与悬浮窗」关闭常驻。

## 人设与对话历史

内置星径、岚、砾、小满、墨书和晚风 6 个预设。点 **新建人设**，任选预设或自己建过的人设当模板，改名字、说话方式和开场白。新角色只复制人设，不带走旧对话或固定记忆。点人设右侧的 **…** 可从预设创建副本，或编辑、删除自建人设。

**每个人设都有自己的声线。** 在「新建人设」或人设旁的 **… → 角色声线** 里选择、试听并保存。6 个预设也能直接换声音。副本会带入模板的声线，可单独修改。默认「跟随全局」沿用原设置；聊天和主动搭话随人设切换，路线仍用全局声线。

![基于已有模板新建人设](docs/images/persona.png)

- 成功的文字和语音问答自动保存，第一句作为标题。当前聊天顶部可重命名、删除。新对话不复制原消息和摘要；启用「同人设跨对话」时会共享提取的偏好、称呼和共同经历。
- **设置 → 历史与记忆** 中关闭自动保存可临时聊天，旧记录仍保留。固定记忆是独立开关，可跨同一人设和笔记本下的对话使用。旧版记忆留在「星径」下。原先关闭长期记忆的用户，升级后自动保存也默认关闭。

[历史与记忆设置](docs/images/history.png) · [如何保存和删除](docs/guide-zh-CN.md#人设与历史)

![语音、麦克风和连续对话轮数](docs/images/voice.png)

## 四层记忆和 Token 档位

**设置 → 历史与记忆**：最近问答以真实的用户、助手消息传给模型；滚动摘要保留话题和约定；长期记忆提取偏好与经历；关系记忆保留称呼、相处习惯和共同经历。称呼或偏好可在自动记忆列表中查看、删除。原来的固定记忆单独保留。

| 档位 | 最近问答上限 | 整理间隔 | 历史文本估算预算 |
|---|---:|---:|---:|
| 节省 | 6 轮 | 20 轮 | 3,600 |
| **均衡（默认）** | 20 轮 | 15 轮 | 12,000 |
| 沉浸 | 50 轮 | 10 轮 | 30,000 |
| 自定义 | 1–100 轮 | 5–50 轮 | 1,500–60,000 |

- 历史文本按长度估算，长消息会减少实际带入的轮数。工具、图片、当前问题、固定记忆和模型回复另计，不是账单上限。连续语音轮数单独设置。
- 开启历史时，自动整理、模型摘要和同人设跨对话默认开启。**每次模型摘要会将本段对话文字和前次摘要发给所选模型，产生一次额外请求。** 关闭模型摘要只在本机整理；关闭跨对话可隔离自动记忆。手动整理会重读近期消息。
- 完整便携版按需在 CPU 上运行 [BGE 中文语义模型](https://huggingface.co/BAAI/bge-small-zh-v1.5)，轻量版使用本机关键词检索。无需向量服务。更新不批量上传历史对话。

![四层记忆和预算设置](docs/images/history.png)

## 模型连接

[连接设置示例](docs/images/model.png) · [工具设置示例](docs/images/tools.png)

支持 ChatGPT 订阅，以及兼容 OpenAI Chat Completions 的 API。预设包括 OpenAI、DeepSeek、Claude、Gemini、OpenRouter、通义千问、豆包方舟、Kimi、智谱、硅基流动、MiniMax、混元、千帆、Grok、Mistral、Groq、Together、Azure OpenAI、Ollama 和 LM Studio，另有自定义入口。

- 按供应商实际开通的服务填写模型或部署 ID、区域地址。使用兼容接口而非厂商原生协议；实际可用的图片和工具能力取决于模型。远程地址需 HTTPS，本机回环可用 HTTP、可留空密钥。更换地址需重填密钥。
- 测试连接只发简短文字，不测试视觉或工具。服务商各自保存一套配置。首次切到 API 时，魔兽自动规划和模型即兴搭话会关闭，如需使用可手动打开。

## 魔兽模块

切换为「魔兽世界：无限」，在「设置 → 魔兽设置」安装星径状态，选择 `_forever_` 或其中的 `Interface\AddOns`，重启游戏。游戏前台约每 4 秒在本机读取左下角 480 × 110 数据区，收齐任务日志后可按状态规划。游戏里用 `/ststate pos 0 0` 将数据块贴到左下角。

![升级向导演示](docs/images/dashboard.png)

[悬浮窗示例](docs/images/overlay.png) · 在对话中问「旋风之斧怎么拿」「33 级战士单人升级怎么点天赋」。图鉴工具按需查 [无限图鉴](https://wuxianwow.com/ai)，点击答案旁的来源核实。通用游戏模式没有这些专属能力。

| 快捷键 | 作用 |
| --- | --- |
| `Ctrl + Alt + V` | 开始说话，再按停止 |
| `Ctrl + Alt + G` | 通用模式请求看画面；魔兽模式主动看图规划 |
| `Ctrl + Alt + H` | 显隐字幕和悬浮窗，不停止魔兽跟随 |
| `Ctrl + Alt + R` | 魔兽专属，按状态文字规划 |

## 从源码构建

需要 **Windows 10 2004+ 或 Windows 11 x64**、[.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) 和 NuGet 网络访问。克隆仓库或解压源码，进入包含 `StarTrail.csproj` 的目录，在 PowerShell 运行：

```powershell
dotnet restore
dotnet build -c Release --no-restore
dotnet run -c Release --no-build
```

以上命令即可试用面板和悬浮窗，不需要 Python、游戏客户端、语音大模型或密钥。基础构建使用可用的 Windows 中文语音组件。

**生成可分发的 ZIP**（两种任选，需要系统 `curl.exe` 和 `tar.exe`）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Portable
```

输出在 `artifacts\`。轻量版需要目标电脑安装 .NET 9 Desktop Runtime；`-Portable` 连同运行时、SenseVoice、MeloTTS、Kokoro、BGE 和试听样本一起打包。首次打包会下载并校验模型，缓存保存在 `obj\`。请完整解压后启动，别单独复制 EXE。语音推理使用 CPU，豆包 2.0 / 3.0 另需火山引擎语音密钥，按服务商规则计费。

### 可选验证

在有交互式桌面的 Windows 上，用 Python 3.12 x64 安装测试依赖。`-Verify` 运行 Lua 5.1 模拟游戏测试和桌面自检，并在 `obj\` 生成测试截图与 `verify.log`。有 FFmpeg 时额外测试音频格式。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-test.txt
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Verify -Python .\.venv\Scripts\python.exe
```

- 完整语音自检：再加 `-Portable -SpeechChecks`，需要系统中文语音。生成试听样本会花一些时间。
- 图鉴联网测试（独立、可选）：在仓库根目录执行 `dotnet run -c Release -- --verify-db`。只查询示例装备和 33 级战士天赋，结果在 `obj\lookup.log`，不使用 ChatGPT 或个人角色信息。

- `dotnet run -c Release -- --verify-web` 测试公开搜索和 GitHub 更新检查。打包加 `-Verify` 还会用对应 EXE 校验新 ZIP 的散列、解压结构和版本，不启动第二个实例。

## 数据与源码

- 对话会把问题、人设名字和描述、近期问答、本段摘要、相关旧消息、启用的自动记忆、固定记忆和工具结果发往当前模型；每次工具返回都可能增加模型请求。每轮至多一张游戏截图、一次网页搜索。截图只取选定窗口。通用游戏保留完整画面；只有魔兽模式默认遮住左下角宽 36%、高 30% 的聊天区。看图前可先预览，确认画面中没有敏感信息。魔兽手动看图规划独立于对话权限。
- 搜索服务收到模型生成的关键词，魔兽图鉴收到游戏词条、职业等参数。麦克风原声留在本机；云语音会收到待朗读文本。账号、密钥、语音配置、人设、对话历史和固定记忆在 `%LOCALAPPDATA%\StarTrail` 用当前 Windows 用户 DPAPI 加密，换机请重新配置。
- [通用模块](Core/GameModule.cs) · [工具调度](Core/GameAgent.cs) · [魔兽模块](Modules/WoW) · [模型、联网与更新](Infrastructure) · [桌面入口](Windows.cs) · [本地化](en.json) · [依赖](NOTICE.txt) · [许可证](Licenses)
