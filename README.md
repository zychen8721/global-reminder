# 全局提醒 GlobalReminder

在 Windows 电脑上安排提醒，到点通过 PushPlus App 推送到手机。

适用于 2.4.6。

[下载 Windows 程序（v2.4.6）](https://github.com/zychen8721/global-reminder/releases/download/v2.4.6/261201_GlobalReminder.exe) · [查看最新发行版](https://github.com/zychen8721/global-reminder/releases/latest) · [第一次使用](#第一次使用) · [连接 AI 工具](#ai-怎样与程序通信)

下载 **261201_GlobalReminder.exe** 后双击打开，按下文配置自己的 PushPlus 账户。也可在 GitHub 发行页面的 **Assets** 中找到同一个文件。

普通使用从[第一次使用](#第一次使用)开始。想让 AI 帮忙安装和管理提醒，可以直接看[给 AI 的安装提示词](#给-ai-的安装提示词)，或跳到 [Codex](#接入-codex)、[Claude Code](#接入-claude-code)、[Hermes](#接入-hermes) 的接入方法。

## 为什么选择 PushPlus

平常的信息太纷杂，手机不断收到聊天、推广和各种应用通知，真正需要处理的事情很容易被淹没。

全局提醒希望给自己主动安排的事情一个独立入口。你决定提醒什么、什么时候提醒，再通过 PushPlus 这个可以自定义推送的平台，把消息集中送到手机。

配合手机支持的独立铃声或通知样式，听到熟悉的提示音，就能第一时间知道这是自己安排、自己控制的信息。这是选择 PushPlus 的一个重要理由，也让提醒更容易被注意到。

另一个直接用途，是打通电脑与手机。在电脑前工作时随手安排一件事，离开电脑后仍能在手机上接到提醒，方便统一管理后续要处理的事情。

## 第一次使用

准备一台装有 .NET Framework 4.8 或 4.8.1 的 Windows 电脑，以及已安装并登录 PushPlus App 的手机。Windows 11 已内置相应运行环境，其他电脑可参考微软的安装说明。[运行环境说明](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server)

1. **打开程序。** 把下载的可执行文件放进一个长期使用的文件夹，双击运行。本版下载文件名为 `261201_GlobalReminder.exe`。
2. **连接自己的 PushPlus。** 在自己的 PushPlus 账户中取得用户令牌 token，打开电脑程序的“推送设置”，填入令牌，按需勾选“登录 Windows 后自动在托盘启动”，点击“保存设置”。
3. **先试一次手机通知。** 再次打开“推送设置”，点击“发送测试”，在手机上确认收到“全局提醒测试”。手机需允许 PushPlus 发送通知，并与填写令牌的账户对应。[PushPlus App 配置说明](https://pushplus.plus/doc/channel/app.html)
4. **保存第一条提醒。** 点击“新建提醒”，选择日期，按 `14:30` 的格式填写时间，输入提醒内容，点击“保存提醒”。回到“待提醒”列表核对内容和时间。

首次运行会尝试设置 Windows 登录自启，可在“推送设置”中调整。日期和时间按当前电脑的 Windows 本地时区解释。

**按时推送需要电脑保持开机、联网并登录 Windows，同时让程序在后台运行。**

## 设置容易辨认的手机通知

打开手机的系统设置，找到 PushPlus 的通知设置，允许通知，并按手机支持的选项选择声音、振动、横幅或锁屏显示。

如果手机支持为单个应用或通知类别设置独立铃声，可以给 PushPlus 选一个容易辨认的声音，再发送一条测试通知，确认自己能区分出来。可调整的铃声和样式取决于手机系统及其通知设置。[PushPlus 通知排查说明](https://pushplus.plus/doc/help/app.html)

## 查看提醒时间与角标

顶部显示“下一条提醒”，列表显示每条提醒的日期、时间和状态。日期时间下方会自动显示剩余时间，例如“25 分钟后”“3 小时后”“5 天后”。

1 小时内按分钟显示，24 小时内按小时显示，更远按天数显示。小时和天数显示完整单位，精确时间以同一行的日期和时间为准。

![提醒列表及剩余时间示例](261130_提醒倒计时预览.png)

Windows 托盘图标上的蓝底白字圆形角标显示未来待发送提醒的数量。

| 角标位置 | 统计范围 |
| --- | --- |
| 左上 | 从现在起 24 小时内 |
| 右上 | 从现在起 3 天内 |
| 右下 | 从现在起 7 天内 |

三个数字采用累计统计。比如 10 小时后的提醒，会同时计入三个角；4 天后的提醒，只计入右下。某个范围内没有提醒时，对应角标留空。

## 修改提醒与后台运行

- 选择待发送的提醒，点击“编辑”，修改内容或时间后保存。也可以双击该条提醒打开编辑窗口。
- 选择提醒后点击“取消提醒”，确认后可以在“历史记录”中找到取消记录。
- 关闭主窗口或最小化后，程序会收回 Windows 右下角的系统托盘。双击托盘图标可重新打开，图标有时位于“显示隐藏的图标”区域。
- 右键托盘图标，选择“退出后台”，可停止程序运行。电脑恢复运行、程序重新启动后，会处理已错过的待发送提醒。
- 每条提醒按指定时间发送一次，需要再次提醒时可以新建一条。

## 看懂发送状态

| 状态 | 含义及处理方式 |
| --- | --- |
| 待发送 | 等待到期，可编辑或取消 |
| 发送中 | 正在向 PushPlus 提交通知 |
| 已提交 | PushPlus 已受理，手机实际接收情况请在 App 中确认 |
| 发送失败 | 请求返回失败，检查网络和令牌后再安排提醒 |
| 结果待确认 | 发送结果不明确，先核对 PushPlus 中的记录，再决定是否重新安排 |
| 恢复待确认 | 从恢复副本取回的提醒，核对后编辑并保存新的时间以启用 |
| 已取消 | 已停止这条提醒的发送 |

如果显示“已提交”但手机没有弹出通知，先检查手机 PushPlus App 中是否有消息，再检查系统通知权限、声音和勿扰设置。

## 保存恢复副本与更换电脑

提醒记录和加密后的令牌保存在当前 Windows 用户的本地应用数据目录。令牌由 Windows 当前用户账户加密保存。

要备份提醒，打开“存储与连接”，点“选择备份文件夹…”，再点“仅备份提醒”。程序继续从原路径运行，提醒内容和历史记录会自动更新到所选文件夹下的“恢复数据”。PushPlus 令牌保存在本机。

需要云端副本时，选择 OneDrive 里的独立文件夹，将它设为“始终保留在此设备上”，并在 OneDrive 客户端查看同步状态。需要连同程序一起迁移时，可以使用“迁到此处”。

更换电脑或重装后按以下顺序恢复。

1. 先退出旧电脑上的提醒后台，避免两台电脑重复发送。
2. 在新电脑上下载或复制程序，并准备好存有“恢复数据”的备份文件夹。
3. 打开程序，进入“存储与连接”，选择保存恢复副本的文件夹，点击“从副本恢复”。恢复要求新电脑上的提醒列表为空。
4. 在“推送设置”中重新填写自己的 PushPlus 令牌，并核对登录自启设置。
5. 逐条核对“恢复待确认”的提醒，编辑为未来时间并保存后启用。

## 更新程序

下载新版本后，从托盘菜单退出后台，用新程序覆盖原位置的可执行文件，再重新打开。固定使用同一个文件名和位置，便于继续使用原有快捷方式、开机启动项和 AI 连接配置。

程序版本可在 Windows 文件资源管理器中右键可执行文件，打开“属性”里的“详细信息”查看。更新后打开列表，核对待提醒内容，再检查“推送设置”。

## AI 怎样与程序通信

全局提醒内置 MCP 接口。MCP 是 AI 客户端调用外部工具的通用协议，使用它可以直接查询提醒、把新的提醒写进程序列表。

```text
你在 AI 中提出提醒要求
    ↓
Codex / Claude Code / Hermes / 其他 MCP 客户端
    ↓  本机 STDIO 通信
全局提醒.exe --mcp
    ↓  读写当前 Windows 用户的提醒列表
托盘后台在到期时发送
    ↓
PushPlus App → 手机通知
```

STDIO 表示客户端启动一个本地进程，通过标准输入和输出交换请求。该接口进程管理提醒列表，持续运行的托盘后台负责到点发送。因此，关闭 AI 对话后，托盘后台仍可继续执行已经保存的提醒。

下面的教程假设程序已放在 `D:\Apps\GlobalReminder\261201_GlobalReminder.exe`。复制命令前，改成你自己的完整路径。先按“第一次使用”启动程序、填写 PushPlus 令牌并确认测试通知送达。

## 给 AI 的安装提示词

把下面这段话复制给有本机文件和命令执行能力的 AI，再附上发布页链接或已下载的程序路径。

> 请帮我安装并接入 Windows 全局提醒。
>
> 程序来源使用我提供的 GitHub 发布页或本地可执行文件。请先确认当前执行环境是 Windows 原生还是同一台电脑的 WSL，再选择对应路径格式。把程序放到一个固定目录，启动托盘后台。
>
> 请为我当前使用的 Codex、Claude Code 或 Hermes 注册名为 global-reminder 的本地 STDIO MCP 服务。启动命令是程序的完整路径，启动参数为 --mcp。把这项配置合并到当前客户端使用的配置中，保留其他现有服务。
>
> PushPlus 令牌由我在程序的推送设置里填写。注册后重新加载工具或开一个新对话，列出本服务的五项提醒工具，再调用 reminder_status 和 reminder_list。请报告后台是否运行、PushPlus 是否已配置，以及当前有多少条待发送提醒。需要我操作的设置，请指明界面位置。
>
> 如果我要求备份提醒，请保留程序及 MCP 的运行路径，让我在“存储与连接”里选择备份文件夹并点击“仅备份提醒”。使用 OneDrive 时，同步状态以 OneDrive 客户端为准。
>
> 今后我让你创建提醒时，请先确认内容、具体日期时间和时区。使用稳定的 request_id 创建，重试沿用原编号。保存后读回列表核对，再告诉我实际提醒时间和 PushPlus App 渠道。

## 接入 Codex

以下命令在 Windows PowerShell 中执行，前提是已安装 Codex CLI，并能使用 `codex` 命令。

```powershell
codex mcp add global-reminder -- 'D:\Apps\GlobalReminder\261201_GlobalReminder.exe' --mcp
codex mcp get global-reminder
```

注册信息应显示程序路径和 `args: --mcp`。随后重新打开一个本机 Codex 对话，按下文的“验证并调用”检查工具。配置存放在当前 Codex host 使用的配置文件中，也可通过客户端的 MCP 设置管理。[Codex 官方 MCP 说明](https://developers.openai.com/codex/mcp)

## 接入 Claude Code

以下命令在 Windows PowerShell 中执行，前提是已安装 Claude Code，并能使用 `claude` 命令。`--scope user` 将此服务注册到当前用户范围，方便在不同项目中调用。

```powershell
claude mcp add --transport stdio --scope user global-reminder -- 'D:\Apps\GlobalReminder\261201_GlobalReminder.exe' --mcp
claude mcp get global-reminder
```

进入新的 Claude Code 会话，输入 `/mcp` 查看服务状态，再按下文的“验证并调用”调用工具。服务需要的执行权限按客户端提示处理。[Claude Code 官方 MCP 说明](https://code.claude.com/docs/en/mcp)

## 接入 Hermes

如果 Hermes 原生运行在 Windows 中，在 PowerShell 中执行以下命令。`--args` 放在最后，用于把 `--mcp` 传给提醒程序。

```powershell
hermes mcp add global-reminder --command 'D:\Apps\GlobalReminder\261201_GlobalReminder.exe' --args --mcp
hermes mcp test global-reminder
hermes mcp list
```

在 Hermes 对话中执行 `/reload mcp` 或重新开始会话，让它加载工具，再按下文的“验证并调用”检查。[Hermes 命令说明](https://hermes-agent.nousresearch.com/docs/reference/cli-commands)、[Hermes MCP 说明](https://hermes-agent.nousresearch.com/docs/user-guide/features/mcp)

使用配置文件接入时，将下面的服务项合并到当前 profile 的 `config.yaml`。如果已有 `mcp_servers`，在其下增加 `global-reminder` 这一项。

```yaml
mcp_servers:
  global-reminder:
    command: 'D:\Apps\GlobalReminder\261201_GlobalReminder.exe'
    args: ['--mcp']
```

Hermes 原生 Windows 与 WSL 安装使用各自的数据和配置目录，请以当前安装和 profile 的实际位置为准。[Hermes Windows 说明](https://hermes-agent.nousresearch.com/docs/user-guide/windows-native)

## 在 WSL 中使用

如果 AI 客户端运行在同一台 Windows 电脑的 WSL 中，需要使用 WSL 路径，例如 `/mnt/d/Apps/GlobalReminder/261201_GlobalReminder.exe`。

WSL 支持通过互操作功能启动 Windows 可执行文件，由当前 Windows 用户运行。下面是对应路径的注册示例，仍需通过状态工具核对连接结果。[Windows 与 WSL 互操作说明](https://learn.microsoft.com/en-us/windows/wsl/filesystems)

```bash
# 按自己实际使用的客户端选择一条注册命令
codex mcp add global-reminder -- /mnt/d/Apps/GlobalReminder/261201_GlobalReminder.exe --mcp

claude mcp add --transport stdio --scope user global-reminder -- /mnt/d/Apps/GlobalReminder/261201_GlobalReminder.exe --mcp

hermes mcp add global-reminder --command /mnt/d/Apps/GlobalReminder/261201_GlobalReminder.exe --args --mcp
```

云端任务、另一台 Linux 或 Mac 电脑、NAS 上的 AI，需要另外建立到这台 Windows 电脑的通信桥接。2.4.6 提供的是本机 STDIO 接口，远程 HTTP 接入属于单独的集成工作。

## 其他 AI 客户端

在支持本地 STDIO MCP 的客户端中，填写以下信息。

| 设置 | 填写内容 |
| --- | --- |
| 服务名称 | global-reminder |
| 通信方式 | STDIO |
| 启动命令 | 当前程序的完整路径 |
| 启动参数 | --mcp |

采用 `mcpServers` 格式的客户端，可参考下面的 JSON，并合并到相应配置位置。

```json
{
  "mcpServers": {
    "global-reminder": {
      "command": "D:\\Apps\\GlobalReminder\\261201_GlobalReminder.exe",
      "args": ["--mcp"]
    }
  }
}
```

PushPlus 令牌在全局提醒自己的“推送设置”中管理。MCP 客户端通过当前 Windows 用户的程序读取配置状态。

## 验证并调用

先向 AI 发送这段话，检查是否完成接入。

> 请列出 global-reminder 提供的提醒工具。先调用 reminder_status，再调用 reminder_list，报告后台运行状态、PushPlus 配置状态和待发送提醒数量。

应能发现以下五项工具。

| 工具 | 用途 |
| --- | --- |
| reminder_status | 检查后台和 PushPlus 配置 |
| reminder_list | 读取提醒列表及状态 |
| reminder_create | 新增提醒 |
| reminder_update | 修改已有提醒 |
| reminder_cancel | 取消已有提醒 |

当 `reminder_status` 返回 `ok=true`、`running=true`、`configured=true` 时，说明状态查询成功、托盘后台运行，且已经配置 PushPlus。

随后可以直接提出具体要求。

> 请在北京时间 2026 年 12 月 5 日下午 3 点，通过全局提醒的 PushPlus App 渠道提醒我“检查下周计划”。保存后读回列表核对。

对应的创建参数示例为下面的 JSON，每次新提醒都应使用新的请求编号。

```json
{
  "request_id": "plan-check-20261205-1500-001",
  "text": "检查下周计划",
  "due": "2026-12-05T15:00+08:00"
}
```

工具返回 `ok=true` 后，再用 `reminder_list` 确认内容、时间和状态。示例日期用于展示格式，实际使用时请填写未来的具体时间；同一次创建的重试沿用同一个 `request_id`。

2.4.6 的 Codex 接入已在 Windows 本机验证。Claude Code、Hermes 及 WSL 部分按官方接口文档提供配置示例，实际连接结果以相应客户端的工具调用为准。

## 从源码构建

在装有 .NET Framework 4.8 或 4.8.1 的 Windows 电脑上克隆此仓库，然后在仓库目录用 PowerShell 7 运行构建脚本。

```powershell
.\261130_Build.ps1
```

构建产物保存在 dist 文件夹中。预编译 Windows 程序可从 [GitHub Releases](https://github.com/zychen8721/global-reminder/releases) 下载。

## 许可证

项目采用 [MIT 许可证](LICENSE)。项目图标由 OpenAI 图像生成工具创建。
