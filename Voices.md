# 星径 · 换声音

语音陪伴 → 声音与节奏。上方下拉框选的是**动态音色**，可以读任意聊天回答以及升级向导。管理语音包里的**事件音频**只用于特定时刻，比如升级时的一句祝贺。两者可搭配使用。

## 晴音 · 默认本机音色

完整包在首次升级后优先使用「MeloTTS / 晴音」。可以在陪伴面板手动切回其他音色，下次打开沿用手选结果。未附 MeloTTS 的小包优先使用可用的 Kokoro 或 Windows 音色。

朗读时，陪伴面板保留文字，悬浮窗在音频开始播放时才显示正式回复。所有本机合成音色均一次提交整条回复，生成单个 WAV 后连续播放。关闭朗读时字幕立即出现；播放失败仍可看文字。输入设备测试不预热语音合成。

## Kokoro · 本机合成

完整便携版解压后，在右侧音色列表选择「Kokoro / 晚晴」并点「试听」。还有小满、知夏、拾月、远山、阿川，共四个女声和两个男声。试听使用随包生成的 Samples 音频，实际聊天在本机整段合成，空闲约两分钟后释放模型。

采用 [Kokoro v1.1 中文 INT8](https://k2-fsa.github.io/sherpa/onnx/tts/all/Chinese-English/kokoro-multi-lang-v1_1.html)，两个 CPU 推理线程，不用 CUDA，不上传文字。游戏专名、多音字或坐标可能读错，以字幕为准。

## MeloTTS · 免费本机女声

语音陪伴 → 音色下拉框 → **MeloTTS / 晴音**。这个选择停用豆包合成，保留原密钥。完整版采用 [MeloTTS-Chinese](https://huggingface.co/myshell-ai/MeloTTS-Chinese) 的 FP32 模型，可中英混读，英文发音取决于词表。根据逻辑处理器数量使用 2～4 个 CPU 推理线程，不使用独显。与 Kokoro 共用一个模型位置，切换引擎时释放旧模型。试听为随包生成的例句，实际开麦或等待 AI 回复时提前加载模型。兼容 1.5 旧版 INT8 目录；为使用新模型，建议直接解压完整新版。聊天的 ChatGPT 订阅用量与语音合成无关。

## 豆包语音 · 两种版本独立选择，均按云服务计费

1. 在 [火山引擎语音控制台](https://console.volcengine.com/speech/) 检查当前项目是否开通了目标版本，使用[豆包语音专用 API Key](https://docs.volcengine.com/docs/doubao-voice/api-key-usage?lang=zh)，不是方舟大模型 Key 或旧版 AppID。
2. 语音陪伴 → 豆包语音 → 合成模型 → 选音色 → 保存并选用。已有密钥可留空，填写新值会替换两个版本共用的本机密钥。保存不发起合成。也可直接用陪伴面板的下拉框切换带版本号的音色。
   - [2.0](https://docs.volcengine.com/docs/doubao-voice/unidirectional-streaming-text-to-speech-http?lang=zh)：Vivi、团子、邻家女孩、清新女声、深夜播客、磁性解说男声。使用 openspeech.bytedance.com。
   - [3.0](https://docs.volcengine.com/docs/doubao-voice/seed-tts-3-0-http-streaming?lang=zh)：团子、知性女声、暖阳女声、活力小满、深夜播客、小天、云舟、擎苍。使用 voice.cn-beijing.volces.com。同名音色按所选版本调用，错误时不自动切换到另一个收费模型。
3. 若勾选「仅聊天回复用豆包」，对话回复与豆包试听使用云合成，路线与主动搭话优先使用已有事件录音或默认本机音色。未勾选时，所选音色也用于路线和主动搭话。给云服务的是待朗读文字，可能包含个人信息，不含 ChatGPT 凭证、截图或麦克风录音。已识别的本机记忆命令使用本机音色。试听失败不播放替代音；普通朗读出错时仍会尝试本机音色。
4. 费用参考[官方计费说明](https://docs.volcengine.com/docs/doubao-voice/billing-instructions?lang=zh)。两个版本的汉字计数方式不同。切回 MeloTTS、Kokoro 或 Windows 即停用豆包；「豆包语音 → 移除密钥」删除当前 Windows 用户的加密配置。请勿分享密钥。

### 试听报错

若看到「豆包 HTTP 403」，先在豆包语音新版控制台的「开通管理」核对 API Key 所属项目的所选 2.0 或 3.0 合成服务和音色权限，再确认使用的是该项目「API Key 管理」里的密钥。仅开通方舟大模型或语音识别不是同一项服务。详见[控制台 FAQ](https://docs.volcengine.com/docs/doubao-voice/console-usage-faq?lang=zh)。若提示网页拦截，请检查网络或代理。向客服反馈时可提供请求时间、音色、错误码及界面显示的诊断 ID，无需分享密钥。

## 4060 笔记本推荐

1.6.0 便携版推荐在语音陪伴左下角选择 SenseVoice 中文增强。它使用本机 CPU，不调用独显做语音推理。第一次说话需加载模型，空闲两分钟后释放。麦克风可选择 Windows 默认输入或具体设备。按「测麦克风」，用正常音量说「星径，我现在多少级了」然后停顿；如果房间噪声较大也可点「说完了」。测试只显示本地听写，不调用模型。电平是应用内的相对强度，不是系统音量。切换耳机后请刷新列表。Windows 普通听写把握较低时会留给你核对，已有草稿不会被覆盖。

1. 优先试听 MeloTTS 或 Kokoro，需要最低延迟可改用 Windows 中文语音。音色与听写独立，切换音色不影响 SenseVoice 识别。星径的语音模块默认不加载 GPU 推理模型。
2. 找不到音色或听写失败：Windows 设置 → 时间和语言 → 语言和区域 → 中文（简体，中国）→ 语言选项，安装可用的「语音」「文字转语音」组件，重启星径。检查系统默认输入设备以及隐私和安全性 → 麦克风 → 允许桌面应用访问。只有系统级语音而缺少桌面普通话识别器时仍可使用打字和朗读。
3. 跟随使用原来的 4 秒局部采样。需要轻量陪伴时开「主动陪聊」，先保持「用订阅即兴搭话」关闭。不要在同一台游戏笔记本上常驻大型语音模型。独立服务的性能开销由服务配置决定。

## 一、替换事件音效

开启「主动陪聊」和「朗读回复」。管理语音包 → 选事件 → 选音频 → 试听。支持 WAV（建议 PCM 16 位）、MP3、OGG Vorbis，不包括 Ogg Opus。每段最长 30 秒、最大 12 MiB。可从已解压的游戏语音包中选择单个文件。只读音频，不运行语音包里的插件或脚本。选「恢复合成语音」可取消单个绑定。

批量换包：点「切换整包文件夹」，程序只在所选目录第一层按下表匹配文件名，扩展名优先 WAV、MP3、OGG。例：升级.ogg 和 revive.wav 可以放在一起。确认后，未匹配的项目恢复合成语音。不同游戏插件的文件名不统一；未匹配的请手动选。

|事件|文件名（不含扩展名）|
|---|---|
|升级|level、levelup、ding、升级|
|复活|revive、resurrect、复活|
|任务可交|quest、questcomplete、任务完成、任务可交|
|组队|party、group、组队|
|换区|zone、area、换区|
|休息提醒|break、rest、休息、休息提醒|

播放的是用户选定的录音，屏幕显示同一事件的文字提示，二者不一定逐字相同。若文件失效会尝试用合成语音代替。

## 二、Piper 动态音色（可选）

1. 准备可信的 Windows Piper CLI，保留其依赖和数据目录，要求支持标准输入的 UTF-8 文字和参数 -m 模型路径 -f 输出文件。参见 [Piper CLI](https://github.com/OHF-Voice/piper1-gpl/blob/main/docs/CLI.md)。
2. 单独下载适用的 **Piper** 中文模型和配套配置，放在同一文件夹。例如 [中文 huayan medium 文件目录](https://huggingface.co/rhasspy/piper-voices/tree/main/zh/zh_CN/huayan/medium) 中的 zh_CN-huayan-medium.onnx 和 zh_CN-huayan-medium.onnx.json。普通 ONNX 文件和其他架构的模型不通用。
3. 语音陪伴 → 管理语音包 → 选择引擎，确认 piper.exe 路径，再点添加模型，选 .onnx 即可。此后每次播放才启动该程序，未添加 CUDA 参数；按需加载较省常驻内存，首字可能稍慢。引擎较老时优先使用英文路径。生成的临时 WAV 播放前读入内存，随后尝试清理。

## 三、GPT-SoVITS（可选，有现成的本机服务再用）

1. 使用 [GPT-SoVITS 的 api_v2.py](https://github.com/RVC-Boss/GPT-SoVITS/blob/main/api_v2.py) 启动本机服务，先在服务端选好模型权重。星径不直接加载 .pth、.ckpt 或 .safetensors 文件。
2. 管理语音包 → GPT-SoVITS。默认 9880 端口，选择参考音频（建议 WAV），选择音频对应的语言，填入原文后保存。多个音色可用不同参考文件区分。
3. 播放时只向本机 127.0.0.1 的 /tts 提交朗读文字、参考文件路径及参考文字和语言，请求非流式 WAV。不会把订阅凭证交给语音服务。外部服务的模型、日志和资源占用由你启动的服务决定。

## 迁移或卸载

完整版包含 SenseVoice、Kokoro、MeloTTS 和七段合成试听。外部 Piper、GPT-SoVITS 模型或个人录音需自行准备，移除音色只删配置，不动原文件。另一台电脑解压完整版即可使用本机音色；自选文件需要重新指定，豆包需单独配置。
