# 本地语音识别与 DeepSeek 服务

## 趣味与温柔对话 RAG

两路检索独立执行：Unity 从玩家本地记忆表检索个人经历（阈值/日期、句子命中及父块）；服务从语录 SQLite 库检索趣味/温柔素材（BM25、情绪筛选与主题去重）。Unity Console 分别输出 `[RAG][记忆]` 与 `[RAG][语录]`，展示真正进入本轮模型上下文的内容；无命中显示空集合。记忆日志在发送前打印，语录诊断随成功回复返回后打印，服务终端也会打印语录结果。语录日志含 ID、正文、类型、来源 ID 和 BM25 得分；该分数不能与记忆的 0–1 分数直接比较。“有效”指通过检索筛选并已提交模型，不保证模型最终采用。诊断不写入对话记忆。更新服务代码后需重启已经运行的服务。

每轮对话在 `companion_chain.py` 调用模型之前，先用玩家最后一句话检索 `data/dialogue.json`。当前包含 86 条素材：80 条原创（40 条梦话式荒诞、40 条温柔回应）、5 条网络短摘录和 1 条用户示例。网络素材覆盖公开投稿评论及报道/博客转述的评论；来源 URL、采集日期、原文/原创类别记录在 JSON 中，未独立核实的评论热度不会标成已验证高赞。

“天马行空”的目标是一本正经的伪逻辑、概念错位和梦境因果，例如：**按照枕头交通法，侧睡需要打转向灯，否则梦里的公交车不知道在哪只耳朵停。** 素材仅用于启发，模型结合玩家话题、人格、情绪及历史重写，不直接随机拼句。

`dialogue_rag.py` 使用本地 SQLite 数据库与中文双字切分的 BM25 词法检索，不需要下载 embedding 模型，也不额外调用云端检索。首次请求自动建立 `cache/dialogue.sqlite3`，编辑 JSON 后下次请求自动重建。数据库不保存玩家输入。每轮最多取四个不同主题，最近逐字使用过的素材会排除；改写后的重复由生成提示约束，不能保证完全消除。没有相关结果时不强塞素材；检索不可用时继续普通对话。

检测到难过/疲惫等词时优先温柔素材，明确严肃求助词跳过趣味检索。这里只是关键词启发式，不能完整理解否定、反讽或所有情绪；最终自然度仍需要真实对话体验验证。回复仍通过原有 `respond` 工具校验，不改变 Unity 台词/动作协议。联网搜索是本次整理流程，运行时不会自动抓取评论。

新增语料时保持唯一 `id`，填写 `text`、`tone`（`surreal` 或 `gentle`）、`topic`、`tags`、`source_id` 和 `kind`；网络内容应保留出处与上下文，并明确是直接评论还是二手转述。原创不要标为网络热评。

验证：`local-service/.venv/python.exe -m unittest discover -s local-service -p "test*.py"`；标准 venv 将解释器路径改为 `.venv/Scripts/python.exe`。测试覆盖检索风格、情绪优先级、无匹配、去重、语料更新、故障降级与真正进入 LangChain 的参考消息，不消耗云端 API 额度。

## 运行方式

语音误识别防护：服务端在加载识别模型前拦截数字静音及峰值不超过 32/32768 的极低电平录音，其余录音继续使用 VAD 和识别置信度过滤。对完整的“关注、点赞、订阅”等组合套话按句过滤，保留同段中的其他句子及否定、讨论用语；Unity 收到空结果时保留上一次有效识别。该规则也会过滤真正单独说出的同样套话，且无法恢复已被模型错认的原话；噪声和麦克风效果仍需实测。修改后重启本地服务，并让 Unity 重新编译脚本。

Unity → 本机/局域网服务 → faster-whisper 本地识别 / DeepSeek 云端对话 / Piper 本地中文播音。

识别与合成都在运行服务的电脑完成，不使用云端语音服务；识别后的文字、对话历史和显式记忆会提交给 DeepSeek。Quest 连接同一局域网电脑，并非在头显内运行模型。当前使用按键录音，旧语音服务和 ElevenLabs 已停用。

## 安装与启动（Windows PowerShell）

需要 Python 3.10 或更新版本。所有命令从仓库根目录运行。

```powershell
python -m venv local-service/.venv
./local-service/.venv/Scripts/python.exe -m pip install -r local-service/requirements.txt
Copy-Item local-service/.env.example local-service/.env
```

在 `.env` 填写自己的 `DEEPSEEK_API_KEY`；不要将密钥放进 Unity Inspector、场景、Prefab 或聊天中。`DEEPSEEK_MODEL` 默认使用 `deepseek-chat`（本机已配置值优先），可按账号权限修改。

首次联网下载模型，然后正常启动；模型缓存在 `local-service/models/`，正常启动使用 `local_files_only=True`，不会自动下载模型。

```powershell
./local-service/start.ps1 -DownloadModel
./local-service/start.ps1 -DownloadVoice
./local-service/start.ps1
```

启动脚本同时兼容标准 venv 和 Conda prefix 环境。若本机 Python 太旧，也可使用：

```powershell
conda create --prefix ./local-service/.venv python=3.11 pip -y
./local-service/.venv/python.exe -m pip install -r local-service/requirements.txt
```

默认模型 `small`，CPU 使用 `int8`。可通过 `-Model base` 减少资源占用，或使用 `-Device cuda -ComputeType float16`（需安装与 CTranslate2 兼容的 NVIDIA 驱动及 CUDA/cuDNN 运行库）。自定义模型也支持传入本地 CTranslate2 模型目录；下载和启动时应使用同一模型参数。

播音使用 Piper 的 `zh_CN-huayan-medium` 中文模型，无需 TTS 密钥。模型位于 `local-service/models/piper/`，运行时只从本地加载。可在 `.env` 设置 `PIPER_MODEL` 指向另一份 Piper ONNX 模型及同名 `.onnx.json` 配置。旧 `ELEVENLABS_*` 变量不再使用。模型许可见其官方 MODEL_CARD。

## Unity 与键鼠操作

使用 Unity **2022.3.11f1** 打开 `VirtualBuddy`，保留现有启动流程 `GameStart → MenuRoom → CommonScene`。也可以直接运行 `CommonScene`。运行时自动接入主场景已有的对话与导航组件。

初始房间（GameStart/MenuRoom）默认保留 VR 输入和原手部界面。先聚焦 Game 窗口，按 **F5** 切换为键鼠并进入主房间；也可点击画面下方的 F5 按钮。Unity 未播放时，F5 或顶部 **Paches → 运行主房间（键鼠）** 会从初始房间开始并自动选择键鼠。F6 入口已取消。

两种模式在场景切换后保持选择。VR 不创建键鼠玩家、不改动原手部菜单；键鼠禁用旧手柄输入，B 打开原物品/食物/设置菜单，窗口固定在相机上。进入主房间时显示相机提示窗，可翻页或关闭；打开窗口时鼠标释放，关闭后恢复移动和视角。

切换到其他窗口只释放鼠标，不再自动弹出设置。Esc 用于主动打开/关闭菜单。若要排查输入，可在运行时按 F8 保存 `Library/CompanionValidation/desktop-input.json`，记录场景、控制器状态和实际输入帧数，不含密钥。

| 操作 | 功能 |
|---|---|
| WASD / Shift | 移动 / 加速 |
| 鼠标 | 调整视角 |
| Tab | 手动开关对话与决策调试窗口 |
| B | 打开或关闭原手部物品菜单的窗口版 |
| Esc | 关闭当前窗口；否则开关调试设置 |
| 按住 V，松开结束 | 录音并本地识别 |
| 对话窗口“语音输入 / 停止录音” | 鼠标操作录音 |
| 对话窗口“发送” | 发送文字或校正后的识别文本 |
| E / 鼠标左键 | 拿起、放下 / 投掷带 Rigidbody 和 Food/Toy 标签的物体 |
| Quest 右手 A 按住 / 松开 | 开始 / 结束录音，识别后直接发送 |

窗口打开时暂停玩家移动及视角输入，鼠标恢复可见；角色行为继续运行。录音最多 30 秒。开始录音会停止角色播音，减少声音回录。桌面和 VR 模式下，识别后直接进入顺序对话队列，不自动打开窗口。

对话窗口打开、录音、识别、等待回复和播音期间，Paches 会平滑朝向玩家，并跟随玩家位置变化。转向仅改变水平方向；不会随玩家高度俯仰。对话结束或关闭窗口后短暂保持关注，然后恢复导航或动作点的朝向。转向由同一组件管理，避免 NavMesh 和动作协程争抢旋转。

Esc 菜单可以保存服务地址和访问令牌；设置文件为 `Application.persistentDataPath/companion-settings.json`。首次启动会自动创建，格式参考 `settings.example.json`。默认地址 `http://127.0.0.1:8765`，默认中文 `zh`，`language` 可选 `auto`、`zh`、`en` 等。修改文件后重启应用；菜单保存的地址立即用于后续请求。

Windows 路径通常是 `%USERPROFILE%/AppData/LocalLow/<CompanyName>/<ProductName>/companion-settings.json`，以 Unity 当前 Player Settings 为准。直接打开主场景时，`desktopMode=true` 使用键鼠，桌面 PCVR 可设为 `false`；Quest 自动保留 VR 模式。

`desktopMode` 只作为直接打开主场景时的后备设置；初始房间始终默认 VR，按 F5 明确选择键鼠。

Unity Windows 编辑器会检查本机服务，发现默认 `127.0.0.1:8765` 未运行时，在后台启动本项目的 `local-service/start.ps1`，并在停止播放时关闭自己启动的进程。V 开始录音前先确认服务就绪；连接失败、访问令牌错误会显示具体提示，Esc 设置可重试。独立客户端、Quest 和自定义服务地址仍需在服务电脑手动启动服务。

## Quest 连接电脑

在服务端 `.env` 设置一个随机的 `PACHES_SERVICE_TOKEN`，然后启动：

```powershell
./local-service/start.ps1 -BindAddress 0.0.0.0
```

将 Quest 的设置文件中的 `serviceUrl` 改为电脑的局域网地址，例如 `http://192.168.1.20:8765`，`serviceToken` 与服务端一致。Quest 上的 `127.0.0.1` 指向头显自身，不是电脑。确认两台设备在同一局域网，并按需允许该端口通过电脑防火墙。应用目录通常为 `/sdcard/Android/data/<包名>/files/`，可以通过 adb 写入配置。

本地 HTTP 仅用于可信本机或局域网；项目已允许 Unity 和 Android 访问此服务。跨公网应使用可信证书的 HTTPS 反向代理，不要暴露原始 HTTP 端口。访问令牌不同于 DeepSeek 密钥，服务不会把模型密钥发给客户端。

## 验证与排错

```powershell
python -m unittest discover -s local-service -v
Invoke-RestMethod http://127.0.0.1:8765/health
```

如果启用了服务令牌，健康检查也需要 `Authorization: Bearer <服务令牌>`。`/health` 返回模型加载状态、DeepSeek 配置状态和 Piper 模型状态，不返回密钥。单元与 HTTP 测试模拟推理器及云端接口，不消耗 API 额度。`validate_local.py <PCM16 WAV 文件> --expected <期望词>` 可验证真实离线识别。

本机已安装独立 Python 3.11 环境，缓存 Whisper small 和 Piper 中文模型，并验证真实离线识别、中文合成及已配置 DeepSeek 的真实请求。`requirements.lock.txt` 记录依赖版本。麦克风硬件采集、Quest 真机和最终听感仍需对应设备验证。

- 模型不存在：先运行同一模型参数的 `-DownloadModel`，再正常启动。
- 无麦克风或权限被拒绝：检查系统隐私设置，Quest 首次需允许录音权限。
- 503：检查 DeepSeek 密钥或本地 Piper 模型；502：检查云端连接、模型名称、密钥额度。
- 429：等待当前请求结束，服务不并发执行多个 Whisper 推理。
- 角色不动：确认已烘焙 NavMesh、点位在可达区域，并配置对应动作点及 Animator。
- 旧脚本名 `GPTClient` 为保留场景及按钮绑定而存在，实际请求只经本地服务调用 DeepSeek。

Unity 检查入口：`CompanionValidation.Run`（序列化、动作校验、WAV 和场景接线）与 `CompanionValidation.RunPlayMode`（进入主场景检查自动接入、桌面相机、地面及窗口状态）。运行模式检查会退出验证用的 Unity 进程，应在独立批处理实例中执行。

## 设计边界

每次成功收到有效回复后，Unity 会在本机 `Application.persistentDataPath/companion-memory.json` 的 `turnMemories` 表追加一条记录：唯一 ID、UTC 时间、`userOriginal` 用户原话和 `aiSummary` 模型总结。这里是 JSON 中的结构化表，不是服务端 SQLite；Quest 的记录保存在头显本地。用户原话保留空白和换行，总结由同一次 DeepSeek `respond` 调用生成，通常一至两句、最多 600 字；不额外调用总结接口，不把模型生成的玩笑当作用户事实。旧文件会自动补上空表，旧轮次不会伪造 AI 总结。

该表跨场景和重启保存，不受近期十二轮历史窗口限制。一级块是一整轮用户原文与 AI 总结；原文、总结分别按中文句号、问号、感叹号、分号或换行拆成二级句子块，各自保留来源和父块 ID。原文中的空白和标点仍完整保留在父块。检索先匹配二级句子，按父块聚合去重，最多返回三个命中的句子及其完整父块；无达标结果返回空集，不再强行附加最近两条。近期六轮上下文仍由独立历史窗口提供。旧的整轮表会在加载时自动补建句子块。

个人经历另外建立日期索引：每轮保存 `recordedLocalDate`（游戏设备本地日期），句子块保存 `eventLocalDate` 与 `modality`。例如 2026-12-03 说“我昨天吃了苹果”，事件日期索引为 2026-12-02；“昨天干了什么”“昨天吃了什么”可以通过日期与活动筛选召回，返回命中句及完整原话和总结。2026-12-04 再问“昨天”不会误命中同一条；问“前天”或“2026-12-02”则仍能找回。日期活动匹配标记为 `date_activity`，其 score=1 表示规则匹配，不表示语义相似度或事实置信度。否定更正保留为否定证据；假设、提问和计划不计入普通已发生经历查询。模型必须结合父块和后来的明确更正回答，冲突不明时询问玩家。

日期理解目前为本地规则：支持今天、昨天、前天、大前天、明天、后天及完整年月日；不是完整时间语言解析器。活动和语气识别也是有限词表，不能覆盖所有经历、复杂反讽、同一句里的多个日期或隐含指代。“上周那个时候”等未支持说法仍可能无法召回；应继续增加真实个人经历样本。`CompanionValidation.Run` 已加入固定日期的苹果经历基准、跨日、绝对日期、假设/计划排除和否定更正测试。

检索评分是中文双字查询覆盖率（60%）与 Dice 重合度（40%）的加权值，包含英文单词匹配和常见口语填充词过滤；不是向量余弦相似度或概率，不保证同义表达召回。`data/memory-recall-evaluation.json` 保存 24 个人工标注正/负样本，包含共享话题但不能回答问题的难负例；`data/memory-recall-baseline.json` 保存 Unity 实际评分结果。六档阈值比较中，0.45 得到 precision≈0.923、recall=1、F1=0.96，故作为初始值；这只是小型校准集，不是泛化性能证明。后续应加入真实对话中脱敏且标注过的命中/误命中，重新评估。

Esc 菜单可调整并保存记忆检索阈值，设置字段为 `memoryRecallThreshold`，默认 0.45，越高越严格。`CompanionValidation.Run` 会重跑阈值比较，输出到 `Library/CompanionValidation/memory-recall-report.json`。记忆是可出错的背景数据，不能覆盖玩家当前指令；模型被要求结合完整父块理解否定、玩笑和纠正。长期表会随对话增长。

Esc → **清除对话记忆（原文与总结）** 会中断进行中的录音/回复、清空整张表及近期上下文，并用清空后的数据覆盖恢复备份；保留手动填写的称呼、笔记及人格。“清空对话记录”仅清近期窗口，长期表仍在；“重置全部记忆、人格与情绪”清除全部。存盘错误会显示在菜单中。请求失败、无效回复或在收到回复前取消时不会新增记录；已收到并保存的回复即使之后中止播音仍会保留。

对话默认提供最近六轮上下文，本地保留最近十二轮完整对话，跨场景及重启可恢复，并限制请求总长度。称呼、显式记忆、人格和情绪保存在 `Application.persistentDataPath/companion-memory.json`，采用临时文件与原子替换，保留 `.bak`，损坏时尝试恢复备份。

Esc 菜单可编辑称呼、希望记住的事、亲切程度、活跃程度和好奇程度。清空对话只删除最近对话；重置全部记忆会同时清除人格、显式记忆和情绪。角色不会自动将模型猜测保存成用户事实。本地记忆为明文，相关内容会随后续请求提交给 DeepSeek。

情绪包含平静、开心、好奇、低落、生气、害羞和亲昵，以及平滑变化的强度与活跃度。回复情绪受白名单限制，喂食与玩具互动也会更新状态；情绪随时间回到基线，离线期间也计算恢复。人格和情绪影响后续回复，活跃与好奇参数影响自主游走概率。表情组件通过 `PachesPresentation` 资源绑定原有中文表情材质，只替换识别出的脸部材质槽；物理互动优先于说话表情。导航仍为 NavMesh 与协程调度，没有引入完整行为树。

原仓库中泄露过的凭据已从当前脚本及序列化字段移除；旧 Git 历史仍可能包含它们，应在服务商后台轮换。

## 顺序、优先级与取消

- 对话按 FIFO 处理，等待当前轮播音与动作完成、失败或超时后再处理下一轮，等待队列最多三条。
- 连接故障、限流和标记为可重试的临时错误有限重试；证书、鉴权、坏 JSON 或截断回复不会反复自动重试。
- 行为优先级：用户指令 100 > 物理互动 60 > 关注玩家 40 > 对话动作 30 > 自主游走 0。高优先级抢占，同级 FIFO；等待队列最多八条，默认 20 秒过期。
- 默认寻路超时 30 秒、停滞检测 6 秒、动作最长 30 秒、动画退出最长 5 秒，另有整体执行期限。不可达目标会被拒绝，互动无法立即开始时不消耗食物或玩具。
- “停止回复”取消模型请求、排队回复、播音及对话动作；开始录音也会中断旧回复。“停止所有互动”进一步取消录音与全部角色行为。已取消的迟到响应不能覆盖回复或写入记忆。
- TTS 失败时文字和动作继续；当前轮失败不会阻塞下一轮。
- HTTPS 使用系统证书与主机名校验，服务商重定向被拒绝。Unity 只允许本机/私有局域网使用 HTTP，公网连接必须 HTTPS；局域网 HTTP 本身不加密。

## 完整链路验证

`CompanionValidation.Run` 检查序列化、调度优先级/取消/过期/容量、记忆恢复与清除、人格约束、情绪恢复及网络地址策略。`RunPlayMode` 检查菜单到主场景和键鼠窗口操作。

在已打开的 Unity 编辑器中，停止播放后按 F7（Paches → 验证模式、窗口与语音）可检查默认 VR → F5 键鼠、B 菜单、相机提示窗、自动启动语音服务与真实识别/对话/播音。使用独立测试记忆库和本地测试音频，不录制麦克风，发送的测试文本会消耗少量 DeepSeek 额度。结果保存在 `Library/CompanionValidation/mode-ui-voice.json`，结束时停止播放而不关闭编辑器。

```powershell
# 真实 Whisper + 本地聊天/播音测试替身，注入重试、坏响应、取消、超时
./local-service/.venv/python.exe local-service/run_unity_validation.py
# 真实 Whisper + 已配置的 DeepSeek + 真实 Piper，连续两轮及面向玩家检查
./local-service/.venv/python.exe local-service/run_unity_validation.py --live
```

以上命令适用于本机 Conda prefix 环境；标准 venv 改用 `.venv/Scripts/python.exe`。验证需要本地测试 WAV 和缓存模型，会自动启动及关闭独立 Unity 批处理实例与临时网关。测试使用 `Library/CompanionValidation` 内独立记忆库，不修改用户记忆。`--live` 会发送测试文本并消耗少量 DeepSeek 额度。

参考：[DeepSeek 官方接口文档](https://api-docs.deepseek.com/)、[faster-whisper](https://github.com/SYSTRAN/faster-whisper)、[Piper Python API](https://github.com/OHF-Voice/piper1-gpl/blob/main/docs/API_PYTHON.md)、[中文模型](https://huggingface.co/rhasspy/piper-voices/tree/main/zh/zh_CN/huayan/medium)。


## LangChain 统一编排（当前方案）

中文识别 → Unity FIFO 对话队列 → LangChain LCEL / DeepSeek `respond` 工具调用 → 同一份语音、情绪、行为回应 → Unity 执行。

`companion_chain.py` 通过 `bind_tools` 注册真正的 LangChain StructuredTool。模型必须调用一次 `respond`，同时给出中文台词、七种情绪之一、语音风格、原 Animator 触发器、可选导航点 ID 和动作时长。没有旧的 Action 文本标签解析或固定六种地点选项参与新对话执行。

Unity 每轮提供当前可达的原始家具/互动/漫游点，以及实际 Animator 触发器、当前行为和最近触摸/喂食/玩具互动；人格、持续情绪和多轮记忆随上下文一起输入。服务校验工具参数，Unity 再校验现场动作/点位；未知工具、虚构地点和过期对象不会执行。保持不动用空目的地，普通聊天不强制导航。原有触摸、喂食、玩具即时互动继续使用本地高优先级执行，并将事件和情绪变化反馈给下一轮编排。

语音从角色头部的独立 3D AudioSource 播放，保留原咀嚼/玩耍音效；脸部使用原表情素材。回应开始时播音并前往目标，到达后播放选定动作。录音打断、顺序控制、取消及超时仍由 Unity 执行层负责。

Piper 风格 `gentle/cheerful/thoughtful/soothing` 当前调整语速和音量，**不等于具备自然情感韵律的声音模型**；以后可替换 TTS 后端而保留编排协议。

日常按住 V 说话、松开发送，识别默认 `zh` + `task=transcribe`，不翻译为英文。Tab / Esc 仅手动打开调试窗口，语音对话不弹窗；B 仍为物品菜单。Esc 可切换中文/自动检测/英文和字幕显示。

新增验证：`python -m unittest discover -s local-service -p "test*.py"`。`--live` 联调使用 `models/validation-chinese.wav`（Piper 合成的中文测试音频）；不代替真实麦克风或头显操作测试。参考 [LangChain bind_tools 官方文档](https://reference.langchain.com/python/langchain-openai/chat_models/base/BaseChatOpenAI/bind_tools)。


## 单独呼叫唤醒

主房间默认监听单独一句 `Paches`（兼容识别拼写 `Patches`），名字前后可以有句末标点，嵌入其他句子不会唤醒。唤醒后看到“我在听”，在 10 秒内开始说话；停顿约 0.75 秒后自动提交这一句，再回到等待名字。按 V 仍可直接录音。Esc 调试设置可关闭并保存唤醒开关。

监听使用现有本地 Whisper，只有检测到声音的片段才送到本地服务；未唤醒的片段不进入 DeepSeek、对话记录或情绪决策。需要麦克风权限、已运行的本地服务及前台主房间。开启语音唤醒并进入交流后，角色回复期间继续监听；检测到持续约 120 毫秒且超过门限的声音，即取消上一轮生成、播音和对话动作，并将本次录音继续识别。唤醒应答期间也可打断，按住 V 的手动打断继续可用。自动录音裁掉发声前的等待，只保留约 150 毫秒前滚。播音期间使用较高门限减少杂音误触，但音量门限不是回声消除：建议戴耳机，外放仍可能自打断，轻声也可能漏检。门限及确认时长可在 LocalSpeechRecognizer 上调整。切场景、失焦或打开窗口时停止后台录音。识别速度和唤醒准确率取决于 CPU、环境噪声及名字发音；尚需实机麦克风验证。


## 游荡、歇息和交流状态

游荡到达家具/漫游点后，执行原点位动作并停留约 10 秒；优先选择可达且不是上次目标、离当前位置至少 0.75 米的点，减少原地重复。

每隔约 60～90 秒请求一次歇息：若正在导航，立即在当前位置停下；若正在终点动作，取消这次动作，开始下一段游荡，走出至少 0.35 米后再停下。歇息使用原 `zuo` 坐下动作，保持 30 秒，随后恢复导航与游荡。歇息有独立执行时限，不受普通短动作时限误截断。

唤醒后听话、录音、识别、等待回复和回应播放都属于交流。语音播放完成后继续保持交流 10 秒，期间不会自动游荡或歇息；到期会结束仍未完成的对话导航/动作，恢复游荡。新交流会延长这段保持时间。交流可以打断当前游荡/歇息；物理互动保留原优先级。仅后台等待唤醒名不会让角色持续处于交流。

`NavPointSystem` Inspector 参数：`wanderingDwellSeconds=10`、`restDurationSeconds=30`、`restIntervalMin=60`、`restIntervalMax=90`、`conversationHoldSeconds=10`、`restGesture=zuo`。Tab/Esc 调试状态会显示当前游荡/歇息/交流，LangChain 场景上下文也会收到当前状态。

场景验证入口：Paches → 验证游荡、歇息与交流保持；使用独立测试记忆，不调用麦克风或云端服务，完成后停止播放。独立批处理可使用 `-executeMethod CompanionActivityValidation.Run`。


### 流式回复

Unity 对话默认发送 `stream: true`，本地网关通过 SSE 逐步发送 `delta`（增量台词），最后发送 `result`（完整、已校验的原响应）或 `error`。未启用 stream 的调用仍返回原 JSON。客户端增量解码 UTF-8，边接收边更新文本，并将完整句子送入 Piper 队列提前播音；尚未生成的语音风格使用 gentle，剩余台词使用最终风格。动作和长期记忆仅在完整工具响应通过校验后提交。流中途失败会停止本轮语音并显示错误，已经开始播音的请求不会自动重试，以免重复说话。

更新后请重启本地服务，并让 Unity 重新编译脚本。流式输出减少首段等待，但模型首个 token 的延迟、语音识别失败和服务断连仍需分别排查。
