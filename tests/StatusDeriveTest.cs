using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using DshPet;

// 控制台自测：
//   csc /target:exe /out:StatusDeriveTest.exe /r:System.dll /r:System.Core.dll /r:System.Net.Http.dll tests\StatusDeriveTest.cs src\Json.cs src\ModelLock.cs src\TextRepair.cs src\AccountState.cs src\StatusClient.cs
// 用法：StatusDeriveTest.exe [fixtures\status-mixed.json]   （status-mixed 固定 2026-12-24 12:00；同时自动加载同目录 status-authblocked.json(2026-12-24 22:00) 与 status-expiring.json(2026-12-25 12:00)）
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

    /// <summary>构造「UTF-8 字节被按 Latin-1 解码」的乱码串（上游实际返回形态）。</summary>
    static string Mojibake(string s)
    {
        byte[] b = Encoding.UTF8.GetBytes(s);
        char[] c = new char[b.Length];
        for (int i = 0; i < b.Length; i++) c[i] = (char)b[i];
        return new string(c);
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

        // ---------- 鉴权受阻（auth_blocked）+ 乱码修复 ----------
        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        string mozMoj = Mojibake("莫扎特");
        string errMoj = Mojibake("重验余额: 上游401鉴权失败 (gateway HTML)");
        Check("TextRepair mojibake 莫扎特", TextRepair.Display(mozMoj) == "莫扎特", TextRepair.Display(mozMoj));
        Check("TextRepair mojibake 401 error", TextRepair.Display(errMoj) == "重验余额: 上游401鉴权失败 (gateway HTML)", TextRepair.Display(errMoj));
        Check("TextRepair idempotent", TextRepair.Display(TextRepair.Display(mozMoj)) == "莫扎特" && TextRepair.Display(TextRepair.Display(errMoj)) == "重验余额: 上游401鉴权失败 (gateway HTML)", "");
        Check("TextRepair leaves normal Chinese/ASCII/Latin1 alone",
            TextRepair.Display("迷") == "迷" && TextRepair.Display("abc 123") == "abc 123" && TextRepair.Display("café") == "café"
            && TextRepair.Display(null) == "" && TextRepair.Display("") == "", "");
        Check("TextRepair rejects replacement char", TextRepair.Display("è«\uFFFD") == "è«\uFFFD", TextRepair.Display("è«\uFFFD"));
        Check("TextRepair(迷 mojibake)", TextRepair.Display(Mojibake("迷")) == "迷", TextRepair.Display(Mojibake("迷")));
        Check("TranslateAuthError 401 balance", AccountState.TranslateAuthError("重验余额: 上游401鉴权失败 (gateway HTML)", 564)
            == "重验余额：上游401鉴权失败（gateway HTML），需重新登录/刷新授权 · 已失败 564 次", AccountState.TranslateAuthError("重验余额: 上游401鉴权失败 (gateway HTML)", 564));
        Check("TranslateAuthError generic 401", AccountState.TranslateAuthError("gateway 401 unauthorized", 5) == "上游鉴权失败(401)，需重新登录/刷新授权 · 已失败 5 次", AccountState.TranslateAuthError("gateway 401 unauthorized", 5));
        Check("TranslateAuthError empty", AccountState.TranslateAuthError("", 0) == "鉴权受阻（上游未给原文）", AccountState.TranslateAuthError("", 0));

        AccountInfo authNoErr = new AccountInfo();
        authNoErr.AuthBlocked = true;
        AccountState ane = AccountState.Derive(authNoErr, now);
        Check("AuthBlocked without last_auth_error fallback", ane.Kind == AccountKind.AuthBlocked && ane.ShortLabel == "鉴权受阻" && ane.ReasonText == "鉴权受阻（上游未给原文）", ane.Kind + " [" + ane.ReasonText + "]");

        AccountInfo authOverBreaker = new AccountInfo();
        authOverBreaker.AuthBlocked = true;
        authOverBreaker.BreakerUntil = now.AddMinutes(5);
        authOverBreaker.Cooling = true;
        AccountState aob = AccountState.Derive(authOverBreaker, now);
        Check("AuthBlocked outranks breaker", aob.Kind == AccountKind.AuthBlocked, aob.Kind.ToString());

        string authPath = Path.Combine(dir, "status-authblocked.json");
        if (File.Exists(authPath))
        {
            DateTime anow = new DateTime(2026, 12, 24, 22, 0, 0, DateTimeKind.Local);
            Snapshot asn = Snapshot.Parse(File.ReadAllText(authPath, Encoding.UTF8), 7, anow);
            Check("auth fixture accounts = 6", asn.Accounts.Count == 6, "" + asn.Accounts.Count);
            Check("auth fixture derived counts 1/2/0/0/3",
                asn.DerivedDisabled == 1 && asn.DerivedAuthBlocked == 2 && asn.DerivedPaused == 0 && asn.DerivedCooling == 0 && asn.DerivedAvailable == 3,
                asn.DerivedDisabled + "/" + asn.DerivedAuthBlocked + "/" + asn.DerivedPaused + "/" + asn.DerivedCooling + "/" + asn.DerivedAvailable);
            Check("auth fixture root healthy=3 total=6 matches derived available", asn.Healthy == 3 && asn.Total == 6 && asn.Healthy == asn.DerivedAvailable, asn.Healthy + "/" + asn.Total);
            Check("auth fixture credits sum/total = 6102/9340", asn.CreditsSum == 6102 && asn.CreditsTotalSum == 9340, asn.CreditsSum + "/" + asn.CreditsTotalSum);
            Check("auth fixture available credits = 2226 (3 accounts)", asn.CreditsAvailable == 2226 && asn.AccountsAvailable == 3, asn.CreditsAvailable + " / " + asn.AccountsAvailable);
            Check("auth fixture fallback expiring = 237 (mozart, no buckets)", asn.ExpiringRemain == 237 && asn.ExpiringCount == 1, asn.ExpiringRemain + " / " + asn.ExpiringCount);

            AccountInfo moz = Find(asn, "acc-auth-mozart");
            if (moz == null) { Check("acc-auth-mozart exists", false, "missing"); }
            else
            {
                AccountState ms = AccountState.Derive(moz, anow);
                Check("mozart parsed auth fields", moz.AuthBlocked && moz.AuthFailures == 564 && moz.LastAuthError == errMoj && moz.LastAuthFailAt == anow.AddSeconds(-6), "blocked=" + moz.AuthBlocked + " failures=" + moz.AuthFailures + " failAt=" + moz.LastAuthFailAt.ToString("HH:mm:ss"));
                Check("mozart state AuthBlocked + label", ms.Kind == AccountKind.AuthBlocked && ms.Label == "鉴权受阻" && ms.ShortLabel == "鉴权受阻" && ms.RemainingSec == 0 && ms.Until == DateTime.MinValue, ms.Kind + " / " + ms.ShortLabel);
                Check("mozart reason text", ms.ReasonText == "重验余额：上游401鉴权失败（gateway HTML），需重新登录/刷新授权 · 已失败 564 次", ms.ReasonText);
                Check("mozart RawReason keeps mojibake original", ms.RawReason == errMoj && TextRepair.Display(moz.Nickname) == "莫扎特", "rawLen=" + ms.RawReason.Length);
                Check("mozart not counted available (frozen 3064)", asn.CreditsAvailable == 2226, "" + asn.CreditsAvailable);

                // auth_failures 自增不改变 Kind/Until（差集不会因此产生事件）
                long keepFails = moz.AuthFailures;
                moz.AuthFailures = 565;
                AccountState ms2 = AccountState.Derive(moz, anow);
                Check("auth_failures increment keeps Kind/Until", ms2.Kind == ms.Kind && ms2.Until == ms.Until && ms2.ReasonText.Contains("已失败 565 次"), ms2.Kind + " " + ms2.ReasonText);
                moz.AuthFailures = keepFails;
            }

            AccountInfo ad = Find(asn, "acc-auth-disabled");
            AccountState ads = ad == null ? null : AccountState.Derive(ad, anow);
            Check("disabled outranks auth_blocked", ads != null && ads.Kind == AccountKind.Disabled && ads.ReasonText == "人工禁用" && ads.RawReason == "manual disable (panel)", ads == null ? "null" : ads.Kind + " [" + ads.ReasonText + "]");

            AccountInfo ap = Find(asn, "acc-auth-paused");
            AccountState aps = ap == null ? null : AccountState.Derive(ap, anow);
            Check("auth_blocked outranks paused", aps != null && aps.Kind == AccountKind.AuthBlocked && ap.Paused && aps.ReasonText.Contains("已失败 7 次"), aps == null ? "null" : aps.Kind + " [" + aps.ReasonText + "]");

            AccountInfo sf = Find(asn, "acc-auth-stale-false");
            AccountState sfs = sf == null ? null : AccountState.Derive(sf, anow);
            Check("auth_blocked=false stays Available, auth history ignored", sfs != null && sfs.Kind == AccountKind.Available && sfs.ReasonText.Length == 0 && sfs.RawReason.Length == 0 && sf.LastAuthFailAt != DateTime.MinValue, sfs == null ? "null" : sfs.Kind + " [" + sfs.ReasonText + "]");
        }
        else
        {
            Check("fixtures/status-authblocked.json exists", false, authPath);
        }

        // ---------- 到期提醒：真实 /status 无 credits_expiry_buckets，回退 credits_expiring / earliest ----------
        string expPath = Path.Combine(dir, "status-expiring.json");
        if (File.Exists(expPath))
        {
            DateTime enow = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Local);
            string expRaw = File.ReadAllText(expPath, Encoding.UTF8);
            Snapshot es = Snapshot.Parse(expRaw, 7, enow);
            Check("expiring fixture accounts=8, sums 9956/14581, available 6887",
                es.Accounts.Count == 8 && es.CreditsSum == 9956 && es.CreditsTotalSum == 14581 && es.CreditsAvailable == 6887,
                es.Accounts.Count + " / " + es.CreditsSum + " / " + es.CreditsTotalSum + " / " + es.CreditsAvailable);
            Check("expiring 7d fallback = 1142 / 5 accounts",
                es.ExpiringRemain == 1142 && es.ExpiringCount == 5, es.ExpiringRemain + " / " + es.ExpiringCount);
            Check("expiring includes auth_blocked frozen 237, paused 5, boundary 50; excludes enterprise/far/stale",
                es.ExpiringRemain == 702 + 148 + 237 + 5 + 50, "" + es.ExpiringRemain);

            Snapshot e3 = Snapshot.Parse(expRaw, 3, enow);
            Check("expiring 3d fallback = earliest batch lower bound 416 / 3",
                e3.ExpiringRemain == 416 && e3.ExpiringCount == 3, e3.ExpiringRemain + " / " + e3.ExpiringCount);
            Snapshot e14 = Snapshot.Parse(expRaw, 14, enow);
            Check("expiring 14d fallback = 1219 + far earliest 1127 = 2346 / 7",
                e14.ExpiringRemain == 2346 && e14.ExpiringCount == 7, e14.ExpiringRemain + " / " + e14.ExpiringCount);

            // buckets 优先：任一账号带 credits_expiry_buckets[] 就只按 buckets 累加，不再用 credits_expiring
            string bucketJson = "{\"total\":2,\"healthy\":2,\"accounts\":["
                + "{\"uid\":\"b1\",\"nickname\":\"b1\",\"credits\":100,\"credits_total\":100,\"credits_expiring\":90,"
                + "\"credits_earliest_expiry\":\"2026-12-26T00:00:00+08:00\",\"credits_earliest_remaining\":90,"
                + "\"credits_expiry_buckets\":[{\"expires_at\":\"2026-12-26T00:00:00+08:00\",\"remain\":30},{\"expires_at\":\"2027-01-20T00:00:00+08:00\",\"remain\":40}]},"
                + "{\"uid\":\"b2\",\"nickname\":\"b2\",\"credits\":200,\"credits_total\":200,\"credits_expiring\":150,"
                + "\"credits_earliest_expiry\":\"2026-12-27T00:00:00+08:00\",\"credits_earliest_remaining\":150}"
                + "]}";
            Snapshot bs = Snapshot.Parse(bucketJson, 7, enow);
            Check("buckets path takes precedence over credits_expiring", bs.ExpiringRemain == 30 && bs.ExpiringCount == 1, bs.ExpiringRemain + " / " + bs.ExpiringCount);
            Snapshot bsEmpty = Snapshot.Parse("{\"total\":1,\"healthy\":1,\"accounts\":[{\"uid\":\"e\",\"nickname\":\"e\",\"credits\":100,\"credits_total\":100,\"credits_expiring\":90,\"credits_expiry_buckets\":[]}]}", 7, enow);
            Check("empty buckets[] present still uses buckets口径 (0, ignores credits_expiring)", bsEmpty.ExpiringRemain == 0 && bsEmpty.ExpiringCount == 0, bsEmpty.ExpiringRemain.ToString());
        }
        else
        {
            Check("fixtures/status-expiring.json exists", false, expPath);
        }

        // ---------- 老夹具仍可解析 ----------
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
