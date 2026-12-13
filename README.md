# 星径 StarTrail

**简体中文** · [English](README.en.md) · [使用手册](docs/guide-zh-CN.md) · [语音设置](Voices.md)

《魔兽世界：无限》的 Windows 桌面向导。游戏插件把等级、坐标和任务进度显示成一小条彩色像素，星径在本机解码，按需规划接下来的任务。你也可以开麦问一件装备的出处，或让星径结合等级、职业和玩法推荐天赋。**只显示建议，不代替玩家操作游戏。**

## 下载 v1.6.1 · Windows x64

| 选择版本 | 适合谁 |
| --- | --- |
| **[下载完整便携版 ZIP](https://github.com/figcoco/StarTrail/releases/download/v1.6.1/StarTrail-1.6.1-Portable-win-x64.zip)**（推荐，约 500 MiB） | 首次使用或换电脑。内置 .NET 运行时、SenseVoice 中文听写和 MeloTTS、Kokoro 本机语音 |
| [下载轻量版 ZIP](https://github.com/figcoco/StarTrail/releases/download/v1.6.1/StarTrail-1.6.1-win-x64.zip)（约 16 MiB） | 已安装 [.NET 9 桌面运行时 x64](https://dotnet.microsoft.com/download/dotnet/9.0)。使用 Windows 中文语音组件，不含离线语音模型包 |

两个版本都包含游戏插件。下载后**完整解压**，打开 `StarTrail.exe`。已有 1.2.1 版状态插件可继续使用。[更新说明与 SHA-256 校验值](https://github.com/figcoco/StarTrail/releases/tag/v1.6.1)

![星径主面板：西部荒野三步演示路线](docs/images/dashboard.png)

## 先试一下

1. 启动 `StarTrail.exe`，点 **演示悬浮窗**。演示不需要游戏、账号或模型。右上角 **English / 简体中文** 可切换语言。确认后面板重开，本轮聊天清空，语言选择和已保存的设置、记忆保留。
2. 点 **安装星径状态**，选择 `_forever_` 或 `_forever_\Interface\AddOns`，重启游戏并启用插件。也可以手动复制 [StarTrailState](StarTrailState) 目录。已有 1.2.1 插件可直接沿用，使用 `/ststate pos 0 0` 把数据条贴到左下角。
3. 使用窗口或无边框模式，选择魔兽窗口并开始跟随。游戏在前台时，约每 4 秒处理一次左下角 480 × 110 区域。每次跟随读取都在本机完成，不会逐帧提交给模型。
4. 需要 AI 时，点 **Continue with ChatGPT**，在浏览器登录并选择可用模型。以账号实际返回的权限和用量为准。**自动判断**和**订阅即兴搭话**默认开启，想只在提问时使用套餐可分别关闭。
5. 在 **语音陪伴** 里打字，或先点 **测麦克风** 做本机测试。便携版默认使用本机 SenseVoice 中文听写和 MeloTTS 晴音；界面语言不会更换听写模型或翻译游戏内名词。启动时不会开麦。

| 快捷键 | 游戏前台时的操作 |
| --- | --- |
| `Ctrl + Alt + V` | 开始语音对话，再按取消。连续模式最多 6 轮 |
| `Ctrl + Alt + R` | 根据最新状态文字规划 |
| `Ctrl + Alt + G` | 发送所选游戏窗口的单次截图进行分析 |
| `Ctrl + Alt + H` | 显示或隐藏悬浮窗，不停止跟随 |

![星径悬浮窗示例](docs/images/overlay.png)

## 麦克风与音量

在 **语音陪伴** 里选择输入设备，点 **测麦克风** 看电平和本机听写结果。底部滑块即时生效，设置自动保存，既不调 Windows 总音量，也不调游戏音量。

- **麦克风增益 0–300%**：100% 为原始输入。声音小可先试 125%，听到破音就调低。拖到 0% 会关麦，快捷键也不会重新开麦。
- **自动增益**：默认开启，在听写前放大偏轻的声音。需要纯手动控制时关闭。
- **播放音量 0–100%**：控制回复、路线、事件音和试听。0% 时保留字幕，新的朗读请求跳过合成。**还原** 将两项恢复到 100%，开启自动增益，保留所选设备和音色。

## 查装备和天赋

在 **语音陪伴 → 查图鉴** 打开查询。试问「旋风之斧的属性是什么，怎么拿？」「我的战士主要单人练级，按现在的等级，武器系下一步点什么？」或者「对比这两件装备，哪件更适合我？」

![装备查询、可点击的来源和语音选项，示例对话](docs/images/companion.png)

| 工具 | 何时使用 |
| --- | --- |
| `read_game_state` | 读所选游戏窗口的状态条。角色等级和职业可用于个性化推荐，但状态条不包含已穿装备和已点天赋 |
| `capture_game_window` | 需要看装备提示框、天赋面板等画面时，最多一张。默认遮挡左下聊天区，其他区域依然可见 |
| `search_wow` | 向[无限图鉴](https://wuxianwow.com/ai)按名称或 ID 查装备、任务、配方、NPC、副本、地图。明确匹配时再取详情，重名时保留候选 |
| `lookup_talents` | 查职业天赋树、当前等级可用点数、解锁门槛和前置。告诉星径玩法和当前加点，或打开天赋页请它看图 |

图鉴是非官方资料源。点击对话中的链接核对[装备](https://wuxianwow.com/item/6975)或[天赋](https://wuxianwow.com/talents/1)。模型只在你发起的对话中按需调用图鉴，每轮最多两次查询工具，单次搜索可能包含检索和取详情两个请求。主动陪聊和自动规划不会使用这些工具。图示来自测试模式，使用示例数据，不是实机角色记录。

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

输出在 `artifacts\`。轻量版需要目标电脑安装 .NET 9 Desktop Runtime；`-Portable` 连同运行时、SenseVoice、MeloTTS、Kokoro 和试听样本一起打包。首次打包会下载并校验模型，缓存保存在 `obj\`。请完整解压后启动，别单独复制 EXE。语音推理使用 CPU，豆包 2.0 / 3.0 另需火山引擎语音密钥，按服务商规则计费。

### 可选验证

在有交互式桌面的 Windows 上，用 Python 3.12 x64 安装测试依赖。`-Verify` 运行 Lua 5.1 模拟游戏测试和桌面自检，并在 `obj\` 生成测试截图与 `verify.log`。有 FFmpeg 时额外测试音频格式。

```powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-test.txt
powershell -NoProfile -ExecutionPolicy Bypass -File .\release.ps1 -Verify -Python .\.venv\Scripts\python.exe
```

- 完整语音自检：再加 `-Portable -SpeechChecks`，需要系统中文语音。生成试听样本会花一些时间。
- 图鉴联网测试（独立、可选）：在仓库根目录执行 `dotnet run -c Release -- --verify-db`。只查询示例装备和 33 级战士天赋，结果在 `obj\lookup.log`，不使用 ChatGPT 或个人角色信息。

## 数据与依赖

- 向导和对话会按功能把问题、状态文字、近期上下文、启用的相关记忆、工具结果或获准的游戏截图提交给模型。每次工具返回后需要继续请求模型。关掉对话看图不影响手动看图快捷键。
- 图鉴请求仅包含工具查询字段（游戏名词、类别、ID、职业、等级、天赋系等），由桌面端调用 `wuxianwow.com`。麦克风原声不发送给模型。选择云端语音时，待朗读的文字交给语音服务。
- 账号凭证、语音配置和记忆保存在 `%LOCALAPPDATA%\StarTrail`，由当前 Windows 用户加密。换电脑请重新登录。仓库不包含账号、录音、模型权重或第三方数据库副本。
- 入口见 [Windows.cs](Windows.cs)，工具调度见 [GameAgent.cs](GameAgent.cs)，图鉴适配见 [WowDatabase.cs](WowDatabase.cs)，英文本地化见 [en.json](en.json)。第三方组件与来源见 [NOTICE.txt](NOTICE.txt) 和 [Licenses](Licenses)。
