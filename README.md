# Paches — AI 虚拟伙伴

Paches 是一个结合自然语言、长期记忆与空间行动的 AI 虚拟伙伴原型。玩家可以与蓝色猫灵说话、触摸互动、投递食物或玩具；角色结合人格、持续情绪、过往经历与当前场景能力，生成台词、表情和行动。

项目最初面向 **Meta Quest 3**，当前也提供 **Windows 桌面键鼠模式**。主工程为 **`VirtualBuddy`**，使用 **Unity 2022.3.11f1**。当前方案为 Unity + 本地 Python 服务 + DeepSeek / LangChain + faster-whisper + Piper。

## 项目与作品集资料

- [作品集项目全稿（Word）](docs/Paches_作品集项目全稿.docx)：项目定位、交互流程、系统架构、设计取舍、验证证据与展示建议。
- [作品集项目全稿（纯文本）](docs/Paches_作品集项目全稿.txt)：便于跨电脑编辑，附换机清单、运行恢复和排错步骤。
- [本地服务完整说明](local-service/README.md)：模型下载、配置、Quest 联机、记忆设计与验证方式。
- 原始设计思路已摘录到作品集全稿；其中的收集、缩放支线等早期设想不等于当前已实现功能。

作品集全稿为素材初稿，尚需补充录屏、项目周期、贡献归属与设备实测。Word 已检查内容完整性，尚未完成逐页渲染排版检查。

## 当前核心能力

- **语言与行动统一**：LangChain 要求 DeepSeek 单轮调用一次 `respond`，同时返回台词、情绪、语音风格、用户话语总结、交流意图、动作与可选目的地。服务验证参数，Unity 再检查现场对象、路径和优先级。
- **本地语音**：faster-whisper 中文原文识别，Piper 中文播音；支持按键录音、单独呼名、录音打断、顺序队列、取消与超时。
- **流式反馈**：SSE 增量台词与分句合成提前播音；完整工具响应通过校验后才执行动作与保存长期记忆。
- **长期记忆**：跨场景与重启保存人格、情绪、称呼、近期对话，以及每轮用户原话和模型总结；使用句子块与完整父块检索，支持部分日期和活动索引。
- **自主节奏**：游荡、歇息与交流状态协作，优先级调度处理自主行为、关注、对话、物理互动和用户指令之间的抢占。
- **场景互动**：桌面／VR 输入、食物与玩具互动、平滑面向玩家、表情动画和角色头部附近的 3D 播音。
- **双路检索**：Unity 检索玩家经历，Python 服务通过 BM25 / SQLite 检索趣味与温柔表达素材，两路保留独立诊断。

## 系统架构

```text
玩家语音 / 文字 / 触摸 / 物件
                 ↓
Unity：输入、场景能力、人格情绪、近期上下文、个人经历检索
                 ↓
本机或局域网 Python 服务
  ├─ faster-whisper：本地语音识别
  ├─ 表达素材检索 → LangChain / DeepSeek：统一回应计划
  └─ Piper：本地语音合成
                 ↓
Unity：计划校验、行为调度、导航、表情动画、3D 播音、记忆保存
```

语音识别与合成在服务电脑上完成，**对话仍调用 DeepSeek 云端**。识别文本、相关历史和提交的记忆会发送给 DeepSeek。Quest 通过局域网连接电脑，不在头显内运行 Whisper 或 Piper。

## 快速开始

使用 Unity Hub，以 **2022.3.11f1** 打开 `VirtualBuddy`，等待包与资源导入。默认流程为 `GameStart → MenuRoom → CommonScene`。初始房间保留 VR 输入；聚焦 Game 窗口后按 **F5**，或选择 **Paches → 运行主房间（键鼠）**，进入桌面模式。

本地服务需要 Python **3.10+**，建议 3.11。以下命令均从仓库根目录执行：

```powershell
python -m venv local-service/.venv
./local-service/.venv/Scripts/python.exe -m pip install -r local-service/requirements.txt
Copy-Item local-service/.env.example local-service/.env
```

在 `.env` 填写自己的 `DEEPSEEK_API_KEY`，检查 `DEEPSEEK_MODEL` 是否为账号可用模型。示例值与代码回退值可能不同，以实际配置为准。真实密钥不要放入 Unity Inspector、场景、Prefab 或 Git。

```powershell
./local-service/start.ps1 -DownloadModel
./local-service/start.ps1 -DownloadVoice
./local-service/start.ps1
```

默认 Whisper 为 `small`、CPU `int8`，Piper 为 `zh_CN-huayan-medium`。首次需联网下载，正常启动只读本地模型。脚本兼容标准 venv 与 `.venv/python.exe` 形式的 Conda prefix 环境。

默认地址为 `http://127.0.0.1:8765`。Esc 设置可保存服务地址、访问令牌、语言、字幕、唤醒开关和记忆检索阈值。Windows 编辑器可启动默认本机服务；独立客户端、Quest 和自定义地址仍需手动启动。

Quest 联机时，在 `.env` 设置随机 `PACHES_SERVICE_TOKEN`，执行 `./local-service/start.ps1 -BindAddress 0.0.0.0`，客户端填写电脑真实局域网 IP 和相同令牌。两端需在同一局域网，按需允许端口通过防火墙。Quest 的 `127.0.0.1` 指向头显自身。完整部署见[本地服务说明](local-service/README.md)。

## 操作速查

| 操作 | 功能 |
| --- | --- |
| F5 | 初始房间选择键鼠并进入主房间 |
| WASD / Shift | 移动 / 加速 |
| 鼠标 | 调整视角 |
| 按住 V，松开结束 | 录音、识别并发送 |
| Quest 右手 A 按住 / 松开 | 开始 / 结束录音 |
| B | 打开或关闭物品菜单 |
| E / 鼠标左键 | 拿起、放下 / 投掷物件 |
| Tab | 手动开关对话与决策调试窗 |
| Esc | 关闭当前窗口；否则开关设置 |
| F8 | 保存桌面输入诊断 |

普通语音交流不自动弹出调试窗口。窗口打开时暂停玩家移动与视角输入，角色行为继续。

## 目录导航

| 路径 | 用途 |
| --- | --- |
| `VirtualBuddy/` | 当前 Unity 主工程 |
| `VirtualBuddy/Assets/Scripts/` | 输入、对话、记忆、表现、导航与调度 |
| `VirtualBuddy/Assets/Editor/` | 编辑器入口与验证工具 |
| `local-service/` | 语音、对话网关、LangChain、检索与测试 |
| `local-service/data/` | 表达语料、检索评估样本与基准 |
| `docs/` | 作品集全稿、换机交接与文档生成脚本 |
| `patches/` | 另一套 Unity 工程，包含较早的 UI 与场景资料 |
| `AndroidPlugin/` | 历史 Android／语音相关资料 |
| `Prompt.txt` | 角色人格与表达原则 |

## 验证与边界

```powershell
./local-service/.venv/Scripts/python.exe -m unittest discover -s local-service -p "test*.py"
Invoke-RestMethod http://127.0.0.1:8765/health
```

Conda prefix 环境将解释器改为 `./local-service/.venv/python.exe`；启用令牌时健康检查需附 Bearer 认证。测试使用模拟模型与云端接口，不消耗 DeepSeek 额度。

2026-12-03 文档整理时，**41 项服务测试全部通过**。历史日志有 Unity 逻辑、播放模式、模拟管线与真实链路的通过记录；本次文档整理未重跑 Unity 或 Quest 真机。换机后需要重新验证完整交互。

记忆检索在 24 个人工样本的初始校准中，阈值 0.45 得到 precision≈0.923、recall=1、F1=0.96。这是小型词法检索基准，不能当作真实用户记忆准确率或泛化证明。

- 唤醒与打断采用音量门限，不具备完整回声消除；外放可能自打断，需继续实测麦克风与噪声环境。
- Piper 风格主要调整语速和音量，不等于自然情感韵律。
- 日期／活动解析使用有限规则，词法检索可能漏掉同义表达，模型总结也可能出错。
- 尚无系统用户研究、统一延迟报告或已验证的陪伴／疗愈效果。

## 换电脑继续开发

获取本仓库最新 `main` 后，另行处理 Git 忽略的内容：

1. **配置**：私密迁移 `local-service/.env`，或从示例重新创建。
2. **模型**：复制 `local-service/models/` 或重新下载；更新自定义绝对路径。
3. **环境**：在新电脑重建 `.venv`，不要依赖直接复制旧环境。
4. **玩家数据**：备份实际 `Application.persistentDataPath` 内的 `companion-memory.json`、`.bak` 和 `companion-settings.json`。Quest 与桌面分别存储。

Unity 的 `Assets`、`Packages`、`ProjectSettings` 和资源 `.meta` 文件需完整保留；`Library`、`Temp` 等缓存可重新生成。完整清单与恢复步骤见[全稿附录](docs/Paches_作品集项目全稿.txt)。

## 早期方案记录

以下英文介绍保留为历史背景。当前实现与验证边界以上方说明为准；旧的 GPT、Wit、ElevenLabs 相关类名为兼容资源而保留，当前关键行为实现是优先级调度、活动状态策略与 NavMesh 协作。

## 🤖 Overview
An immersive VR companion project for Meta Quest 3 that explores the synergy between LLMs (GPT) and game logic. The project defines a character with dynamic personality shifts between "Companionship" and "Self-Entertainment" modes.

## 🛠 Key Responsibilities & Features
* **Multimodal Interaction Framework**: Built the voice-to-action and physical interaction modules, enabling users to converse with the character or engage in physical games like "Catch".
* **Behavior-Sentiment Mapping**: Developed a middleware to map GPT-generated prompts and emotional cues to specific in-game character animations and behaviors.
* **Autonomous Navigation & Agency**: Implemented a NavMesh-based autonomous behavior tree, allowing the character to proactively interact with the environment based on its current state.
* **Prompt-Logic Integration**: Designed a robust logic framework to translate natural language prompts into deterministic semantic mappings for character responses.

## 🧠 Engineering Insights 
* **Decoupling AI & Presentation**: Followed a modular approach to separate the LLM response handling from the character's animation controller, ensuring the game loop remains responsive regardless of API latency.
* **Agent Personality Design**: Used structured Prompt Engineering to define core character traits, ensuring consistent behavior across diverse user interaction scenarios.


## 本地语音与 DeepSeek 改造

主工程 `VirtualBuddy` 已加入桌面键鼠模式：WASD 移动、鼠标视角、Tab / Esc 调试辅助、B 物品菜单、按住 V 录音，以及食物/玩具的拾取投掷。本地 faster-whisper 服务替代原有语音识别；对话通过本地网关调用 DeepSeek，服务商密钥不进入 Unity 客户端。原 README 上方的 GPT 描述为早期方案。

部署、模型下载、Quest 局域网连接与验证命令见 [本地服务说明](local-service/README.md)。


补充改造：Piper 本地中文播音替代 ElevenLabs；加入跨场景与重启记忆、人格和情绪、支持优先级与取消的行为调度，以及对话时平滑面向玩家。部署与验证方式见 [本地服务说明](local-service/README.md)。

当前对话已切换为 LangChain 工具调用，统一协调台词、语音风格、持续情绪、原有表情动作和实际导航点；普通语音对话不弹调试窗，默认中文原文识别，声音来自角色身上的 3D 音源。
