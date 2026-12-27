# 更新日志（Changelog）

本项目遵循 [语义化版本](https://semver.org/lang/zh-CN/)：`主版本.次版本.修订号`。当前最新版本：**v1.1.0（2026-12-27）**。

---

## v1.1.0 · WorkBuddy2API 账号状态 / 鉴权受阻 / 到期提醒完整版（2026-12-27）

相对 `v1.0.0`（2026-10-26 首发）的全部变化。发布包：`DeepSeekPet-v1.1.0.zip`（`DeepSeekPet.exe` + 运行时资源 + 离线夹具 + 文档，**不含** `config.json` / 日志 / 测试产物）。

### 新增功能

#### 1. 账号状态同步（对齐 WorkBuddy2API）

- 新增 `src/AccountState.cs`：按 WorkBuddy2API `pool.statusOf` + 面板 `renderAccounts()` 同口径，从 `/status` 账号字段派生唯一状态：
  `可用 / 禁用 / 鉴权受阻 / 暂停选号 / 熔断 / 连败降权 / 积分冷却 / 限流冷却`。
- 派生优先级：
  `disabled` → 禁用；
  `auth_blocked` → 鉴权受阻；
  `paused` → 暂停选号；
  `breaker_until` 未到期 / 熔断剩余占优 → 熔断；
  `degrade_until` 占优（`dg > cool_remaining_sec`）→ 连败降权；
  `cool_kind=hard_credit` → 积分冷却（显示「积分冷却 · 到 HH:mm」）；
  其余 `cool_kind` → 限流冷却；
  否则可用。
- 原因翻译：`12153 session dead`、`refresh session dead`、`11140` 风控、`manual`/手工禁用、`429 rate limit`、`waf 403 block`、`余额不足`/`insufficient`、`consecutive failures` 等；`reason` 只在禁用/冷却状态展示，状态可用时忽略上游残留旧 `reason`。
- 状态事件差集：只报种类变化或冷却截止时刻延后超过 3 秒抖动，剩余时间自然流逝不报；启动首轮只 seed 不补报；同号同状态 30 秒节流。
- 状态气泡与优先级：禁用 95、鉴权受阻 92、全池模型锁死 90、熔断 85、积分冷却 70、限流/降权 65、暂停 55、恢复 50；恢复时按来源显示「已解冻 / 鉴权恢复正常了 / 恢复正常了」。
- 新增 `logs/states-yyyyMMdd.csv`：列 `time,event,uid,nickname,realm,from,to,kind,reason,until,raw_reason`，`event ∈ added/changed/removed`；`reason` 为翻译后的中文，`raw_reason` 保留上游原文。
- 新增 `auth_blocked / auth_failures / last_auth_error` 可选字段解析：
  - 新增状态「鉴权受阻」：被移出 `healthy`、不能出票，但 `cooling/disabled` 仍为 `false`；原因翻译例：`重验余额：上游401鉴权失败（gateway HTML），需重新登录/刷新授权 · 已失败 N 次`。
  - `DerivedAuthBlocked` 单独计数；`DerivedAvailable / AccountsAvailable / CreditsAvailable` 排除鉴权受阻号；`CreditsSum / CreditsTotalSum` 仍为全部有限积分（冻结积分不会从消耗/到账判定里消失）。
  - `auth_failures` 周期自增、`last_auth_fail_at` 刷新**不**参与差集：只刷新原因次数与明细「最近异常」，不重复弹泡、不刷状态行。
  - 池异常汇总按 `uid=kind` 集合签名 + `lockCooldownSeconds` 节流，`auth_failures` 自增不再导致汇总重复弹。
- 新增 `src/TextRepair.cs`：展示层修复上游「UTF-8 字节被按 Latin-1 解码」的双重编码乱码（如昵称 `莫扎特`、`迷`、401 错误文案）；仅当整串处于 Latin-1 区、严格 UTF-8 重解码成功且含 CJK 时生效，原始字符串与 `raw_reason` 不改。
- HUD 第三行改为派生异常计数 `禁 d · 阻 b · 停 p · 冷 c`（只列非零）；主数字只在 `locked` / 低余额时标红，暂停、冷却、鉴权受阻不染红。

#### 2. 账号明细窗口重构

- 15 列：`昵称 | 区域 | 状态 | 原因/说明 | 限流/不可用模型 | 当前积分 | 累计积分 | 最早到期 | 该批剩余 | 连败 | 成功/失败 | 最近成功 | 最近异常 | 累计 token | 请求数`。
- 表头：`余额合计 / 累计发放 / 健康 h/t / 禁用 / 鉴权受阻 / 暂停 / 冷却·降权 / 限流模型 / N 天内到期 / 更新于`；`限流模型 N` 按 `(域, 模型)` 去重计数，不按锁号数。
- 行色：禁用深红 `(150,60,60)`、鉴权受阻橙红 `(200,80,40)`、暂停蓝灰 `(90,110,150)`、熔断/降权/积分冷却/限流冷却琥珀 `(170,130,20)`；可用但 `credits<=0` 淡红。原因/说明为空显示 `—`。
- 企业版 `credits_total = -1` 显示「不限」，不计入累计发放与可用积分合计。
- Tooltip：原因/说明保留原文并列出剩余时间、连续失败/熔断/连续软冷却；鉴权受阻列出「鉴权失败原文（解码后）/ 已失败次数 / 最近鉴权失败 / 最近鉴权成功」；禁用+鉴权、暂停+鉴权、禁用原因与鉴权信息同时列；模型锁给原文 + `直到` / `reset_at` 双时钟；「最早到期 / 该批剩余」给最早一批 + 窗口内到期合计（`credits_expiring`）。
- 「最近异常」取业务 `last_err` 与鉴权 `last_auth_fail_at` 中较新的有效时间；`auth_failures` 独立计数，不混入业务 `连败` / `成功失败`。
- 删除上游并不存在的「禁用时间」假列。

#### 3. 积分到期提醒（真实字段修复 + 展示增强）

- 汇总双路径：
  - 任一账号带 `credits_expiry_buckets[]`（含空数组）→ 按本地 `expiryWarnDays` 逐批精确过滤（`expires_at ∈ [now-1d, now+days]`）；
  - 否则回退线上真实字段 `credits_expiring / credits_earliest_expiry / credits_earliest_remaining`：
    - `expiryWarnDays = 7`（默认，匹配服务端 `expiring_soon=168h`）：累加 `credits_expiring`（要求最早到期缺失或 ≤ deadline），精确；
    - `< 7` 天：按最早一批 `credits_earliest_remaining` 取保守下界；
    - `> 7` 天：`credits_expiring` + 远期账号最早一批下界；
    - 企业版 `credits_total=-1` 跳过；暂停/鉴权受阻/禁用等有限账号仍计入（冻结积分同样会到期）。
- 到期气泡：启动后首轮即弹「N 天内到期的额度 X，别浪费呀」，优先级 46（高于池异常汇总 45、低于单号事件 50+）；`ShowBalloon` 返回是否真正显示，只有实际显示才消耗 60 分钟冷却，被更高优先级拒绝后下一轮自动补弹。
- HUD 第三行不再互斥：无异常显示 `N天到期 X`；有异常合并且紧凑显示如 `阻 1 · 停 2 · 到期 3,218`（宽度不够自动去空格压缩）；Lock 行存在且宽度够时追加到期。
- 明细表头 `N 天内到期 X` 恢复真实值；`balance-*.csv` 的 `expiring` 列恢复真实值。
- 离线夹具 `fixtures/status-expiring.json`（8 号：多批 702/最早 161、148/18、鉴权受阻 237、暂停 5、边界 50、窗口外 77、远期 1127、企业版 500）。

#### 4. 模型级限流提醒（6004 / 11102）

- 新增 `src/ModelLock.cs`：解析账号级 `rate_limited_models[]` 与池级 `model_locks[]`；按 `uid|域|模型` 做差集提醒。
- 区分 `rate_limit`（6004，限流）与 `model_unavailable`（11102，上游无此模型/不可用，提示「不是账号被限流」）；账号与模型锁的 `until` 与 `reset_at` 双时钟（网关最早重试 vs 上游称恢复）。
- 池级 `locked`（整池无可服务号，红色高优告警）与 `starved`（此刻无号可服务，不是模型锁，黄色提示）区分；`partial` 仅提示可服务数。
- 明细「限流/不可用模型」列：`6004 限流 · 剩 X` / `11102 不可用 · 剩 X`，tooltip 原文与双时钟；`logs/locks-yyyyMMdd.csv` 记录 added/removed。
- 新增 `--demo-lock` 演示锁、`--fixture <json>` 离线回放、`离线演练.bat` 与 `fixtures/` 六份脱敏快照（mixed/authblocked/expiring/locked/full/clear）。

#### 5. 积分口径、今日消耗与稳定性

- 余额双口径：`countMode=available` 主数字为可用号积分、右上角显示全部号积分；`all` 互换；两者差值即被禁用/鉴权受阻/暂停/冷却/降权号占用的积分。消耗/到账判定始终按「总」计算。
- 新增 `src/DayLedger.cs`：「今日消耗」按当天 00:00 起算，跨天自动归零，重启从 `logs/balance-<今天>.csv` 恢复；积分校正（`credits_total` 同时变化）不算消耗。
- `logs/balance-*.csv` 维持 12 列兼容；`logs/states-*.csv`、`logs/locks-*.csv` 独立追加。
- 账号数量不再假定 40，欢迎语、HUD、明细全部按接口实际返回数量显示。
- 面板随 DPI/缩放同步；动画改为时间驱动，状态切换交叉淡化，拖拽惯性/倾斜、摸头/捏脸、定时主动搭话。
- `build.ps1` 一键构建（自动停旧进程 → `csc` 编译 `src\*.cs` → 输出单文件 exe）。

### 修复的 Bug

| # | 问题 | 修复 |
|---|---|---|
| 1 | **积分到期提醒完全不显示**：只解析 `credits_expiry_buckets`，线上 `/status` 不返回该字段，导致 `ExpiringRemain` 恒为 0，HUD/气泡/明细表头/CSV `expiring` 全部为 0 | 到期汇总双路径（buckets 优先；否则回退 `credits_expiring` / 最早批次字段），见上 |
| 2 | 到期气泡在启动时被池异常汇总气泡吞掉，且冷却时间被提前写入，静默 60 分钟 | `ShowBalloon` 返回 bool，仅在真正显示后写 `_expiryWarnAt`；优先级提到 46 |
| 3 | HUD 第三行被异常计数或 Lock 行占满，有异常时永远看不到到期提醒 | 异常行合并 `· 到期 X`、Lock 行宽度允许时追加；太宽自动去空格压缩 |
| 4 | 明细「该批剩余」显示最早一批（如 161），被误认为窗口内全部快到期金额（实际 702） | 最早到期/该批剩余 tooltip 增列「最早一批…剩余」+「N 天内到期合计…（credits_expiring）」 |
| 5 | 鉴权受阻号被误判为「可用」：`auth_blocked=true` 但 `cooling/disabled=false`，导致 `healthy=12/15` 却 15 行全可用 | 新增 `AuthBlocked` 状态、派生计数、异常汇总、日志与气泡；不再用根计数覆盖账号派生 |
| 6 | 可用积分/可用账号数把鉴权受阻号的冻结积分算进去（实测多算 7,244，约 33.5%） | `DerivedAvailable / AccountsAvailable / CreditsAvailable` 排除鉴权受阻；总积分口径不变 |
| 7 | `auth_failures` 周期 +1、`last_auth_fail_at` 每轮刷新会引发重复气泡或状态刷屏 | 差集只看 `Kind/Until`；池汇总按 `uid=kind` 集合签名；鉴权次数只刷新行内文本 |
| 8 | 上游昵称与中文错误文案乱码（`莫扎特` 显示成 `è«æä¹`、401 错误成 `é‡…`） | `TextRepair` 严格展示层修复；原始值与 `raw_reason` 保留 |
| 9 | 鉴权受阻号 `last_err` 常为零，明细「最近异常」显示 `—`，掩盖正在反复失败的 401 | 「最近异常」改取 `last_err` 与 `last_auth_fail_at` 较新者；tooltip 分列业务/鉴权 |
| 10 | 残留旧 `reason` 被显示在可用号上（旧实例 `cooling=false` 仍带 `429 rate limit`） | 只有禁用/冷却状态才读取并展示 `reason`，可用号一律忽略 |
| 11 | 根计数/派生口径混用：暂停号算禁用、连败降权算冷却，HUD 与明细和面板不一致 | 统一用 `AccountState.Derive` 一处派生；根 `healthy/total` 仅展示，派生计数按 8 状态互斥统计，HUD 与明细共用同一口径 |
| 12 | 明细旧列「禁用时间」是上游不存在字段；原因空显示空白；限流模型数按锁号数；`6004` 文案缺前缀；积分冷却显示倒计时与方案不符；行色偏差 | 删除假列；空原因 `—`；模型数按 `(域,模型)` 去重；补 `6004 限流`；积分冷却改「到 HH:mm」；行色精确对齐 |
| 13 | `11102 model_unavailable` 曾被当限流；池 `starved` 与 `locked` 不分 | 新增 `ModelLock` 区分 `rate_limit` / `model_unavailable` 与 `locked/starved/partial` |
| 14 | 「累计」被当成今日消耗；积分校正被误算消耗；跨天不归零 | `DayLedger` 按当日 CSV + `(credits_sum, credits_total)` 联合判定：校正不算消耗、跨天归零、重启恢复 |
| 15 | `config.json` 写盘尾部多余逗号导致 JSON 不合法 | 配置写入格式修复并保持向后兼容 |
| 16 | VBS 脚本含非 ASCII 字符导致 Windows Script Host `800A0409` 字符串编码错误 | VBS 脚本改为纯 ASCII |
| 17 | 硬编码账号数 40，接口返回其他数量时欢迎语/统计错位 | 按接口实际账号数动态显示 |

### 兼容与升级说明

- **配置**：无需新增配置项；沿用现有 `config.json`（`apiUrl / token / pollSeconds / expiryWarnDays / countMode / lockWarn / lockWarnMinAccounts / lockCooldownSeconds / lockShowInHud / lockSound` 等）。`expiryWarnDays` 保持默认 7 时到期汇总精确；改为其他天数且服务端不返回 `credits_expiry_buckets` 时，只能给保守下界（README 已写明）。
- **可选字段**：`auth_blocked / auth_failures / last_auth_error`、`paused / cool_kind / cool_remaining_sec / breaker_* / degrade_*`、`rate_limited_models / model_locks / daily_budget`、`credits_expiring / credits_earliest_* / credits_expiry_buckets` 全部按可选键处理；老实例缺字段时对应功能自动静默或回落到旧口径，不会报错。企业版 `credits_total = -1` 显示「不限」。
- **日志**：`balance-*.csv` 12 列格式不变（旧行可被 `DayLedger` 正确识别，旧版写入的校正行可按列规则跳过）；新增 `states-*.csv` 与 `locks-*.csv`，只追加不改旧数据。旧版在到期修复前写入的 `expiring=0` 历史行无法回溯，重启后新行正确。
- **离线夹具时间锚点**：`status-mixed.json` 2026-12-24 12:00、`status-authblocked.json` 2026-12-24 22:00、`status-expiring.json` 2026-12-25 12:00（+08:00）；过期回放属正常现象，单测固定时钟。
- **自测**：
  ```powershell
  csc /target:exe /out:tests\StatusDeriveTest.exe /r:System.dll /r:System.Core.dll /r:System.Net.Http.dll `
      tests\StatusDeriveTest.cs src\Json.cs src\ModelLock.cs src\TextRepair.cs src\AccountState.cs src\StatusClient.cs
  tests\StatusDeriveTest.exe fixtures\status-mixed.json   # 77 PASS / 0 FAIL
  csc /target:exe /out:tests\DayLedgerTest.exe /r:System.dll /r:System.Core.dll tests\DayLedgerTest.cs src\DayLedger.cs
  tests\DayLedgerTest.exe tests\data\balance-20261218.csv   # ALL PASS
  ```

### 发布验证（v1.1.0）

- `StatusDeriveTest`：77 PASS / 0 FAIL（8 状态、优先级、老实例回落、双时钟、11102、企业版、残留 reason 门控、乱码修复、auth_failures 自增不改变状态、buckets 优先/空数组优先、到期 7d=1142/5、3d=416/3、14d=2346/7 等）。
- `DayLedgerTest`：ALL PASS。
- 离线实跑：到口气泡（正常池与异常池均弹出，不再被汇总吞）、HUD `阻 1 · 停 1 · 到期 1,092`、`balance` 行 `expiring=1092`、`states-*.csv` 鉴权状态事件与 `raw_reason` 保留原始乱码。
- 线上实测：`state seed total=14 disabled=0 authblocked=1 paused=2 cooling=0 available=11`，明细表头 `7 天内到期 3,218`，`balance-20261225.csv` `expiring=3218`，莫扎特行解码为「莫扎特」并显示「鉴权受阻」与 401 原因。
- 构建产物：`DeepSeekPet.exe`，265,216 字节，.NET Framework 4.x / C# 5（`csc.exe`）编译，无第三方依赖。

---

## v1.0.0 · DeepSeek 池余额桌宠首发（2026-10-26）

- 透明置顶桌宠，GDI+ 合成 20fps，PNG 逐像素 alpha，透明处点击穿透
- 每 30 秒拉取一次 `/status`，显示 40 个账号积分合计
- 消耗即时提醒：红色飘字 + 抖动 + 表情切换 + 漫画气泡 + 提示音 + CSV 记录
- 三套皮肤可切：奶白手账 / 深蓝夜幕 / 极简无框
- 临期额度、低余额、冷却/禁用账号提醒
- 双击查看账号明细表，右键菜单，托盘图标
- 开机自启脚本
