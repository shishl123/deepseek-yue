using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DshPet;

// 控制台自测：
//   csc /target:exe /out:StatusDeriveTest.exe /r:System.dll /r:System.Core.dll /r:System.Net.Http.dll tests\StatusDeriveTest.cs src\Json.cs src\ModelLock.cs src\AccountState.cs src\StatusClient.cs
// 用法：StatusDeriveTest.exe [fixtures\status-mixed.json]   （固定时间基准 2026-12-24 12:00:00 本地时间）
internal static class StatusDeriveTest
{
    static int _fail;

    static void Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "   " + detail);
        if (!ok) _fail++;
    }

    static AccountInfo Find(Snapshot sn, string uid)
    {
        foreach (AccountInfo a in sn.Accounts) if (a.Uid == uid) return a;
        return null;
    }

    static void Expect(Snapshot sn, DateTime now, string uid, AccountKind kind, string shortLabel, string reasonContains)
    {
        AccountInfo a = Find(sn, uid);
        if (a == null) { Check(uid + " exists", false, "not found"); return; }
        AccountState st = AccountState.Derive(a, now);
        bool ok = st.Kind == kind && st.ShortLabel == shortLabel && st.ReasonText.IndexOf(reasonContains, StringComparison.Ordinal) >= 0;
        Check(uid, ok, "kind=" + st.Kind + " short=" + st.ShortLabel + " reason=[" + st.ReasonText + "] rem=" + st.RemainingSec);
    }

    static int Main(string[] args)
    {
        string path = args.Length > 0 ? args[0] : Path.Combine("fixtures", "status-mixed.json");
        if (!File.Exists(path))
        {
            Console.WriteLine("fixture not found: " + path);
            return 2;
        }
        DateTime now = new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Local);
        string json = File.ReadAllText(path, Encoding.UTF8);
        Snapshot sn = Snapshot.Parse(json, 7, now);
        Console.WriteLine("parsed total=" + sn.Total + " healthy=" + sn.Healthy + " accounts=" + sn.Accounts.Count);
        Check("accounts parsed = 14", sn.Accounts.Count == 14, "got " + sn.Accounts.Count);

        // ---------- 派生状态：九种标签 + 老实例回落 ----------
        Expect(sn, now, "acc-disabled-12153", AccountKind.Disabled, "禁用", "会话失效(12153)");
        Expect(sn, now, "acc-disabled-11140", AccountKind.Disabled, "禁用", "上游风控限制(11140)");
        Expect(sn, now, "acc-disabled-manual", AccountKind.Disabled, "禁用", "人工禁用");
        Expect(sn, now, "acc-paused", AccountKind.Paused, "暂停选号", "暂停选号");
        Expect(sn, now, "acc-hard-credit", AccountKind.HardCredit, "积分冷却 · 到 04:00", "积分不足");
        Expect(sn, now, "acc-soft-rate", AccountKind.SoftRate, "限流冷却 · 1时02分", "上游限流(429)");
        Expect(sn, now, "acc-waf", AccountKind.SoftRate, "限流冷却 · 30分00秒", "WAF 拦截(403)");
        Expect(sn, now, "acc-breaker", AccountKind.Breaker, "熔断 · 15分00秒", "连续失败 5 次熔断");
        Expect(sn, now, "acc-degrade", AccountKind.Degraded, "连败降权 · 30分00秒", "连续失败 3 次");
        Expect(sn, now, "acc-stale-available", AccountKind.Available, "可用", "");
        Expect(sn, now, "acc-model-unavailable", AccountKind.Available, "可用", "");
        Expect(sn, now, "acc-enterprise", AccountKind.Available, "可用", "");
        Expect(sn, now, "acc-old-hard", AccountKind.HardCredit, "积分冷却 · 到 13:00", "积分不足");
        Expect(sn, now, "acc-old-soft", AccountKind.SoftRate, "限流冷却 · 45分00秒", "上游限流(429)");

        // 残留 reason 必须被状态门控：可用账号既不显示原因，也不带 RawReason
        AccountInfo stale = Find(sn, "acc-stale-available");
        AccountState staleSt = AccountState.Derive(stale, now);
        Check("stale reason gated", staleSt.ReasonText.Length == 0 && staleSt.RawReason.Length == 0 && staleSt.RemainingSec == 0,
            "reason=[" + staleSt.ReasonText + "] raw=[" + staleSt.RawReason + "]");

        // ---------- 计数与积分口径 ----------
        Check("derived disabled=3", sn.DerivedDisabled == 3, "" + sn.DerivedDisabled);
        Check("derived paused=1", sn.DerivedPaused == 1, "" + sn.DerivedPaused);
        Check("derived cooling=7", sn.DerivedCooling == 7, "" + sn.DerivedCooling);
        Check("derived available=3", sn.DerivedAvailable == 3, "" + sn.DerivedAvailable);
        Check("root healthy/total = 3/14", sn.Healthy == 3 && sn.Total == 14, sn.Healthy + "/" + sn.Total);
        Check("credits sum excludes unlimited = 2767", sn.CreditsSum == 2767, "" + sn.CreditsSum);
        Check("credits total excludes -1 = 5650", sn.CreditsTotalSum == 5650, "" + sn.CreditsTotalSum);
        Check("available credits = 920 (3 available)", sn.CreditsAvailable == 920 && sn.AccountsAvailable == 3, sn.CreditsAvailable + " / " + sn.AccountsAvailable);
        Check("enterprise credits_total=-1 marked unlimited", sn.UnlimitedAccounts == 1 && Find(sn, "acc-enterprise").CreditsTotal == -1, "" + sn.UnlimitedAccounts);

        // ---------- 模型级：池锁状态与账号锁双时钟 ----------
        ModelLock locked = sn.FullyLockedModel();
        ModelLock starved = sn.StarvedModel();
        Check("model_locks locked", locked != null && locked.Model == "deepseek-v4.1-flash" && locked.State == "locked", locked == null ? "null" : locked.Model + "/" + locked.State);
        Check("model_locks starved not locked", starved != null && starved.Model == "glm-5.3" && starved.State == "starved", starved == null ? "null" : starved.Model + "/" + starved.State);
        Check("model_locks partial parsed", sn.ModelLocks.Count == 3 && sn.ModelLocks[2].State == "partial", "count=" + sn.ModelLocks.Count);
        Check("account locks parsed = 2", sn.Locks.Count == 2, "" + sn.Locks.Count);

        ModelLock rl = stale.Locks.Count > 0 ? stale.Locks[0] : null;
        if (rl == null) { Check("dual clock lock exists", false, "no lock"); }
        else
        {
            string cell = rl.CellText(now);
            string detail = rl.DetailText(now);
            Check("rate_limit cell", cell == "6004 限流 · 剩 1时31分", cell);
            Check("rate_limit dual clock detail", detail.Contains("网关最早重试：13:31") && detail.Contains("上游称恢复：18:59") && detail.Contains("剩 1时31分"),
                detail.Replace("\n", " | "));
        }
        AccountInfo mu = Find(sn, "acc-model-unavailable");
        ModelLock ul = mu.Locks.Count > 0 ? mu.Locks[0] : null;
        if (ul == null) { Check("model_unavailable lock exists", false, "no lock"); }
        else
        {
            string cell = ul.CellText(now);
            string detail = ul.DetailText(now);
            Check("model_unavailable cell", cell == "11102 不可用 · 剩 20分00秒", cell);
            Check("model_unavailable wording", detail.Contains("11102 模型不可用") && detail.Contains("不是账号被限流") && !detail.Contains("模型限流"),
                detail.Replace("\n", " | "));
        }

        // ---------- 语义辅助函数 ----------
        Check("Dur(3720)=1时02分", AccountState.Dur(3720) == "1时02分", AccountState.Dur(3720));
        Check("Dur(65)=1分05秒", AccountState.Dur(65) == "1分05秒", AccountState.Dur(65));
        Check("Dur(-5)=0秒", AccountState.Dur(-5) == "0秒", AccountState.Dur(-5));
        Check("Translate refresh session dead", AccountState.TranslateReason("refresh session dead") == "刷新令牌失效，需重新登录", AccountState.TranslateReason("refresh session dead"));
        Check("Translate 6004", AccountState.TranslateReason("6004 model rate limit") == "模型限流(6004)", AccountState.TranslateReason("6004 model rate limit"));
        string longRaw = new string('x', 50);
        Check("Translate unknown truncates", AccountState.TranslateReason(longRaw).EndsWith("…") && AccountState.TranslateReason(longRaw).Length == 33, AccountState.TranslateReason(longRaw));

        // ---------- 直接构造的边界：老实例熔断、降权优先于软冷却、暂停优先于残留 reason ----------
        AccountInfo oldBreaker = new AccountInfo();
        oldBreaker.Cooling = true;
        oldBreaker.BreakerUntil = now.AddSeconds(600);
        oldBreaker.CoolUntil = now.AddSeconds(30);
        AccountState ob = AccountState.Derive(oldBreaker, now);
        Check("old instance breaker fallback", ob.Kind == AccountKind.Breaker && ob.RemainingSec == 600, ob.Kind + " rem=" + ob.RemainingSec);

        AccountInfo coolAndDegrade = new AccountInfo();
        coolAndDegrade.Cooling = true;
        coolAndDegrade.CoolKind = "soft_rate";
        coolAndDegrade.CoolRemainingSec = 10;
        coolAndDegrade.CoolUntil = now.AddSeconds(10);
        coolAndDegrade.DegradeUntil = now.AddSeconds(100);
        AccountState cd = AccountState.Derive(coolAndDegrade, now);
        Check("degrade outranks soft cooling (dg > cool_remaining)", cd.Kind == AccountKind.Degraded && cd.RemainingSec == 100, cd.Kind + " rem=" + cd.RemainingSec);

        AccountInfo pausedStale = new AccountInfo();
        pausedStale.Paused = true;
        pausedStale.Reason = "429 rate limit";
        AccountState ps = AccountState.Derive(pausedStale, now);
        Check("paused ignores stale reason", ps.Kind == AccountKind.Paused && ps.RawReason.Length == 0, ps.Kind + " raw=[" + ps.RawReason + "]");

        // ---------- 老夹具仍可解析 ----------
        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        string fullPath = Path.Combine(dir, "status-full.json");
        if (File.Exists(fullPath))
        {
            Snapshot fs = Snapshot.Parse(File.ReadAllText(fullPath, Encoding.UTF8), 7, now);
            ModelLock fl = fs.FullyLockedModel();
            Check("legacy fixture status-full: state=full treated as locked", fs.Ok && fl != null && fl.Model == "deepseek-v4.1-flash", fl == null ? "null" : fl.Model + "/" + fl.State);
        }
        string clearPath = Path.Combine(dir, "status-clear.json");
        if (File.Exists(clearPath))
        {
            Snapshot cs = Snapshot.Parse(File.ReadAllText(clearPath, Encoding.UTF8), 7, now);
            Check("legacy fixture status-clear has no locks", cs.Ok && cs.Locks.Count == 0 && cs.FullyLockedModel() == null, "locks=" + cs.Locks.Count);
        }

        Console.WriteLine(_fail == 0 ? "ALL PASS" : (_fail + " FAILED"));
        return _fail == 0 ? 0 : 1;
    }
}
