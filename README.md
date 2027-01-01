# 规范Alpha · AI 临时文件管理器

在 Windows 上查看各个 AI 助手留下了哪些临时文件、占了多少空间。**AI 列清单，你决定删哪些。**

[**下载最新版 EXE**](https://github.com/strictcommander/AI-Temp-Manager/releases/latest/download/CodexTemp.exe)　[下载含说明的 ZIP](https://github.com/strictcommander/AI-Temp-Manager/releases/latest/download/CodexTemp-win-x64.zip)　[规范Alpha怎么用](#规范alpha怎么用)　[怎样全选](#怎样全选)　[交给 AI 下载](#用-ai-或-harness-下载)

![规范Alpha 主界面，按平台、项目、对话和轮次查看临时文件及各盘占用](docs/screenshots/manager.png)

*截图使用测试数据。5 个临时文件共占 1.01 GiB，图中只勾选了两张海报预览图，共 7.63 MiB。*

> [!WARNING]
> **设置规范alpha之前的对话不保证找到全部临时文件。**
>
> **点击“确认移入回收站”或“确认永久删除”，即表示你已核对所选文件、做好必要备份，并自行承担删除操作及其后果。** 在适用法律允许的最大范围内，作者对因此造成的损失不承担责任。请先阅读[使用许可与责任声明](#使用许可与责任声明)。

## 规范Alpha是什么

规范Alpha 是你和 AI 的一个约定。比如你让 AI 做一张海报，试排版时生成了横版和竖版两张预览图。海报定稿后，原图和定稿要留着，用完的预览图就可以记进清单。

每轮对话结束前，AI 写下这些临时文件放在哪儿、做什么用、占多大空间。你打开管理器，就能查到它们是在哪次对话里生成的。**登记不会移动或删除文件，只有你勾选并确认后才会清理。**

<details>
<summary>每轮怎么记录，为什么有些轮次看不见？</summary>

清单包含文件的完整路径、用途、大小、时间和文件身份。管理器先暂存清单，等对应的对话轮次正常结束后再归档。

- 每个平台、每个对话独立计数。只有用户发起并正常结束的轮次才占编号。取消、中断、失败和未完成不占号，工具调用和进度消息不另计。
- 确认没有可清理文件也要交一份空清单。已知轮次完成但缺少清单时标为“未核实”。如果平台连轮次事件都没有提供，程序也无法知道漏了几轮。
- 例如第 1 轮只问了一个问题，随后取消了一次请求，第 2 轮产生了预览图。日常列表里只显示第 2 轮的图，清理后这条记录也会隐藏。底层记录保留原编号。

</details>

## 规范Alpha怎么用

<details>
<summary>查看程序里的使用说明和可以直接复制的提问示例</summary>

![规范Alpha 使用说明，包括海报示例、首次设置、可复制的提问和登记检查](docs/screenshots/guide.png)

</details>

1. 用自己的 Windows 账户运行 `CodexTemp.exe`。程序可单独运行，适用于 Windows 10 / 11 x64，需要 .NET Framework 4.8。把 EXE 放在长期保留的位置，例如 `D:\Tools\CodexTemp.exe`。
2. 在“设置”中先选平台。**新接入的平台默认把清单保存在自己主目录下的 `临时文件记录` 文件夹。** 核对路径后点“保存目录”。也可点“浏览…”指定专用空文件夹，或用“默认目录”恢复建议路径。临时文件留在原处。
3. 点“复制规范Alpha”，把规则粘贴到显示的位置并保存。已有同名章节时只更新该节，保留其他内容。**如果设置页还显示“复制回调配置”或“复制插件”，也要完成这一项。** 将回调合并到现有设置中，避免覆盖用户的其他配置。只排查旧文件可以跳过这一步。
4. 在该平台新开本机对话。先试一句“依照规范Alpha执行。请只回复‘收到’，不要生成临时文件。”等回复结束后点“刷新”。纯问答不会出现在日常列表里，到“记录目录”查看该轮的 JSON，`Files` 应为 `[]`。
5. 以后照常提问即可。需要提醒时说“依照规范Alpha执行，登记本轮可清理的临时文件，不要删除。”补查时可说“按规范Alpha整理本对话漏记的轮次。只补登能核实的内容，无法核实的列出来，不要删除。”

“复制”只把文字放入剪贴板。检测到平台也不代表已经写入规则。可以只给部分平台启用规范。移动或重命名 EXE 后，请同步更新规则和回调里的程序路径。

### 在哪里找记录

在主页选中平台，点“记录目录”就能打开它的文件夹。如果当前选的是“全部”，可以从弹出的菜单里选平台。切换平台不会修改路径。升级会保留已经启用的目录和原有规则。

下表列出管理器默认使用的主目录。路径相对当前用户的 `%USERPROFILE%`，末尾都加上 `\临时文件记录`。例如 DSH 默认使用 `%USERPROFILE%\.dsh\临时文件记录`。

| 平台 | 主目录 |
| --- | --- |
| Codex | `.codex`，支持 `CODEX_HOME` |
| DeepSeek Harness（DSH） | `.dsh`，支持 `DSH_HOME` |
| Claude Code | `.claude`，支持 `CLAUDE_CONFIG_DIR` |
| Cursor | `.cursor` |
| [WorkBuddy](https://cloud.tencent.com/document/product/1813/137263) | `.workbuddy` |
| [TRAE](https://docs.trae.cn/ide_hook-configuration-reference) | 国内版 `.trae-cn`，国际版 `.trae` |
| OpenCode | `.config\opencode`，支持 `OPENCODE_CONFIG_DIR` 和 `XDG_CONFIG_HOME` |
| [Antigravity](https://antigravity.google/docs/permissions/?app=antigravity) | `.gemini\antigravity` |

默认目录和自定义目录都需要位于本机 NTFS 或 ReFS 固定磁盘。每个平台使用独立目录。请避开系统临时目录、项目根目录、链接和别人提供的清单。只切换某个平台的记录目录时，原清单留在原处，切回去即可查看。

### 八个平台怎样接入

| 本机平台 | 接入方式 | 完成状态从哪里来 |
| --- | --- | --- |
| [Codex](https://developers.openai.com/codex/guides/agents-md/) | 设置页显示的全局 `AGENTS.md` 或覆盖文件 | 本机对话日志中的开始、正常完成及中断事件。沿用旧版目录和命令。 |
| [DeepSeek Harness（DSH）](https://github.com/deepseek-ai/deepseek-harness/tree/master/packages/context/agent-instructions) | `DSH_HOME` 下的 `AGENTS.md`，默认 `%USERPROFILE%\.dsh\AGENTS.md` | 主对话终端提供 `DSH_SESSION_ID`。读取 v4 本机日志，使用 DSH 自带、支持 Zstandard 的 Node.js。 |
| [Claude Code](https://code.claude.com/docs/en/hooks) | `CLAUDE.md` 和 `settings.json` 中的回调 | 用户提交、工具输出、正常停止及错误或中断事件。 |
| [Cursor](https://cursor.com/docs/agent/hooks) | User Rules 和 `.cursor\hooks.json` | 桌面端的对话编号、生成编号、终端输出和 `stop` 状态。 |
| [WorkBuddy](https://cloud.tencent.com/document/product/1831/137030) | 支持 CodeBuddy 兼容回调的版本，使用 `.codebuddy` 下的规则和设置 | 提交、工具结果、停止及失败事件。 |
| [TRAE](https://docs.trae.cn/ide_hook-configuration-reference) | 用户规则和全局 Hooks。国内版通常使用 `.trae-cn\hooks.json`，其他版本以客户端显示的位置为准。 | 提交、工具结果和停止事件。 |
| [OpenCode](https://opencode.ai/docs/build/plugins/server/) | 全局 `AGENTS.md` 和设置页提供的本地插件 | OpenCode 2 的用户消息交付、工具结果和执行结束事件，需要 `@opencode/plugin`。 |
| [Antigravity](https://antigravity.google/docs/hooks/) | 用户规则和 `.gemini\config\hooks.json` | 首次模型调用、工具结果和完全空闲的正常停止事件。 |

Codex 和 DSH 直接使用本机日志。其余六种接入依赖平台回调或插件。登记器会输出一条 `AlphaReceipt`，平台用工具结果把它关联到具体轮次。不要手动调用 `hook` 来宣布完成。对于只提供会话编号的接口，要求同一对话按顺序发送开始和结束事件。若有会改写工具输出、阻止停止或自动发起请求的插件，请用一次完整的测试对话核对记录。

各版本的回调字段和工作环境会有差别。这些接入面向本机 Windows 终端。远程代理、容器、WSL、旧版客户端和不提供完整事件的模式，不能保证逐轮自动归档。只提供安装目录、没有可识别程序的残留配置不会单独生成平台入口。便携版未显示时，可先启动应用再点刷新。

## 用 AI 或 Harness 下载

把下面这段话发给下载助手。

> 请先阅读 [下载助手说明](https://github.com/strictcommander/AI-Temp-Manager/blob/main/AGENTS.md)，下载最新正式版 CodexTemp.exe。在下载成功的同一条聊天回复中告诉我程序路径，提醒我旧对话的排查限制，并询问记录目录和是否写入工作规范。等我回答后再配置。

助手下载完成后应在聊天里写明实际路径，并附上提醒和两个问题。

> 设置规范alpha之前的对话不保证找到全部临时文件。
>
> 1. 临时文件记录保存在哪个文件夹？可以用该平台主目录下的“临时文件记录”，已有设置可沿用原目录。若要改到别处，请提供完整路径。
> 2. 是否把规范Alpha写入工作规范中？如同意，请指明平台。接入后按轮登记，不自动删除文件。

例如可以回答“用默认目录，只给 DSH 写入规范”，也可以说“Cursor 的记录放在 `D:\AlphaRecords\Cursor`，先不写入规范”。提供路径不代表同意修改工作规范。[下载脚本](./Download.ps1)只负责下载，不会启动程序或修改规则。第三方助手如果没有读取说明，EXE 无法控制它的聊天回复。

## 清理时看什么

顶部只显示本机检测到的平台。点平台名查看单个平台的记录，点“全部”可一起查看。点“刷新”或按 `F5` 会重新检测平台并读取清单。多个平台登记了同一个文件时，汇总只算一次。

| 页面 | 可以做什么 |
| --- | --- |
| 日常清理 | 展开平台 → 项目 → 对话 → 轮次 → 文件。选中具体文件可查看用途和路径。已处理、已不存在的文件和空分组隐藏。未核实或发生变动的项目可点“查看提示”。 |
| 历史排查 | 检查旧工作区、已知项目的 `work`、`tmp`、`temp` 等子目录和各盘的平台专用临时目录。DSH 可从旧会话头定位工作目录。选定单个平台后可点“指定目录”补充排查范围。共用工作区里的文件可能来自其他程序，必须逐项核实。 |
| 删除历史 | 按平台查看每次操作的文件路径、结果和原占用空间。日志不能用于恢复文件。 |

### 怎样全选

在“日常清理”或“历史排查”里，所有文件默认都不勾选。

- 点表头的 **全选**，或在列表里按 `Ctrl+A`，就能勾选当前平台的所有可选文件，包括折叠分组里的文件。顶部选了“全部”时，范围包括多个平台。
- 搜索后，按钮会变成 **全选结果**，只勾选匹配的文件。光标在搜索框里时，`Ctrl+A` 只选中文字。
- 只清理一个项目、对话或轮次，直接勾选它的名称。表头方框里的横线表示只选了一部分，点一下就能补齐。
- 全选后再点一次即可取消。也可以点“取消选择”。切换平台、切换页面、更改搜索条件或刷新，都会清空勾选。

<details>
<summary>看示例图 · 搜索“预览”，从 5 个文件里选出 3 个</summary>

![搜索预览后点全选结果，只勾选匹配的两张海报预览图和一段视频](docs/screenshots/filtered.png)

</details>

### 删除前再核对一次

在“日常清理”点“删除所选”，或在“历史排查”点“核对所选”，都会先打开核对窗口。请逐项查看文件路径、用途和所属对话。发现选错了，点“取消”就能回到列表。

<details>
<summary>看示例图 · 确认前核对这 3 个文件，共 320.63 MiB</summary>

![删除确认窗口列出三个文件的完整路径、用途和磁盘占用，责任确认框默认不勾选](docs/screenshots/review.png)

</details>

- 移入回收站后文件仍占用空间。无法回收时会报错，不会转为永久删除。
- 永久删除还需手动输入“永久删除”。文件无法从回收站恢复。
- 已变动、被占用或未通过检查的文件会被跳过或报错。点确认前请自行判断用途，并做好必要备份。
- “原占用”是成功处理的文件原先占用的空间。磁盘剩余空间的变化也包括其他程序同期写入或释放的空间，两者可能不同。

## 本机记录与排查

### Codex 转交和后台任务（v2.3）

转交任务在自己的对话中登记。管理器核对来源和完成状态，按原用户的轮次归档。主对话先结束也可以追加。同一份文件重复提交只记一次，空登记不会擦掉其他任务的清单。归属不清、文件被替换或任务中断时会提示核实。

用专门的临时目录存放断点，和训练数据、模型及交付物分开。对已经不再续跑的临时 H5、HDF5 文件，可按下面的方式登记。路径和进程对象需替换为本轮的实际值。

```powershell
# 已结束的任务，目录只含本轮的中间文件
& $登记器 record --purpose '已完成的仿真断点' --intermediate --tree 'D:\实验\本次任务\partial' | Out-String

# 仍在写入的任务，在启动后立即绑定专用目录和实际写入者
& $登记器 record --purpose '后台仿真中间文件' --watch 'D:\实验\另一次任务\partial' --pid $写入进程.Id | Out-String
```

- 目录必须是本轮新建的独立临时目录。可用 `partial`、`work`、`CodexTemp`、`Codex临时文件`。单独登记 `partial` 下的断点也可沿用 `--file` 或 `--tree`。正式产物、模型、原始输入、链接和系统目录仍受保护。
- 每次跟踪一个目录。多进程写入同一目录时重复传入 `--pid`，也可以绑定等所有写入者结束才退出的主管进程。目录只存本任务最终可清理的文件。工具不会猜测其他位置有哪些临时文件。
- 写入时刷新可以查看目录当前的文件数和大小，不能选择清理。等所有指定进程退出、来源和原请求正常完成后，管理器会重新遍历目录，将最后写入的文件合并到同一轮。任务凭据保存在记录目录的“跟踪”内，重启后按 F5 或运行 `& $登记器 reconcile | Out-String` 继续核对。检查输出和 `$LASTEXITCODE`，有待核实项时不要改报为空。
- 如转交日志缺少对话索引，可在核实后用 `--owner-thread 原对话ID --owner-turn 原轮次ID` 和 `--title 原对话标题`。工具仍会核验来源。历史补登的 `--thread` 和 `--turn` 指向实际执行任务的对话和轮次。

- 每个平台的正式清单放在所选目录的 `记录\<对话ID>\<轮次ID>.json` 下。除 Codex 外，文件夹名和文件名会编码，清单保留原始 ID。旧版共用目录里的平台仍用原来的 `平台\<平台编号>` 子目录。
- `暂存` 放等待核实的清单，`删除历史` 保存操作结果。普通 Codex 和 DSH 登记进程最多等候本轮 15 分钟，之后可点“刷新”继续核对。Codex 后台跟踪和转交任务可跨轮等待。切换记录目录不会迁移或删除旧记录。
- 每个平台保存在 `%LOCALAPPDATA%\CodexTempManager\folders-<平台编号>.txt` 中的最后一条路径是当前目录。旧版的 `folders.txt` 会保留，仍在使用旧目录的平台继续读取它。清单和日志可能包含个人路径、项目名和对话标题，管理器不会把它们上传到 GitHub。分享截图前请遮住私人信息。

<details>
<summary>核对登记命令</summary>

在 PowerShell 中把程序路径换成实际位置。`installed --json` 列出本机平台及各自的默认目录 `DefaultFolder`。选定平台并保存路径后，`rule --json` 会返回实际生效的 `Folder` 和该平台的规则。

```powershell
$登记器 = 'D:\Tools\CodexTemp.exe'
& $登记器 installed --json | Out-String
& $登记器 rule --json --harness dsh | Out-String
```

下面是 DSH 主对话内的登记示例。每轮最终回复前，核实后只执行其中一条。其他平台请使用设置页给出的对应命令。省略 `--harness` 时沿用旧版 Codex 命令。

```powershell
& $登记器 record --harness dsh --empty | Out-String
& $登记器 record --harness dsh --purpose '临时预览' --file 'D:\DSHTemp\preview.png' | Out-String
```

一次可重复 `--purpose` 和 `--file`。只有本轮新建且逐项核实的独立临时子目录才能用 `--tree`。不要登记原件、源码、正式结果、存档、依赖和仍在使用的文件。

请核对输出和 `$LASTEXITCODE`。可用 `--project` 和 `--title` 指明实际名称。历史补登需提供真实 `--thread` 和 `--turn`，并且有可核实的完成记录。无法核实的轮次不能补成零。

</details>

<details>
<summary>从源码构建</summary>

在源码根目录使用 Windows PowerShell 或 PowerShell 7 执行以下命令。需要 64 位 .NET Framework 4.8 编译器和 WPF 组件。

```powershell
.\build.ps1
```

默认输出 `build\CodexTemp.exe`。程序不会覆盖已有文件，可以通过 `-OutFile` 指定新的输出路径。

</details>

## 使用许可与责任声明

任何人都可以免费下载、运行本程序，也可以查看源码并自行编译使用。软件按现状提供。作者不保证能找到全部临时文件，不保证候选文件都可以安全删除，也不保证已删除的文件能够恢复。

**使用者负责判断文件是否可删，并在确认前做好必要备份。点击“确认移入回收站”或“确认永久删除”，即表示使用者理解风险，自愿执行该操作并自行承担全部后果。**

在适用法律允许的最大范围内，作者和贡献者对使用本软件造成的任何损失，包括误删、数据丢失、文件无法恢复、项目损坏和业务中断，均不承担责任。法律规定不得免除的责任除外。
