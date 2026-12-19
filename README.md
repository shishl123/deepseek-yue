# WorkBuddy2API 积分桌宠 · DeepSeekPet

一个 Windows 桌面悬浮宠物：用 [mdd111/deepseek-dafeiyu-pet](https://github.com/mdd111/deepseek-dafeiyu-pet) 的 sprites 形象，盯住 **WorkBuddy2API** 账号池里每个 WorkBuddy 账号的**积分（credits）**——积分一掉就提醒你。

> **本桌宠适配的是 [WorkBuddy2API](https://github.com/linguo2625469/workbuddy2api-panel) 的积分体系。**
> 它不读取 DeepSeek 官方账单，也不查询任何 DeepSeek 账户余额；「余额」二字只是界面上的俗称，所有数字都来自 WorkBuddy2API 实例的状态接口（账号池的 `credits` 积分账本）。

单文件 exe，.NET Framework 4.8，无需 Python / Electron / 运行库。

<p align="center">
  <img src="docs/preview.png" width="380" alt="桌宠预览">
</p>

## 适配的积分体系：WorkBuddy2API

WorkBuddy2API（`workbuddy2api-panel`）把一组 WorkBuddy 账号做成账号池，对外提供 OpenAI 兼容接口；每个账号有自己的**积分**账本（当前积分、累计发放、分批到期、冷却/禁用、模型级限流）。桌宠就是这套积分账本的可视化看板，数据只走 WorkBuddy2API 的 HTTP 接口。

| WorkBuddy2API 字段（`/status`） | 含义 | 桌宠里的表现 |
| --- | --- | --- |
| `accounts[].credits` | 该账号当前可用积分 | 「余额」主数字（`countMode=available` 只合计可用号；`all` 为全部号） |
| `accounts[].credits_total` | 累计发放积分 | 明细「累计积分」；用于区分真实消耗与积分校正（见文末「积分口径」） |
| `accounts[].credits_expiry_buckets[]` | 各批积分的到期时间与剩余 | N 天内到期提醒、明细「最早到期」「该批剩余」 |
| `accounts[].cooling` / `disabled` / `disabled_reason` | 冷却 / 禁用及原因（如 11140 上游限制） | 「健康 n/m」、冷却/禁用气泡、明细状态列与禁用原因 |
| `accounts[].token_usage` | 该账号累计 token 与请求数 | 明细「累计 token」「请求数」 |
| `accounts[].rate_limited_models[]` | 该账号在哪些模型上被限流、何时解 | 模型级限流气泡、明细「限流模型」列 |
| `model_locks[]` | 池级模型锁（`servable/total`、`state`） | 「全池锁死」红色告警、可出票数提示 |
| `credit_floor` / `daily_budget` | 积分保底值 / 今日预算（若有） | 保存在快照中；`daily_budget` 存在时「今日」优先取服务端值，否则本地账本累计 |
| `total` / `healthy` / `cooling` / `disabled` | 账号池汇总 | HUD「健康 n/m」与安全提醒 |

版本：按 WorkBuddy2API `1.13.0-panel` 的 `/status` 实测字段开发；`rate_limited_models`、`model_locks`、`daily_budget` 是可选键：老实例缺这些字段时，对应提醒会自动静默，其余功能不受影响。

## 三套皮肤

右键 → 外观 一键切换，配置写进 `config.json` 的 `theme`。

<p align="center">
  <img src="docs/skins.png" width="100%" alt="奶白手账 / 深蓝夜幕 / 极简无框">
</p>

| 皮肤 | 说明 |
| --- | --- |
| `soft` 奶白手账（默认） | 半透明白卡 + 顶部蕾丝圆点边 + 深蓝数字 + 矢量小鲸鱼 |
| `night` 深蓝夜幕 | 深蓝玻璃卡 + 星光点缀 + 蓝紫发光字 |
| `minimal` 极简无框 | 去掉卡片，白描边深蓝字直接浮在桌面 |

## 功能

- **实时积分**：每 30 秒拉一次 WorkBuddy2API `/status`，主数字显示**可用账号**积分合计，右上角同时显示**全部账号**积分合计（禁用/冷却号单独排除，见文末「积分口径」）
- **消耗提示**：与上一轮比较，积分掉 N 就弹 `-N` 粉字 + 宠物抖动 + 换"吃饱了"表情 + 漫画气泡台词 + 提示音 + 记日志
- **补充提示**：积分涨了显示 `+N` + 唱歌表情
- **到期提醒**：`credits_expiry_buckets` 里 N 天内到期的积分合计，超阈值提醒
- **池健康**：`healthy / total` 文字显示，冷却 / 禁用号也会提醒
- **模型级限流**：账号没坏但某个模型被上游 6004 限流时，气泡提示哪个号被锁、几点解、全池还能用几个号出票（见「模型级限流提醒」）
- **低余额告警**：积分合计低于 `lowBalanceWarn` 换警告表情（10 分钟不重复）
- **账号明细**：双击打开可排序表格，空号标红；禁用账号显示**禁用时间**和**禁用原因**（如「上游限制(11140) 需申诉解封」，鼠标悬停看原文）
- **CSV 日志**：`logs/balance-yyyyMMdd.csv`，每轮一行
- **透明置顶**：分层窗口逐像素 alpha，透明区域点击直接穿透，不挡桌面
- **拖动记忆位置**、托盘图标、开机自启脚本
- **顺滑动作**：时间驱动的呼吸 / 摇摆、状态切换 0.16 秒交叉淡化、拖动倾斜与惯性、静止自动降帧（CPU 约 0.6%）
- **主动搭话**：每 38 分钟左右随机说一句（余额、喝水、别盯屏幕），本次运行累计每满 1000 点额外"心疼"提醒

## 快速开始

1. 先有一个可访问的 **WorkBuddy2API** 实例（`workbuddy2api-panel`，账号池里已添加 WorkBuddy 账号），确认 `GET http://<host>:<port>/status` 带上 Bearer 能返回 JSON
2. 下载本仓库（或 Releases 里的 zip）解压到任意目录
3. 复制 `config.example.json` 为 `config.json`，填入自己的 `apiUrl` 和 `token`：
   - `apiUrl`：WorkBuddy2API 实例的状态接口，例如 `http://your-host:7863/status`
   - `token`：该实例的 API Key（`/status` 的 Bearer 凭据）。**不是** WorkBuddy 账号密码，也不是 GitHub token
   - 如果只有控制台面板密钥：也可以把 `apiUrl` 指向面板同源接口 `https://<panel-host>/panel/api/overview`、`token` 填面板密钥，返回的 `accounts[]` / `model_locks[]` 字段相同（`1.13.0-panel` 实测可用）
4. 双击 `启动桌宠.vbs`（启动后右键可「立即刷新」；余额数字一直是 `--` 时看 `logs/balance-*.csv` 的 `note=error` 行）

> 也可以用 `调试启动.bat` 看控制台输出；`调试启动.bat --demo` 会在启动 4 秒后模拟一次 `-1234` 消耗，方便看提示效果。
>
> 三个 `.vbs` 脚本里的提示文字是英文的：VBScript 按系统 ANSI 代码页读取脚本，带中文注释的 `.vbs` 在部分机器上会抛 `800A0409 未结束的字符串常量`。脚本文件名仍是中文，内容保持纯 ASCII 以兼容所有代码页。

>`安装开机自启.vbs` / `卸载开机自启.vbs` 会在当前用户的启动文件夹里增删快捷方式。

## 配置 `config.json`

```json
{
  "apiUrl": "http://your-host:7863/status",
  "token": "YOUR_WORKBUDDY2API_KEY",
  "pollSeconds": 30,
  "zoom": 1.2,
  "topMost": true,
  "showHud": true,
  "sound": true,
  "clickBanter": true,
  "lowBalanceWarn": 20000,
  "expiryWarnDays": 7,
  "timeoutSeconds": 10,
  "theme": "soft",
  "countMode": "available",
  "lockWarn": true,
  "lockWarnMinAccounts": 1,
  "lockCooldownSeconds": 300,
  "lockShowInHud": true,
  "lockSound": false
}
```

| 字段 | 说明 |
| --- | --- |
| `apiUrl` / `token` | WorkBuddy2API 的状态接口地址与 Bearer 凭据（实例 API Key；或面板 `overview` 接口 + 面板密钥），必填 |
| `pollSeconds` | 轮询间隔，5–3600 秒 |
| `timeoutSeconds` | 单次请求超时 |
| `zoom` | 形象缩放 0.5–2.0，也可右键「大小」 |
| `topMost` | 始终置顶 |
| `showHud` | 是否显示余额面板 |
| `sound` / `clickBanter` | 提示音 / 单击是否说话 |
| `lowBalanceWarn` | 低余额告警阈值 |
| `expiryWarnDays` | 临期提醒天数 |
| `theme` | `soft` / `night` / `minimal` |
| `countMode` | `available`（主数字=可用号）/ `all`（主数字=全部号），另一个数字始终显示在右上角 |
| `lockWarn` | 模型级限流提醒总开关，默认 `true`，右键「限流提醒」同款 |
| `lockWarnMinAccounts` | 几个号被限流才做汇总提醒，默认 `1` |
| `lockCooldownSeconds` | 全池锁死 / 汇总提醒的节流窗口，默认 `300` |
| `lockShowInHud` | HUD 第三行是否让位给锁信息，默认 `true` |
| `lockSound` | 锁事件是否出声，默认 `false` |
| `x` / `y` | 窗口位置，删掉两行即回右下角 |

### WorkBuddy2API `/status` 返回结构（节选）

桌宠读取的是 WorkBuddy2API 账号池的积分快照，字段名保持原样（这里只列用得到的键）：

```json
{
  "total": 40,
  "healthy": 40,
  "cooling": 0,
  "disabled": 0,
  "credit_floor": 100,
  "accounts": [
    {
      "uid": "…", "nickname": "…",
      "credits": 2708, "credits_total": 2709,
      "credits_earliest_expiry": "2026-11-25T13:26:07+08:00",
      "credits_earliest_remaining": 1600,
      "credits_expiry_buckets": [{ "date": "2026-11-25", "expires_at": "…", "remain": 1600 }],
      "cooling": false, "disabled": false,
      "token_usage": { "total_tokens": 18986, "request_count": 6 },
      "rate_limited_models": [
        { "model": "deepseek-v4.1-flash", "kind": "rate_limit",
          "until": "2026-12-04T00:31:47+08:00", "reset_at": "2026-12-04T11:17:10+08:00",
          "reason": "6004 model rate limit" }
      ]
    }
  ],
  "model_locks": [
    { "model": "deepseek-v4.1-flash", "realm": "global", "total": 4, "servable": 2,
      "locked": 2, "state": "partial",
      "unlock_at": "2026-12-04T00:31:47+08:00", "fully_unlock_at": "2026-12-04T00:36:24+08:00",
      "reason": "6004 model rate limit" }
  ]
}
```

`rate_limited_models` / `model_locks` 是**可选的**：老实例没有这两个键时，限流提醒整体静默，其余功能不受影响。

## 模型级限流提醒

账号「没坏、没冷却」，但某个模型被上游 6004 限流时，之前桌宠什么都看不出来。现在补上了：

| 事件 | 表现 |
| --- | --- |
| 出现新锁 | 黄气泡「{昵称} 的 {模型} 被限流了，{HH:mm} 才解，还能用 2/4 个号出票」+ 哭脸 2.6 秒 |
| 全池锁死（`servable == 0` / `state=full`） | 红气泡「{模型} 全池锁死了，等到 {HH:mm} 吧…」+ 抖动 + 长驻 8 秒 |
| 锁解开 | 绿气泡「{模型} 解锁啦，又能出票了」+ 唱歌 2.2 秒 |
| 多号被锁（≥`lockWarnMinAccounts`） | 每 `lockCooldownSeconds` 最多一次汇总提醒 |

锁集合是**快照**，内部按 `uid|域|模型` 做差集：只报「新增 / 消失」，延续中的锁保持静默，不会每 30 秒刷屏。进程启动时把现有锁记为已知、不补报（例外：一开机就全池锁死会报一次）。

- **HUD**：有锁时第三行变成 `锁 2 · 12-04 00:31 解`；全池锁死时主数字转红
- **明细窗口**：状态列扩成 `禁用 / 熔断 / 冷却 / 限流 / 正常`，新增「限流模型」列（`deepseek-v4.1-flash(1.4小时)`），表头多一个「限流 N」
- **日志**：`logs/balance-*.csv` 末尾追加 `locked_accounts,model_locks` 两列（旧文件沿用旧 10 列格式，不会错位）；`logs/locks-*.csv` 单记事件

```
time,event,uid,nickname,realm,model,until,reset_at,reason
2026-12-03 23:10:48,added,demo-pet,演示号,global,deepseek-v4.1-flash,2026-12-03T23:38:48+08:00,,demo: 6004 model rate limit
```

### 离线演练

不连网、不碰线上池，用 `fixtures/` 里的脱敏快照回放（字段与真实 `/status` 一致，账号昵称已替换为 `acct-a`…`acct-e`）：

```bat
:: 1 个（或 2 个）号被限流在 deepseek-v4.1-flash
DeepSeekPet.exe --fixture fixtures\status-locked.json

:: 再叠一把 6 秒后出现、9 秒后消失的演示锁，走完 added / removed
DeepSeekPet.exe --fixture fixtures\status-locked.json --demo-lock

:: 全池锁死的红色告警
DeepSeekPet.exe --fixture fixtures\status-full.json
```

也可以直接双击 `离线演练.bat`。演练前先退出正在跑的桌宠（全局互斥量，同时只能一个实例）；把 `pollSeconds` 调成 5 更容易看到事件切换。


## 交互

| 操作 | 效果 |
| --- | --- |
| 左键拖动 | 移动，带倾斜物理、松手惯性与边缘吸附 |
| 单击 | 撒娇：换表情 + 随机台词 |
| 双击 | 账号明细表格 |
| **按住不动 0.8 秒** | 被捏脸：哭脸 + "会变形的啦" |
| **鼠标停在头顶 0.7 秒** | 摸头：开心表情 + "再摸一下~" |
| 鼠标划过身体 | 轻微放大 1.035 倍 |
| 右键 | 刷新 / 明细 / 面板开关 / 置顶 / 提示音 / 大小 / 外观 / 打开目录 / 退出 |
| 托盘图标 | 双击显示隐藏，右键同菜单 |
| 透明区域 | 点击穿透到下层窗口 |

## 构建

```powershell
# 需要 .NET Framework 4.x（Windows 自带），无需 VS
powershell -ExecutionPolicy Bypass -File build.ps1
```

`build.ps1` 会调用 `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 编译 `src/*.cs`，输出 `DeepSeekPet.exe`（带 `assets/icon.ico`）。

## 目录

```
.
├─ DeepSeekPet.exe          编译产物（winexe，无控制台）
├─ config.example.json      配置模板
├─ src/
│  ├─ Program.cs            入口、单实例、崩溃日志
│  ├─ PetWindow.cs          分层窗口、绘制、动画、状态机、菜单、限流事件
│  ├─ LayeredSurface.cs     DIB + UpdateLayeredWindow 逐像素 alpha
│  ├─ StatusClient.cs       HTTP 拉取 + 快照解析（含 model_locks / rate_limited_models）
│  ├─ ModelLock.cs          模型级限流锁结构、时间解析、剩余时间文本
│  ├─ DayLedger.cs          今日消耗账本（校正不算消耗）
│  ├─ Json.cs               零依赖迷你 JSON 解析器
│  ├─ Config.cs             配置读写
│  ├─ DetailsForm.cs        账号明细表
│  ├─ Native.cs             P/Invoke 声明
│  └─ Dbg.cs                调试日志
├─ assets/
│  ├─ dsh/                  动作帧：idle working done error sing approval start_1..3 tool_*
│  ├─ whale/                正/侧/背面大图
│  ├─ sfx/                  提示音
│  └─ icon.ico, icon.png
├─ fixtures/                离线演练快照：status-locked / status-clear / status-full
├─ tests/                   DayLedgerTest.cs + 样例日志（自测用）
├─ build.ps1
├─ 启动桌宠.vbs  调试启动.bat  离线演练.bat
├─ 安装开机自启.vbs  卸载开机自启.vbs
├─ LICENSE
└─ docs/                    截图
```

## 实现要点

- **透明**：`WS_EX_LAYERED` + `UpdateLayeredWindow`，先合成到 `Format32bppPArgb` 位图，再拷进 DIB Section，PNG 边缘是真透明（不是色键）
- **点击穿透**：`WM_NCHITTEST` 查 4×4 采样的 alpha 掩码，透明处返回 `HTTRANSPARENT`
- **拖动**：定时器读 `GetAsyncKeyState(VK_LBUTTON)` 跟踪，避免丢失鼠标捕获；松手按位移区分拖动与点击
- **零依赖**：HTTP 用 `HttpClient`（显式 `UseProxy = false`，避免首次请求代理探测卡 30 秒），JSON 自己解析
- **绘制**：GDI+ 合成 → 20 fps 重绘；文字 `AntiAlias`，气泡/飘字带描边

## 素材与许可

- 桌宠形象、动作帧来自 [mdd111/deepseek-dafeiyu-pet](https://github.com/mdd111/deepseek-dafeiyu-pet) 的 `sprites/` 目录，按原仓库许可使用
- 代码：MIT，见 [LICENSE](LICENSE)

### 积分口径（WorkBuddy2API）

界面上的「余额」指的就是 WorkBuddy2API 的**积分**（`accounts[].credits`）。`accounts[]` 里每个 WorkBuddy 账号都有 `credits`，但状态可能不正常：

| 状态 | 是否计入主数字（`countMode=available`） |
| --- | --- |
| 正常（`cooling=false, disabled=false`） | ✅ 计入 |
| 冷却中 `cooling=true` | ❌ 排除 |
| 已禁用 `disabled=true` | ❌ 排除 |
| `credits = 0` 但状态正常 | ✅ 计入（就是 0） |

右上角「总 X」永远是**全部账号**的积分合计，两个数字一起看就知道被禁用/冷却的号占了多少。
**消耗与到账判定始终按「总」计算**，这样账号状态来回切换时不会误报成消耗或到账。
`本轮 / 今日` 两个数字的含义：

- `本轮`：上一次同步比这一次多了多少（30 秒粒度）
- `今日`：**当天 00:00 起**的消耗合计，程序重启后会从 `logs/balance-<今天>.csv` 里重新累加，跨天自动归零

**校正不算消耗**（`src/DayLedger.cs`）：WorkBuddy2API 的 `/status` 不带 `daily_budget` 字段时，「今日」只能本地累计。
但 `credits_sum` 下降不全是消费——手动「余额刷新」、积分包过期/回收会让 `credits_sum` 和 `credits_total`
同时变，这是积分账本的校正。判定规则：

- 下降且 `credits_total` 未变 → `consume`，计入 `本轮 / 今日`
- 下降且 `credits_total` 变了 → `sync`，只写日志，不计入、不弹消耗动画
- 上升 → `recharge`，不计入消耗

`LoadDayConsumed()` 只累加 `note=consume` 且 `credits_total` 相比上一行没变的行，所以旧版本写下的
校正行（如 2026-12-18 23:13:57 的 `849 consume`）重启后也会被跳过，历史 CSV 不用改。
自测：`tests\DayLedgerTest.cs`（`csc /target:exe tests\DayLedgerTest.cs src\DayLedger.cs`）。