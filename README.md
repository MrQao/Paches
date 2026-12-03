# Patches: AI-Driven Virtual Companion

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
