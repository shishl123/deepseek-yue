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
        public bool Cooling;
        public bool Disabled;
        public string DisabledReason = "";
        public string DisabledAt = "";
        public long Tokens;
        public long Requests;

        // 账号级健康度（/status 已给出，之前被丢弃）
        public int ConsecutiveFails;
        public DateTime DegradeUntil = DateTime.MinValue;
        public DateTime BreakerUntil = DateTime.MinValue;

        // 该账号被限流的模型清单（accounts[].rate_limited_models）
        public List<ModelLock> Locks = new List<ModelLock>();
    }

    public class Snapshot
    {
        public bool Ok;
        public string Error = "";

        public int Total;
        public int Healthy;
        public int Cooling;
        public int Disabled;
        public int Paused;
        public int InFlightFull;
        public string Version = "";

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

        static DateTime ParseTime(string s)
        {
            return ModelLock.ParseTime(s);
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

        /// <summary>全池锁死的那个模型；没有则 null。</summary>
        public ModelLock FullyLockedModel()
        {
            foreach (ModelLock m in ModelLocks)
            {
                if (m.Servable == 0) return m;
                if (string.Equals(m.State, "full", StringComparison.OrdinalIgnoreCase)) return m;
            }
            return null;
        }

        public static Snapshot Parse(string json, int expiryWarnDays)
        {
            Snapshot snap = new Snapshot();
            snap.Raw = json;
            snap.At = DateTime.Now;
            Dictionary<string, object> root = Json.Obj(Json.Parse(json));
            if (root == null) throw new FormatException("root is not an object");

            snap.Total = (int)Json.Long(root, "total", 0);
            snap.Healthy = (int)Json.Long(root, "healthy", 0);
            snap.Cooling = (int)Json.Long(root, "cooling", 0);
            snap.Disabled = (int)Json.Long(root, "disabled", 0);
            snap.Paused = (int)Json.Long(root, "paused", 0);
            snap.InFlightFull = (int)Json.Long(root, "in_flight_full", 0);
            snap.CreditFloor = Json.Long(root, "credit_floor", 0);
            snap.Version = Json.Str(root, "version", "");
            snap.HasLockField = root.ContainsKey("model_locks");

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
                    m.Until = ParseTime(m.UntilRaw);
                    m.ResetAt = ParseTime(Json.Str(d, "fully_unlock_at", ""));
                    if (m.Model.Length == 0) continue;
                    snap.ModelLocks.Add(m);
                }
            }

            long sum = 0, totalSum = 0, tokens = 0, avail = 0;
            int availCount = 0;
            long expiring = 0;
            int expiringCount = 0;
            string earliest = "";
            long earliestRemain = 0;
            DateTime earliestDt = DateTime.MaxValue;
            DateTime limit = DateTime.Now.AddDays(expiryWarnDays);
            DateTime now = DateTime.Now;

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
                    a.Cooling = Json.Bool(d, "cooling", false);
                    a.Disabled = Json.Bool(d, "disabled", false);
                    a.DisabledReason = Json.Str(d, "disabled_reason", "");
                    if (a.DisabledReason.Length == 0) a.DisabledReason = Json.Str(d, "reason", "");
                    a.DisabledAt = Json.Str(d, "disabled_at", "");
                    a.ConsecutiveFails = (int)Json.Long(d, "consecutive_fails", 0);
                    a.DegradeUntil = ParseTime(Json.Str(d, "degrade_until", ""));
                    a.BreakerUntil = ParseTime(Json.Str(d, "breaker_until", ""));
                    Dictionary<string, object> tu = Json.Obj(Json.Get(d, "token_usage"));
                    if (tu != null)
                    {
                        a.Tokens = Json.Long(tu, "total_tokens", 0);
                        a.Requests = Json.Long(tu, "request_count", 0);
                    }

                    // ---------- 账号级模型锁 ----------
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
                            lk.Until = ParseTime(lk.UntilRaw);
                            lk.ResetAt = ParseTime(Json.Str(rd, "reset_at", ""));
                            if (lk.Model.Length == 0) continue;
                            a.Locks.Add(lk);
                            accountLocks[lk.Key] = lk;
                        }
                    }
                    if (a.Locks.Count > 0) lockedAccounts++;

                    sum += a.Credits;
                    totalSum += a.CreditsTotal;
                    if (!a.Cooling && !a.Disabled)
                    {
                        avail += a.Credits;
                        availCount++;
                    }
                    tokens += a.Tokens;

                    DateTime ap = ParseTime(a.EarliestExpiry);
                    if (ap != DateTime.MinValue && ap < earliestDt)
                    {
                        earliestDt = ap;
                        earliest = a.EarliestExpiry;
                        earliestRemain = a.EarliestRemaining;
                    }

                    List<object> buckets = Json.Arr(Json.Get(d, "credits_expiry_buckets"));
                    if (buckets != null)
                    {
                        foreach (object b in buckets)
                        {
                            Dictionary<string, object> bd = Json.Obj(b);
                            if (bd == null) continue;
                            DateTime bt = ParseTime(Json.Str(bd, "expires_at", ""));
                            long remain = Json.Long(bd, "remain", 0);
                            if (bt == DateTime.MinValue) continue;
                            if (bt <= limit && bt >= now.AddDays(-1))
                            {
                                expiring += remain;
                                if (remain > 0) expiringCount++;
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

            snap.CreditsSum = sum;
            snap.CreditsTotalSum = totalSum;
            snap.CreditsAvailable = avail;
            snap.AccountsAvailable = availCount;
            snap.TokensSum = tokens;
            snap.ExpiringRemain = expiring;
            snap.ExpiringCount = expiringCount;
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
