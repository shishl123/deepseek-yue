using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;

namespace DshPet
{
    public class AccountInfo
    {
        public string Uid = "";
        public string Nickname = "";
        public string Realm = "";
        public long Credits;
        public long CreditsTotal;
        public string EarliestExpiry = "";
        public long EarliestRemaining;
        public long CreditsExpiring;

        // ---- 账号状态字段（WorkBuddy2API /status accounts[]）----
        public bool Cooling;              // 上游口径：until 或 breaker_until 未到期（不含连败降权）
        public string CoolKind = "";      // hard_credit / soft_rate / breaker / unknown
        public long CoolRemainingSec;     // 服务端权威剩余秒（含熔断取大）
        public DateTime CoolUntil = DateTime.MinValue; // until
        public bool Disabled;
        public string DisabledReason = ""; // disabled_reason（仅禁用账号）
        public string Reason = "";         // reason（冷却原因；旧实例可能残留，展示前必须按状态门控）
        public bool Paused;                // 暂停选号：不接流量但照常保号
        public int SoftStreak;

        // ---- 运行统计 ----
        public long SuccessCount;
        public long ErrTotal;
        public DateTime LastSuccess = DateTime.MinValue;
        public DateTime LastErr = DateTime.MinValue;
        public DateTime LastAuthFailAt = DateTime.MinValue;
        public DateTime LastAuthOkAt = DateTime.MinValue;
        public int ConsecutiveFails;
        public DateTime DegradeUntil = DateTime.MinValue;
        public DateTime BreakerUntil = DateTime.MinValue;
        public int BreakerFails;
        public int InFlight;

        // ---- 账号级鉴权准入（工作台部署实例新增，老实例缺省为 false/0/""）----
        public bool AuthBlocked;        // auth_blocked：被移出 healthy，冷却/禁用布尔量不会反映它
        public long AuthFailures;       // auth_failures：重验余额的 401 鉴权失败计数（周期自增）
        public string LastAuthError = ""; // last_auth_error：失败原文（可能是 UTF-8→Latin-1 乱码，显示层修复）

        public bool Enterprise;
        public bool CheckinDone;

        public long Tokens;
        public long Requests;

        // 该账号被限流的模型清单（accounts[].rate_limited_models）
        public List<ModelLock> Locks = new List<ModelLock>();
    }

    public class RealmTotalsInfo
    {
        public int Total;
        public int Healthy;
        public int Cooling;
        public int Disabled;
        public int InFlightFull;
    }

    public class Snapshot
    {
        public bool Ok;
        public string Error = "";

        // ---- /status 根汇总原值（上游口径：disabled 含 paused；cooling 含熔断/降权）----
        public int Total;
        public int Healthy;
        public int Cooling;
        public int Disabled;
        public int Paused;
        public int InFlightFull;
        public string Version = "";
        public bool HasPausedRoot;
        public Dictionary<string, RealmTotalsInfo> RealmTotals = new Dictionary<string, RealmTotalsInfo>(StringComparer.OrdinalIgnoreCase);

        // ---- 按账号状态派生出的计数（展示与口径用这个）----
        public int DerivedDisabled;
        public int DerivedAuthBlocked;
        public int DerivedPaused;
        public int DerivedCooling;   // 熔断 + 连败降权 + 积分冷却 + 限流冷却
        public int DerivedAvailable;
        public int UnlimitedAccounts;

        public long CreditsSum;
        public long CreditsTotalSum;
        public long CreditsAvailable;
        public int AccountsAvailable;
        public long CreditFloor;
        public long ExpiringRemain;
        public int ExpiringCount;
        public string EarliestExpiry = "";
        public long EarliestRemaining;
        public long TokensSum;
        public double DailyUsed;
        public string DailyDay = "";
        public double DailyLimit;

        // ---------- 模型级限流 ----------
        /// <summary>差集用的统一视图：优先账号级（带昵称），没有则回落池级。</summary>
        public List<ModelLock> Locks = new List<ModelLock>();
        /// <summary>池级 (域, 模型) 视图，带 servable/total/state。</summary>
        public List<ModelLock> ModelLocks = new List<ModelLock>();
        public int LockedAccounts;
        /// <summary>接口是否带 model_locks 键：老实例没有，锁功能整体静默。</summary>
        public bool HasLockField;

        public List<AccountInfo> Accounts = new List<AccountInfo>();
        public DateTime At = DateTime.Now;
        public string Raw = "";

        public static Snapshot Fail(string err)
        {
            Snapshot s = new Snapshot();
            s.Ok = false;
            s.Error = err;
            return s;
        }

        /// <summary>最早解锁的锁（优先有明确 until 的）。</summary>
        public ModelLock EarliestLock()
        {
            ModelLock best = null;
            foreach (ModelLock l in Locks)
            {
                if (!l.HasUntil) continue;
                if (best == null || l.Until < best.Until) best = l;
            }
            if (best != null) return best;
            return Locks.Count > 0 ? Locks[0] : null;
        }

        /// <summary>某个 (域,模型) 的池级可出票数文本，没有池级视图时返回空串。</summary>
        public string ServableText(ModelLock l)
        {
            if (l == null) return "";
            foreach (ModelLock m in ModelLocks)
            {
                if (m.Total <= 0) continue;
                if (m.Model != l.Model) continue;
                if (m.Realm.Length > 0 && l.Realm.Length > 0 && m.Realm != l.Realm) continue;
                return "，还能用 " + m.Servable.ToString(CultureInfo.InvariantCulture) + "/" + m.Total.ToString(CultureInfo.InvariantCulture) + " 个号出票";
            }
            return "";
        }

        /// <summary>
        /// 整池被「模型级限流」锁住的那个模型（state=locked）。
        /// starved（没号服务，但原因是账号级冷却/熔断/在途占满）不算模型锁死。
        /// 兼容老实例与老夹具：state=full，或没有 state 且 servable==0 才视为 locked。
        /// </summary>
        public ModelLock FullyLockedModel()
        {
            foreach (ModelLock m in ModelLocks)
            {
                string st = (m.State ?? "").Trim().ToLowerInvariant();
                if (st == "locked" || st == "full") return m;
                if (st.Length == 0 && m.Servable == 0) return m;
            }
            return null;
        }

        /// <summary>此刻没有号能服务、但不是模型锁造成的（state=starved）。</summary>
        public ModelLock StarvedModel()
        {
            foreach (ModelLock m in ModelLocks)
            {
                string st = (m.State ?? "").Trim().ToLowerInvariant();
                if (st == "starved") return m;
            }
            return null;
        }

        public static Snapshot Parse(string json, int expiryWarnDays)
        {
            return Parse(json, expiryWarnDays, DateTime.Now);
        }

        public static Snapshot Parse(string json, int expiryWarnDays, DateTime now)
        {
            Snapshot snap = new Snapshot();
            snap.Raw = json;
            snap.At = now;
            Dictionary<string, object> root = Json.Obj(Json.Parse(json));
            if (root == null) throw new FormatException("root is not an object");

            snap.Total = (int)Json.Long(root, "total", 0);
            snap.Healthy = (int)Json.Long(root, "healthy", 0);
            snap.Cooling = (int)Json.Long(root, "cooling", 0);
            snap.Disabled = (int)Json.Long(root, "disabled", 0);
            snap.HasPausedRoot = root.ContainsKey("paused");
            snap.Paused = (int)Json.Long(root, "paused", 0);
            snap.InFlightFull = (int)Json.Long(root, "in_flight_full", 0);
            snap.CreditFloor = Json.Long(root, "credit_floor", 0);
            snap.Version = Json.Str(root, "version", "");
            snap.HasLockField = root.ContainsKey("model_locks");

            // ---------- 按域汇总（可选） ----------
            Dictionary<string, object> rt = Json.Obj(Json.Get(root, "realm_totals"));
            if (rt != null)
            {
                foreach (KeyValuePair<string, object> kv in rt)
                {
                    Dictionary<string, object> rd = Json.Obj(kv.Value);
                    if (rd == null) continue;
                    RealmTotalsInfo ri = new RealmTotalsInfo();
                    ri.Total = (int)Json.Long(rd, "total", 0);
                    ri.Healthy = (int)Json.Long(rd, "healthy", 0);
                    ri.Cooling = (int)Json.Long(rd, "cooling", 0);
                    ri.Disabled = (int)Json.Long(rd, "disabled", 0);
                    ri.InFlightFull = (int)Json.Long(rd, "in_flight_full", 0);
                    snap.RealmTotals[kv.Key] = ri;
                }
            }

            // ---------- 池级模型锁 ----------
            List<object> ml = Json.Arr(Json.Get(root, "model_locks"));
            if (ml != null)
            {
                foreach (object o in ml)
                {
                    Dictionary<string, object> d = Json.Obj(o);
                    if (d == null) continue;
                    ModelLock m = new ModelLock();
                    m.Model = Json.Str(d, "model", "");
                    m.Realm = Json.Str(d, "realm", "");
                    m.State = Json.Str(d, "state", "");
                    m.Reason = Json.Str(d, "reason", "");
                    m.Kind = "rate_limit";
                    m.Total = (int)Json.Long(d, "total", -1);
                    m.Servable = (int)Json.Long(d, "servable", -1);
                    m.Locked = (int)Json.Long(d, "locked", -1);
                    m.UntilRaw = Json.Str(d, "unlock_at", "");
                    m.Until = ModelLock.ParseTime(m.UntilRaw);
                    m.ResetAt = ModelLock.ParseTime(Json.Str(d, "fully_unlock_at", ""));
                    if (m.Model.Length == 0) continue;
                    snap.ModelLocks.Add(m);
                }
            }

            long sum = 0, totalSum = 0, tokens = 0, avail = 0;
            int availCount = 0;
            int unlimitedCount = 0;
            int derivedDisabled = 0, derivedAuthBlocked = 0, derivedPaused = 0, derivedCooling = 0, derivedAvailable = 0;
            // 到期汇总双路径：
            // 1) 任一账号带 credits_expiry_buckets[] → 按本地 expiryWarnDays 精确逐批过滤；
            // 2) 线上部署版不返回 buckets，但有 credits_expiring（服务端窗口内即将过期，
            //    默认 168h）/ credits_earliest_expiry / credits_earliest_remaining → 回退聚合。
            long bucketExpiring = 0;
            int bucketExpiringCount = 0;
            bool sawBucketsField = false;
            long fallbackExpiring = 0;
            int fallbackExpiringCount = 0;
            string earliest = "";
            long earliestRemain = 0;
            DateTime earliestDt = DateTime.MaxValue;
            DateTime limit = now.AddDays(expiryWarnDays);

            // ---- 今日用量（服务端口径，按天统计，跨日由服务端归零）----
            object dbRaw = Json.Get(root, "daily_budget");
            if (dbRaw != null)
            {
                Dictionary<string, object> db = Json.Obj(dbRaw);
                if (db != null)
                {
                    snap.DailyUsed = Json.Dbl(db, "used", 0);
                    snap.DailyDay = Json.Str(db, "day", "");
                    snap.DailyLimit = Json.Dbl(db, "limit", 0);
                }
            }

            Dictionary<string, ModelLock> accountLocks = new Dictionary<string, ModelLock>(StringComparer.Ordinal);
            int lockedAccounts = 0;
            bool sawAccountLockKey = false;

            List<object> arr = Json.Arr(Json.Get(root, "accounts"));
            if (arr != null)
            {
                foreach (object o in arr)
                {
                    Dictionary<string, object> d = Json.Obj(o);
                    if (d == null) continue;
                    AccountInfo a = new AccountInfo();
                    a.Uid = Json.Str(d, "uid", "");
                    a.Nickname = Json.Str(d, "nickname", "");
                    a.Realm = Json.Str(d, "realm", "");
                    a.Credits = Json.Long(d, "credits", 0);
                    a.CreditsTotal = Json.Long(d, "credits_total", 0);
                    a.EarliestExpiry = Json.Str(d, "credits_earliest_expiry", "");
                    a.EarliestRemaining = Json.Long(d, "credits_earliest_remaining", 0);
                    a.CreditsExpiring = Json.Long(d, "credits_expiring", 0);

                    a.Cooling = Json.Bool(d, "cooling", false);
                    a.CoolKind = Json.Str(d, "cool_kind", "");
                    a.CoolRemainingSec = Json.Long(d, "cool_remaining_sec", 0);
                    a.CoolUntil = ModelLock.ParseTime(Json.Str(d, "until", ""));
                    a.Disabled = Json.Bool(d, "disabled", false);
                    a.DisabledReason = Json.Str(d, "disabled_reason", "");
                    a.Reason = Json.Str(d, "reason", "");
                    a.Paused = Json.Bool(d, "paused", false);
                    a.SoftStreak = (int)Json.Long(d, "soft_streak", 0);

                    a.SuccessCount = Json.Long(d, "success_count", 0);
                    a.ErrTotal = Json.Long(d, "err_total", 0);
                    a.LastSuccess = ModelLock.ParseTime(Json.Str(d, "last_success", ""));
                    a.LastErr = ModelLock.ParseTime(Json.Str(d, "last_err", ""));
                    a.LastAuthFailAt = ModelLock.ParseTime(Json.Str(d, "last_auth_fail_at", ""));
                    a.LastAuthOkAt = ModelLock.ParseTime(Json.Str(d, "last_auth_ok_at", ""));
                    a.ConsecutiveFails = (int)Json.Long(d, "consecutive_fails", 0);
                    a.DegradeUntil = ModelLock.ParseTime(Json.Str(d, "degrade_until", ""));
                    a.BreakerUntil = ModelLock.ParseTime(Json.Str(d, "breaker_until", ""));
                    a.BreakerFails = (int)Json.Long(d, "breaker_fails", 0);
                    a.InFlight = (int)Json.Long(d, "in_flight", 0);
                    a.AuthBlocked = Json.Bool(d, "auth_blocked", false);
                    a.AuthFailures = Json.Long(d, "auth_failures", 0);
                    a.LastAuthError = Json.Str(d, "last_auth_error", "");
                    a.Enterprise = Json.Bool(d, "enterprise", false);
                    a.CheckinDone = Json.Bool(d, "checkin_done", false);

                    Dictionary<string, object> tu = Json.Obj(Json.Get(d, "token_usage"));
                    if (tu != null)
                    {
                        a.Tokens = Json.Long(tu, "total_tokens", 0);
                        a.Requests = Json.Long(tu, "request_count", 0);
                    }

                    // ---------- 账号级模型锁（独立维度，不影响账号状态） ----------
                    if (d.ContainsKey("rate_limited_models")) sawAccountLockKey = true;
                    List<object> rl = Json.Arr(Json.Get(d, "rate_limited_models"));
                    if (rl != null)
                    {
                        foreach (object o2 in rl)
                        {
                            Dictionary<string, object> rd = Json.Obj(o2);
                            if (rd == null) continue;
                            ModelLock lk = new ModelLock();
                            lk.Uid = a.Uid;
                            lk.Nickname = a.Nickname;
                            lk.Realm = a.Realm;
                            lk.Model = Json.Str(rd, "model", "");
                            lk.Kind = Json.Str(rd, "kind", "rate_limit");
                            lk.Reason = Json.Str(rd, "reason", "");
                            lk.UntilRaw = Json.Str(rd, "until", "");
                            lk.Until = ModelLock.ParseTime(lk.UntilRaw);
                            lk.ResetAt = ModelLock.ParseTime(Json.Str(rd, "reset_at", ""));
                            if (lk.Model.Length == 0) continue;
                            a.Locks.Add(lk);
                            accountLocks[lk.Key] = lk;
                        }
                    }
                    if (a.Locks.Count > 0) lockedAccounts++;

                    // ---------- 派生状态与口径 ----------
                    bool unlimited = a.CreditsTotal == -1;
                    if (unlimited) unlimitedCount++;
                    long creditVal = unlimited ? 0 : a.Credits;
                    sum += creditVal;
                    if (!unlimited) totalSum += a.CreditsTotal;
                    tokens += a.Tokens;

                    AccountState st = AccountState.Derive(a, now);
                    if (st.Kind == AccountKind.Disabled) derivedDisabled++;
                    else if (st.Kind == AccountKind.AuthBlocked) derivedAuthBlocked++;
                    else if (st.Kind == AccountKind.Paused) derivedPaused++;
                    else if (st.IsCoolingKind) derivedCooling++;
                    else
                    {
                        derivedAvailable++;
                        avail += creditVal;
                        availCount++;
                    }

                    DateTime ap = ModelLock.ParseTime(a.EarliestExpiry);
                    if (ap != DateTime.MinValue && ap < earliestDt)
                    {
                        earliestDt = ap;
                        earliest = a.EarliestExpiry;
                        earliestRemain = a.EarliestRemaining;
                    }

                    List<object> buckets = Json.Arr(Json.Get(d, "credits_expiry_buckets"));
                    if (buckets != null)
                    {
                        // 字段存在（哪怕是空数组）就认定该实例走 buckets 口径，不再用 credits_expiring 兜底
                        sawBucketsField = true;
                        foreach (object b in buckets)
                        {
                            Dictionary<string, object> bd = Json.Obj(b);
                            if (bd == null) continue;
                            DateTime bt = ModelLock.ParseTime(Json.Str(bd, "expires_at", ""));
                            long remain = Json.Long(bd, "remain", 0);
                            if (bt == DateTime.MinValue) continue;
                            if (bt <= limit && bt >= now.AddDays(-1))
                            {
                                bucketExpiring += remain;
                                if (remain > 0) bucketExpiringCount++;
                            }
                        }
                    }

                    // 回退聚合（真实 /status 形态）。企业版不限量没有到期概念，跳过。
                    if (!unlimited)
                    {
                        long ce = a.CreditsExpiring;
                        bool hasEarliest = ap != DateTime.MinValue;
                        int warnDays = expiryWarnDays;
                        if (warnDays == 7)
                        {
                            // 与服务端 expiring_soon 默认 168h 对齐：credits_expiring 即 7 天窗口精确值
                            if (ce > 0 && (!hasEarliest || ap <= limit))
                            {
                                fallbackExpiring += ce;
                                fallbackExpiringCount++;
                            }
                        }
                        else if (warnDays < 7)
                        {
                            // 没有 buckets 时无法按更短窗口拆批：只计最早一批（保守下界）
                            if (hasEarliest && ap <= limit && a.EarliestRemaining > 0)
                            {
                                fallbackExpiring += a.EarliestRemaining;
                                fallbackExpiringCount++;
                            }
                        }
                        else
                        {
                            // 窗口 > 7 天：7 天内的 credits_expiring 仍计；
                            // 更远但落在本地窗口内的账号只加已知最早一批（下界）
                            if (ce > 0)
                            {
                                fallbackExpiring += ce;
                                fallbackExpiringCount++;
                            }
                            else if (hasEarliest && ap <= limit && a.EarliestRemaining > 0)
                            {
                                fallbackExpiring += a.EarliestRemaining;
                                fallbackExpiringCount++;
                            }
                        }
                    }

                    snap.Accounts.Add(a);
                }
            }

            snap.LockedAccounts = lockedAccounts;
            if (accountLocks.Count > 0)
            {
                foreach (KeyValuePair<string, ModelLock> kv in accountLocks) snap.Locks.Add(kv.Value);
            }
            else
            {
                // 池级兜底：老实例只有 model_locks 时仍能报「哪个模型不能用」
                foreach (ModelLock m in snap.ModelLocks) snap.Locks.Add(m);
            }
            if (!snap.HasLockField && sawAccountLockKey) snap.HasLockField = true;

            snap.DerivedDisabled = derivedDisabled;
            snap.DerivedAuthBlocked = derivedAuthBlocked;
            snap.DerivedPaused = derivedPaused;
            snap.DerivedCooling = derivedCooling;
            snap.DerivedAvailable = derivedAvailable;
            snap.UnlimitedAccounts = unlimitedCount;
            if (!snap.HasPausedRoot) snap.Paused = derivedPaused;

            snap.CreditsSum = sum;
            snap.CreditsTotalSum = totalSum;
            snap.CreditsAvailable = avail;
            snap.AccountsAvailable = availCount;
            snap.TokensSum = tokens;
            if (sawBucketsField)
            {
                snap.ExpiringRemain = bucketExpiring;
                snap.ExpiringCount = bucketExpiringCount;
            }
            else
            {
                snap.ExpiringRemain = fallbackExpiring;
                snap.ExpiringCount = fallbackExpiringCount;
            }
            snap.EarliestExpiry = earliest;
            snap.EarliestRemaining = earliestRemain;
            snap.Ok = true;
            snap.Accounts.Sort(delegate(AccountInfo x, AccountInfo y) { return x.Credits.CompareTo(y.Credits); });
            return snap;
        }
    }

    public class StatusClient : IDisposable
    {
        readonly string _url;
        readonly string _token;
        readonly HttpClient _http;

        /// <summary>非空时从本地文件读快照，完全离线（预案/演练用）。</summary>
        public string FixturePath = "";

        public StatusClient(string url, string token, int timeoutSeconds)
        {
            _url = url;
            _token = token;
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpClientHandler handler = new HttpClientHandler();
            handler.UseProxy = false;
            handler.AllowAutoRedirect = true;
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            _http = new HttpClient(handler);
            _http.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer " + token);
            _http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        }

        public Snapshot Fetch(int expiryWarnDays)
        {
            if (!string.IsNullOrEmpty(FixturePath))
            {
                try
                {
                    string body = File.ReadAllText(FixturePath, Encoding.UTF8);
                    if (string.IsNullOrEmpty(body)) return Snapshot.Fail("fixture 空文件");
                    return Snapshot.Parse(body, expiryWarnDays);
                }
                catch (Exception ex)
                {
                    return Snapshot.Fail("fixture " + ex.GetType().Name + ": " + Truncate(ex.Message, 120));
                }
            }

            try
            {
                using (HttpResponseMessage resp = _http.GetAsync(_url).GetAwaiter().GetResult())
                {
                    string body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (!resp.IsSuccessStatusCode)
                        return Snapshot.Fail("HTTP " + (int)resp.StatusCode + " " + Truncate(body, 120));
                    if (string.IsNullOrEmpty(body))
                        return Snapshot.Fail("空响应");
                    return Snapshot.Parse(body, expiryWarnDays);
                }
            }
            catch (Exception ex)
            {
                Exception e = ex;
                while (e.InnerException != null) e = e.InnerException;
                return Snapshot.Fail(e.GetType().Name + ": " + Truncate(e.Message, 160));
            }
        }

        static string Truncate(string s, int n)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r", " ").Replace("\n", " ");
            return s.Length <= n ? s : s.Substring(0, n) + "...";
        }

        public void Dispose()
        {
            try { _http.Dispose(); } catch { }
        }
    }
}
