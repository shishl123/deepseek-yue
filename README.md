# WorkBuddy2API 积分桌宠 · DeepSeekPet

一个 Windows 桌面悬浮宠物：用 [mdd111/deepseek-dafeiyu-pet](https://github.com/mdd111/deepseek-dafeiyu-pet) 的 sprites 形象，盯住 **WorkBuddy2API** 账号池里每个 WorkBuddy 账号的**积分（credits）**——积分一掉就提醒你。

> **本桌宠适配的是 [WorkBuddy2API](https://github.com/linguo2625469/workbuddy2api-panel) 的积分体系。**
> 它不读取 DeepSeek 官方账单，也不查询任何 DeepSeek 账户余额；「余额」二字只是界面上的俗称，所有数字都来自 WorkBuddy2API 实例的状态接口（账号池的 `credits` 积分账本）。

单文件 exe，.NET Framework 4.8，无需 Python / Electron / 运行库。当前版本 **v1.1.0**，完整更新记录见 [CHANGELOG.md](CHANGELOG.md)。

<p align="center">
  <img src="docs/preview.png" width="380" alt="桌宠预览">
</p>

## 适配的积分体系：WorkBuddy2API

WorkBuddy2API（`workbuddy2api-panel`）把一组 WorkBuddy 账号做成账号池，对外提供 OpenAI 兼容接口；每个账号有自己的**积分**账本（当前积分、累计发放、分批到期、冷却/禁用、模型级限流）。桌宠就是这套积分账本的可视化看板，数据只走 WorkBuddy2API 的 HTTP 接口。

| WorkBuddy2API 字段（`/status`） | 含义 | 桌宠里的表现 |
| --- | --- | --- |
| `accounts[].credits` | 该账号当前可用积分 | 「余额」主数字（`countMode=available` 只合计可用号；`all` 为全部号） |
| `accounts[].credits_total` | 累计发放积分 | 明细「累计积分」；用于区分真实消耗与积分校正（见文末「积分口径」） |
| `accounts[].credits_expiring` | 服务端窗口内即将过期的可用积分小计（`expiring_soon` 默认 168h = 7 天） | N 天内到期提醒的主数据源（线上 `/status` 实际返回字段） |
| `accounts[].credits_earliest_expiry` / `credits_earliest_remaining` | 全部未来批次中最早一批的到期时刻与剩余 | 明细「最早到期」「该批剩余」；无 buckets 时用于非 7 天窗口的保守回落 |
| `accounts[].credits_expiry_buckets[]` | 各批积分的到期时间与剩余（可选；线上部署实例未返回） | 若任一账号带该字段，则 N 天内到期按 buckets 精确逐批汇总，优先于 `credits_expiring` |
| `accounts[].cooling` / `disabled` / `disabled_reason` | 冷却 / 禁用及原因（如 11140 上游限制） | 「健康 n/m」、冷却/禁用气泡、明细状态列与禁用原因 |
| `accounts[].auth_blocked` / `auth_failures` / `last_auth_error` | 账号级鉴权准入：被移出 healthy（如重验余额时上游 401 鉴权失败）；老实例无此字段 | 新状态「鉴权受阻」、橙红气泡、明细原因与鉴权失败次数、计入异常汇总、不计入可用积分 |
| `accounts[].last_auth_fail_at` / `last_auth_ok_at` | 最近鉴权失败 / 成功时刻 | 明细「最近异常」取业务 `last_err` 与鉴权失败中较新者；状态 tooltip 列两者 |
| `accounts[].token_usage` | 该账号累计 token 与请求数 | 明细「累计 token」「请求数」 |
| `accounts[].rate_limited_models[]` | 该账号在哪些模型上被限流、何时解 | 模型级限流气泡、明细「限流模型」列 |
| `model_locks[]` | 池级模型锁（`servable/total`、`state`） | 「全池锁死」红色告警、可出票数提示 |
| `credit_floor` / `daily_budget` | 积分保底值 / 今日预算（若有） | 保存在快照中；`daily_budget` 存在时「今日」优先取服务端值，否则本地账本累计 |
| `total` / `healthy` / `cooling` / `disabled` | 账号池汇总 | HUD「健康 n/m」与安全提醒 |

版本：按 WorkBuddy2API `1.13.0-panel` 的 `/status` 实测字段开发；`rate_limited_models`、`model_locks`、`daily_budget`、`auth_blocked`、`auth_failures`、`last_auth_error` 是可选键：老实例缺这些字段时，对应提醒会自动静默（鉴权字段缺省按未受阻），其余功能不受影响。`auth_blocked` 三个字段是线上部署实例新增、仓库面板源码快照里还没有的字段，按可选兼容处理。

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
- **到期提醒**：优先按 `credits_expiry_buckets` 逐批汇总；线上无 buckets 时回退账号级 `credits_expiring`（7 天窗口精确，含暂停/鉴权受阻等全部有限账号，企业版不限不计）。到期气泡、HUD 第三行、明细表头与 `balance-*.csv` 的 `expiring` 列同源；HUD 有异常计数时合并显示 `阻 1 · 停 2 · 到期 3,218`，气泡优先级 46 高于池汇总且只在实际显示后才进入 60 分钟冷却
- **账号状态同步**：按 WorkBuddy2API 同一口径显示每个号 `可用 / 禁用 / 鉴权受阻 / 暂停选号 / 熔断 / 连败降权 / 积分冷却 / 限流冷却`，并给出禁用/异常原因（会话失效 12153、风控 11140、人工禁用、重验余额 401 鉴权失败、积分不足、429 限流、WAF 403 等）；状态变化才提醒；上游 UTF-8→Latin-1 乱码在展示层修复、原文保留（见「账号状态与禁用/异常原因」）
- **池健康**：`healthy / total` 原样显示；异常汇总按派生状态（禁用 / 鉴权受阻 / 暂停 / 冷却降权）分别计数，不再把暂停算禁用、把降权算冷却、把鉴权受阻算可用；可用积分与可用账号数排除鉴权受阻号
- **模型级限流**：`rate_limit`（6004）与 `model_unavailable`（11102）分开提示；整池 `locked` 与 `starved` 区分，不把「没号服务」误报成模型锁死（见「模型级限流提醒」）
- **低余额告警**：积分合计低于 `lowBalanceWarn` 换警告表情（10 分钟不重复）
- **账号明细**：双击打开可排序表格，列为状态、原因/说明、限流/不可用模型、连败、成功/失败、最近成功/最近异常等；悬停看上游原文与双时钟
- **CSV 日志**：`logs/balance-yyyyMMdd.csv` 每轮一行；`logs/states-*.csv` 记状态变化；`logs/locks-*.csv` 记模型锁变化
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
| `expiryWarnDays` | 临期提醒天数，默认 7（与服务端 `expiring_soon=168h` 对齐，此时无 buckets 也精确）。`<7` 时无 buckets 仅按最早一批金额（下界）；`>7` 时 7 天内用 `credits_expiring`，更远只加已知最早一批（下界）；有 `credits_expiry_buckets` 时按本值精确逐批过滤 |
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
      "credits_expiring": 702,
      "credits_earliest_expiry": "2026-11-25T13:26:07+08:00",
      "credits_earliest_remaining": 161,
      "credits_expiry_buckets": [{ "date": "2026-11-25", "expires_at": "…", "remain": 161 }],
      "cooling": false, "disabled": false, "paused": false,
      "cool_kind": "soft_rate", "cool_remaining_sec": 0, "until": "0001-01-01T00:00:00Z",
      "reason": "", "disabled_reason": "",
      "breaker_until": "0001-01-01T00:00:00Z", "breaker_fails": 0,
      "degrade_until": "0001-01-01T00:00:00Z", "consecutive_fails": 0,
      "success_count": 6, "err_total": 0, "last_success": "…", "last_err": "…",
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

`rate_limited_models` / `model_locks`、`paused`、`cool_kind`、`cool_remaining_sec`、`breaker_*`、`degrade_*` 都是**可选键**：老实例缺字段时按旧口径回落（开启中无 `cool_kind` 时从 `reason` 关键词判断 `hard_credit`/`soft_rate`，熔断用 `breaker_until` 现算），不会报错；企业版 `credits_total = -1` 表示不限量。

`credits_expiry_buckets` 是**可选键**：线上部署版 `/status`（及 `/panel/api/overview`）实际不返回该字段（为 `null`/缺省），只返回 `credits_expiring` / `credits_earliest_expiry` / `credits_earliest_remaining`。桌宠到期汇总双路径：任一账号带 `credits_expiry_buckets[]`（哪怕是空数组）就只按 buckets 口径；否则回退 `credits_expiring`（`expiryWarnDays=7` 时精确等于服务端 7 天窗口内到期合计，含全部有限账号，企业版不限跳过）。`credits_earliest_remaining` 只是最早一批金额，不等于窗口内合计——例如 `153****9819` 最早一批 161，7 天内实际合计 702，明细「该批剩余」tooltip 会同时列出两者。

## 账号状态与禁用/异常原因（对齐 WorkBuddy2API）

桌宠不再只看 `cooling / disabled` 两个布尔量，而是按 WorkBuddy2API `pool.statusOf` + 面板 `renderAccounts()` 的同一套公式，从 `/status` 账号字段派生唯一状态：

```
bl   = breaker_until  - now     熔断剩余
dg   = degrade_until  - now     连败降权剩余
cool = max(cool_remaining_sec, bl, dg)

disabled       →  禁用（优先级最高）
auth_blocked   →  鉴权受阻（账号级硬性移出 healthy；优先于暂停/冷却）
paused         →  暂停选号
cool > 0       →  cool_kind=breaker / 熔断剩余占优           → 熔断
                  dg > cool_remaining_sec                     → 连败降权
                  cool_kind=hard_credit                       → 积分冷却
                  其他（soft_rate / unknown）                 → 限流冷却
否则           →  可用
```

| 状态 | 含义 | 气泡 / 颜色 |
| --- | --- | --- |
| 禁用 | 需人工解冻：会话失效、上游风控、人工禁用等；若同时 `auth_blocked`，tooltip 仍列出鉴权失败信息 | 红；`{昵称} 被禁用了：原因` |
| 鉴权受阻 | `auth_blocked=true`：例如重验余额时上游 401 鉴权失败（gateway HTML），被移出 `healthy`，需重新登录/刷新授权；`auth_failures` 周期自增只刷新次数，不重复弹泡 | 橙红；`{昵称} 鉴权受阻：重验余额：上游401鉴权失败（gateway HTML），需重新登录/刷新授权 · 已失败 N 次` |
| 暂停选号 | 退出选号，但照常签到 / 保活 / 刷余额；若同时 `auth_blocked`，按鉴权受阻显示并在 tooltip 注明已暂停 | 蓝灰；`已暂停选号（仍照常保号）` |
| 熔断 | `breaker_until` 未到期，连续失败触发的硬熔断 | 红；`连续失败熔断，X 后重试` |
| 连败降权 | `degrade_until` 未到期，降权中 | 黄；`连败降权，剩 X（连败 N 次）` |
| 积分冷却 | `hard_credit`：积分不足，冷却到次日 04:00 等签到 | 黄；`积分不足，冷却到 HH:mm 等签到` |
| 限流冷却 | `soft_rate`：429 / WAF 403 等短冷却 | 黄；`上游限流(429)，剩 X` |
| 可用 | 正常出票；仅被模型级限流的号账号整体仍是可用 | 绿；恢复时 `已解冻 / 鉴权恢复正常了 / 恢复正常了` |

**原因翻译**（`reason` / `disabled_reason` 原文 → 中文；tooltip 与 `states-*.csv` 保留原文）：

| 上游原文特征 | 显示 |
| --- | --- |
| `12153 session dead` | 会话失效(12153)，需重新登录 |
| `refresh session dead` | 刷新令牌失效，需重新登录 |
| `11140` + `restricted` / `request illegal` | 上游风控限制(11140)，需在 WorkBuddy 内申诉 |
| `manual` / `手工禁用` | 人工禁用 |
| `429 rate limit` | 上游限流(429) |
| `waf 403 block` | 网关 WAF 拦截(403) |
| `auth_blocked` 的 `last_auth_error` 含「重验余额」+`401` | 重验余额：上游401鉴权失败（gateway HTML），需重新登录/刷新授权 · 已失败 N 次 |
| `last_auth_error` 其他含 `401` | 上游鉴权失败(401)，需重新登录/刷新授权 · 已失败 N 次 |
| `auth_blocked=true` 但无 `last_auth_error` | 鉴权受阻（上游未给原文）· 已失败 N 次 |
| `余额不足` / `insufficient` | 积分不足，等签到恢复 |
| `consecutive failures` | 连续失败降权 |
| 其他 | 原文截断 32 字（完整原文在 tooltip / 日志） |

**关键口径**

- `reason` 只在状态为「禁用」或冷却类时展示；状态「可用」时上游残留的旧 `reason` 一律忽略（旧实例实测出现过 `cooling=false` 却仍带 `reason:"429 rate limit"`，不再误报成异常）。
- 鉴权受阻只信 `auth_blocked=true`，不靠 `consecutive_fails` / `last_auth_fail_at` 推断；`auth_blocked=false` 时 `last_auth_error` / `auth_failures` 只是历史，不判异常、不进原因列。`last_auth_fail_at` 每轮刷新与 `auth_failures` 周期自增都不参与差集，不会重复弹泡或刷状态行。
- 乱码修复（`src/TextRepair.cs`）：上游部分字符串是「UTF-8 字节被按 Latin-1 解码」（如 `莫扎特` → `è«æä¹`、401 错误文案）；仅当整串都在 Latin-1 区、严格 UTF-8 重解码成功且结果含 CJK 时用于**显示**（明细昵称、原因、气泡、`states-*.csv` 的 nickname/reason）；`raw_reason`、tooltip 原文保留原始值，不二次转换正常中文/英文/ASCII。
- 状态差集：只报种类变化（或冷却截止时刻延后超过 3 秒抖动），剩余时间自然流逝不报；启动首轮只 seed 不补报；同一账号同一状态 30 秒内不重复。鉴权受阻优先级 92（禁用95 > 鉴权受阻92 > 全池锁死90 > 熔断85 > 积分冷却70 > 限流/降权65 > 暂停55 > 恢复50），消失时绿泡 `鉴权恢复正常了`。
- 派生计数：`DerivedDisabled / DerivedAuthBlocked / DerivedPaused / DerivedCooling / DerivedAvailable` 五者互斥、和为账号数；`DerivedAvailable`（以及 `CreditsAvailable`、`AccountsAvailable`）**不含鉴权受阻号**。`CreditsSum / CreditsTotalSum` 仍统计全部有限积分号（冻结积分还在账本上，不能从消耗/到账判定里删掉）；可用积分主数字与「总」的差即冻结/不可用积分。
- HUD 第三行有异常时显示 `禁 d · 阻 b · 停 p · 冷 c`（只列非零派生计数）；右侧 `健康 h/t` 仍按 `/status` 根汇总原样展示，不互相反推（旧实例曾出现根 `healthy=12/16` 而 16 个号 `cooling/disabled` 全为 false；新实例的 `healthy=12/15` 则正好等于 15 − 3 个 `auth_blocked`）。汇总气泡只在异常集合（uid=kind 签名）变化或启动 seed 时出现一次，受 `lockCooldownSeconds` 节流；`auth_failures` 自增不会让汇总每 5 分钟重复弹。
- 明细窗口列：`昵称 | 区域 | 状态 | 原因/说明 | 限流/不可用模型 | 当前积分 | 累计积分 | 最早到期 | 该批剩余 | 连败 | 成功/失败 | 最近成功 | 最近异常 | 累计 token | 请求数`；行色 禁用=深红、鉴权受阻=橙红 `(200,80,40)`、暂停=蓝灰、冷却类=琥珀。旧的「禁用时间」列已删除——WorkBuddy2API 没有该字段。原因/说明为空显示 `—`；表头含 `鉴权受阻 N`，`限流模型 N` 按 (域, 模型) 去重。
- 「最近异常」= `last_err` 与 `last_auth_fail_at` 中较新的有效时间（鉴权受阻号 `last_err` 常为零，不能显示 `—`）；tooltip 分列「最近业务失败 / 最近鉴权失败 / 最近鉴权成功」。`auth_failures` 不混入业务 `连败` 或 `成功/失败`（`连败` 的 tooltip 另列独立鉴权失败次数）。
- 企业版 `credits_total = -1` 显示「不限」，不计入 `累计发放` 与可用积分合计。
- 日志：`logs/states-yyyyMMdd.csv`，列 `time,event,uid,nickname,realm,from,to,kind,reason,until,raw_reason`，`event ∈ added/changed/removed`，`kind=auth_blocked` 时 `reason` 是解码后的中文、`raw_reason` 是原始 `last_auth_error`；启动 seed 不写。

## 模型级限流提醒

模型级限流是**独立维度**：账号整体可用，只是某个模型暂时不能出票。

| 事件 | 表现 |
| --- | --- |
| 账号级 `rate_limit`（6004）新增 | 黄气泡「{昵称} 的 {模型} 被限流，{until} 起网关重试，还能用 2/4 个号出票」 |
| 账号级 `model_unavailable`（11102）新增 | 黄气泡「{昵称} 的 {模型} 模型不可用(11102)，X 后重新探测」——不是限流 |
| 池级 `state=locked` | 红气泡「{模型}（域）整池被模型限流挡住，最早 {unlock_at} 解」+ 抖动，主数字转红 |
| 池级 `state=starved` | 黄气泡「{模型}（域）此刻没号可服务（账号冷却/占满），不是模型锁」——不染红 |
| 锁解开 | 绿气泡「{模型} 解锁啦，又能出票了」/「模型重新可用了」 |
| 多号受影响（≥`lockWarnMinAccounts`） | 每 `lockCooldownSeconds` 最多一次汇总提醒 |

双时钟（面板 `rateLimitMeta` 同款）：`until` 是**网关最早重试**时刻（封顶），`reset_at` 是**上游称恢复**时刻；两者都有且 `until < reset_at` 时，明细 tooltip 同时写出两者与各自倒计时，表格短文本按网关口径倒计时。`kind=model_unavailable` 只显示「11102 不可用 · 剩 X / 等重新探测」，不写「限流」。

锁集合按 `uid|域|模型` 做差集，只报新增/消失；启动 seed 不补报（例外：一开机就是 `locked` 会报一次）。

- **HUD**：有账号级锁时第三行 `锁 N · {最早截止} 解`；`locked` 时主数字转红
- **明细**：「限流/不可用模型」列，例如 `deepseek-v4.1-flash(6004 限流 · 剩 1时31分)`、`glm-5.3(11102 不可用 · 剩 20分00秒)`；tooltip 给原文与双时钟；表头「限流模型 N」按 (域, 模型) 去重计数
- **日志**：`logs/balance-*.csv` 末尾两列 `locked_accounts,model_locks`（旧文件走旧列格式）；`logs/locks-*.csv` 单记锁事件

```
time,event,uid,nickname,realm,model,until,reset_at,reason
2026-12-03 23:10:48,added,demo-pet,演示号,global,deepseek-v4.1-flash,2026-12-03T23:38:48+08:00,,demo: 6004 model rate limit
```

### 离线演练

不连网、不碰线上池，用 `fixtures/` 里的脱敏快照回放（字段与真实 `/status` 一致，账号昵称已替换为 `acct-*`）：

```bat
:: 全状态覆盖：禁用(12153/11140/人工)、暂停、积分冷却、限流冷却、熔断、连败降权、可用、11102、企业版不限，以及模型锁 locked/starved/partial
DeepSeekPet.exe --fixture fixtures\status-mixed.json

:: 鉴权受阻（auth_blocked）+ 乱码修复：莫扎特 401 鉴权失败、禁用+鉴权、暂停+鉴权、auth_blocked=false 历史忽略、老字段缺失兼容
DeepSeekPet.exe --fixture fixtures\status-authblocked.json

:: 到期提醒（真实 /status 无 buckets，回退 credits_expiring）：多批快到期、最早一批≠窗口合计、暂停/鉴权受阻也计、企业版/远期/窗口外排除
DeepSeekPet.exe --fixture fixtures\status-expiring.json

:: 1 个（或 2 个）号被限流在 deepseek-v4.1-flash
DeepSeekPet.exe --fixture fixtures\status-locked.json

:: 再叠一把 6 秒后出现、9 秒后消失的演示锁，走完 added / removed
DeepSeekPet.exe --fixture fixtures\status-locked.json --demo-lock

:: 全池锁死的红色告警
DeepSeekPet.exe --fixture fixtures\status-full.json
```

也可以直接双击 `离线演练.bat`。演练前先退出正在跑的桌宠（全局互斥量，同时只能一个实例）；把 `pollSeconds` 调成 5 更容易看到事件切换。`status-mixed.json` 的时间锚点是 `2026-12-24 12:00 +08:00`，过期后冷却类会自动回落为「可用」；`status-authblocked.json` 的锚点是 `2026-12-24 22:00 +08:00`；`status-expiring.json` 的锚点是 `2026-12-25 12:00 +08:00`（其边界账号 `2027-01-01 12:00` 正好卡在 7 天整，按实时时钟回放时会因超过 deadline 而不计入，属预期；单测按固定锚点断言 1,142）；`tests/StatusDeriveTest.cs` 分别固定用这些时刻断言。`status-authblocked.json` 的昵称与 401 错误文案故意保存为上游实际返回的 UTF-8→Latin-1 乱码形态，用来验证展示层修复。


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
│  ├─ StatusClient.cs       HTTP 拉取 + 快照解析（含 model_locks / rate_limited_models / auth_blocked 等账号状态字段）
│  ├─ AccountState.cs       账号状态派生 + 鉴权受阻/禁用/冷却原因翻译（对齐 WorkBuddy2API 面板口径）
│  ├─ TextRepair.cs         展示层乱码修复（UTF-8 被按 Latin-1 解码的昵称/错误文案，原文不改）
│  ├─ ModelLock.cs          模型级限流锁结构、时间解析、剩余时间/双时钟文本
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
├─ fixtures/                离线演练快照：status-mixed / status-authblocked / status-expiring / status-locked / status-clear / status-full
├─ tests/                   DayLedgerTest.cs、StatusDeriveTest.cs + 样例日志（自测用）
├─ build.ps1
├─ 启动桌宠.vbs  调试启动.bat  离线演练.bat
├─ 安装开机自启.vbs  卸载开机自启.vbs
├─ LICENSE
├─ CHANGELOG.md             版本更新记录（当前 v1.1.0）
└─ docs/                    截图
```

## 实现要点

- **透明**：`WS_EX_LAYERED` + `UpdateLayeredWindow`，先合成到 `Format32bppPArgb` 位图，再拷进 DIB Section，PNG 边缘是真透明（不是色键）
- **点击穿透**：`WM_NCHITTEST` 查 4×4 采样的 alpha 掩码，透明处返回 `HTTRANSPARENT`
- **拖动**：定时器读 `GetAsyncKeyState(VK_LBUTTON)` 跟踪，避免丢失鼠标捕获；松手按位移区分拖动与点击
- **零依赖**：HTTP 用 `HttpClient`（显式 `UseProxy = false`，避免首次请求代理探测卡 30 秒），JSON 自己解析
- **绘制**：GDI+ 合成 → 20 fps 重绘；文字 `AntiAlias`，气泡/飘字带描边
- **状态口径**：`AccountState.Derive` 一处派生（含新增 `auth_blocked` 准入与 `TextRepair` 展示修复），明细/气泡/HUD/日志共用；`Snapshot.Parse(json, days, now)` 可注入时间，单测用固定时钟
- **鉴权受阻**：`auth_blocked` 只信上游布尔值；`auth_failures`/`last_auth_fail_at` 周期刷新不进差集（不重复弹泡/刷状态行），只刷新原因次数与「最近异常」；`auth_blocked=false` 时历史鉴权字段不判异常
- **到期汇总双路径**：`StatusClient.Parse` 见任一账号带 `credits_expiry_buckets[]` 就逐批精确过滤；否则回退 `credits_expiring`（7 天精确）/ `credits_earliest_remaining`（非 7 天下界），企业版不限跳过。`Snapshot.ExpiringRemain` 一处计算，HUD/气泡/明细表头/`balance-*.csv` 的 `expiring` 共用；HUD 第三行不再二选一，Lock 行宽度够时追加、异常行合并 `· 到期 X`（太宽自动去空格压缩）；`ShowBalloon` 返回 bool，到期气泡 prio 46 且被更高优先级拒绝时不消耗 60 分钟冷却
- **日志兼容**：`balance-*.csv` 表头探测旧列；`states-*.csv` / `locks-*.csv` 独立文件，只追加不改旧数据

## 素材与许可

- 桌宠形象、动作帧来自 [mdd111/deepseek-dafeiyu-pet](https://github.com/mdd111/deepseek-dafeiyu-pet) 的 `sprites/` 目录，按原仓库许可使用
- 代码：MIT，见 [LICENSE](LICENSE)

### 积分口径（WorkBuddy2API）

界面上的「余额」指的就是 WorkBuddy2API 的**积分**（`accounts[].credits`）。`accounts[]` 里每个 WorkBuddy 账号都有 `credits`，但状态可能不正常：

| 状态（`AccountState.Derive` 派生） | 是否计入主数字（`countMode=available`） |
| --- | --- |
| 可用（**含仅被模型级限流的号**：账号整体仍能出票） | ✅ 计入 |
| 禁用 / **鉴权受阻** / 暂停选号 / 熔断 / 连败降权 / 积分冷却 / 限流冷却 | ❌ 排除（鉴权受阻号已移出 healthy、积分冻结；暂停号仍保号但暂不接流量；连败降权到期前也不可用） |
| `credits = 0` 但状态可用 | ✅ 计入（就是 0） |
| 企业版 `credits_total = -1`（不限量） | ❌ 不参与合计，明细显示「不限」 |

右上角「总 X」是全部有限积分账号的合计（不含企业版不限量）；主数字是派生状态为「可用」的账号积分（排除鉴权受阻号）。两个数字一起看就知道被禁用/鉴权受阻/暂停/冷却/降权的号占了多少——例如 2026-12-24 22:39 实测池：总 21,629、三个 `auth_blocked` 号冻结 7,244 积分，真实可用 14,384。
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

状态口径自测：`tests\StatusDeriveTest.cs`（固定时钟 2026-12-24 12:00 / 22:00 / 2026-12-25 12:00，覆盖 8 种状态含鉴权受阻、优先级、老实例回落、双时钟、11102、企业版、残留 reason 门控、`auth_failures` 自增不改变状态、乱码修复、可用积分排除鉴权受阻号；到期汇总覆盖 7 天精确 1142、3 天下界 416、14 天下界 2346、企业版/远期/窗口外排除、buckets 优先含空数组，共 77 项断言）：

```powershell
csc /target:exe /out:tests\StatusDeriveTest.exe /r:System.dll /r:System.Core.dll /r:System.Net.Http.dll `
    tests\StatusDeriveTest.cs src\Json.cs src\ModelLock.cs src\TextRepair.cs src\AccountState.cs src\StatusClient.cs
tests\StatusDeriveTest.exe fixtures\status-mixed.json
```