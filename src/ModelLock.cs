using System;
using System.Globalization;
using System.Text;

namespace DshPet
{
    /// <summary>
    /// 单个「账号 × 模型」维度的限流锁。
    /// 账号级（accounts[].rate_limited_models）与池级（model_locks）共用同一结构：
    /// 账号级带 Uid/Nickname，池级带 Total/Servable/State。
    /// </summary>
    public class ModelLock
    {
        public string Uid = "";
        public string Nickname = "";
        public string Realm = "";
        public string Model = "";
        public string Kind = "";
        public string Reason = "";
        public string UntilRaw = "";
        public DateTime Until = DateTime.MinValue;   // MinValue = 未定期
        public DateTime ResetAt = DateTime.MinValue;

        // 仅池级视图有
        public int Total = -1;
        public int Servable = -1;
        public int Locked = -1;
        public string State = "";

        public string Key { get { return KeyOf(Uid, Realm, Model); } }

        public static string KeyOf(string uid, string realm, string model)
        {
            return (uid == null ? "" : uid) + "|" + (realm == null ? "" : realm) + "|" + (model == null ? "" : model);
        }

        public bool HasUntil { get { return Until != DateTime.MinValue; } }

        public double RemainMinutes()
        {
            if (!HasUntil) return -1;
            return (Until - DateTime.Now).TotalMinutes;
        }

        /// <summary>剩余时间短文本：28分 / 1.5小时 / 未定 / 即将解。</summary>
        public string RemainText()
        {
            if (!HasUntil) return "未定";
            double m = RemainMinutes();
            if (m <= 0) return "即将解";
            if (m < 1) return "<1分";
            if (m < 60) return ((int)Math.Round(m)).ToString(CultureInfo.InvariantCulture) + "分";
            if (m < 60 * 24) return (m / 60).ToString("0.#", CultureInfo.InvariantCulture) + "小时";
            return (m / 1440).ToString("0.#", CultureInfo.InvariantCulture) + "天";
        }

        /// <summary>解锁时刻：当天只给 HH:mm，跨天带日期。</summary>
        public string UntilText()
        {
            if (!HasUntil) return "未定";
            DateTime t = Until.ToLocalTime();
            if (t.Date == DateTime.Now.Date) return t.ToString("HH:mm", CultureInfo.InvariantCulture);
            return t.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public string UntilIso()
        {
            if (!HasUntil) return "";
            return Until.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        // ---------- 账号级模型锁的展示口径（与 WorkBuddy2API 面板 rateLimitMeta 对齐） ----------

        /// <summary>11102「该模型不可用」与 6004「模型限流」是两种事，文案不能混。</summary>
        public bool IsUnavailable
        {
            get { return string.Equals(Kind, "model_unavailable", StringComparison.OrdinalIgnoreCase); }
        }

        public bool HasReset { get { return ResetAt != DateTime.MinValue; } }

        /// <summary>上游口径的「恢复时刻」：有 reset_at 用 reset_at，否则 until。</summary>
        public DateTime Deadline { get { return HasReset ? ResetAt : Until; } }

        public static long SecondsLeft(DateTime deadline, DateTime now)
        {
            if (deadline == DateTime.MinValue) return -1;
            double s = (deadline - now).TotalSeconds;
            if (s <= 0) return 0;
            return (long)Math.Ceiling(s);
        }

        public static string Clock(DateTime t, DateTime now)
        {
            if (t == DateTime.MinValue) return "未定";
            DateTime lt = t.ToLocalTime();
            if (lt.Date == now.Date) return lt.ToString("HH:mm", CultureInfo.InvariantCulture);
            return lt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        /// <summary>表格里的短描述：限流 · 剩 1时02分 / 11102 不可用 · 剩 28分 · 等重新探测。</summary>
        public string CellText(DateTime now)
        {
            if (IsUnavailable)
            {
                long u = SecondsLeft(Until, now);
                if (u > 0) return "11102 不可用 · 剩 " + AccountState.Dur((int)u);
                return "11102 不可用 · 等重新探测";
            }
            long left;
            if (HasReset && HasUntil && Until < ResetAt && Until > now)
                left = SecondsLeft(Until, now);
            else
                left = SecondsLeft(Deadline, now);
            string prefix = (Reason ?? "").IndexOf("6004", StringComparison.Ordinal) >= 0 ? "6004 限流" : "限流";
            if (left > 0) return prefix + " · 剩 " + AccountState.Dur((int)left);
            if (left < 0) return prefix + " · 时间未知";
            return prefix + " · 待恢复";
        }

        /// <summary>tooltip 的长描述：原文原因 + 双时钟（网关最早重试 / 上游称恢复）。</summary>
        public string DetailText(DateTime now)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Model);
            if (Realm.Length > 0) sb.Append(" @").Append(Realm);
            sb.Append('\n');
            if (Reason.Length > 0) sb.Append("原文：").Append(Reason).Append('\n');
            if (IsUnavailable)
            {
                sb.Append("11102 模型不可用（上游无此模型），不是账号被限流；等待重新探测或切换模型");
                long u = SecondsLeft(Until, now);
                if (Until != DateTime.MinValue)
                    sb.Append('\n').Append(u > 0 ? ("预计 " + Clock(Until, now) + " 后重试（剩 " + AccountState.Dur((int)u) + "）") : "已到预计重试时刻，等待重新探测");
                return sb.ToString();
            }
            if (HasReset && HasUntil)
            {
                if (Until < ResetAt)
                {
                    long u = SecondsLeft(Until, now);
                    long r = SecondsLeft(ResetAt, now);
                    sb.Append("网关最早重试：").Append(Clock(Until, now));
                    sb.Append(u > 0 ? "（剩 " + AccountState.Dur((int)u) + "）" : "（已到）").Append('\n');
                    sb.Append("上游称恢复：").Append(Clock(ResetAt, now));
                    sb.Append(r > 0 ? "（剩 " + AccountState.Dur((int)r) + "）" : "（已到）");
                }
                else
                {
                    long r = SecondsLeft(ResetAt, now);
                    sb.Append("预计恢复：").Append(Clock(ResetAt, now));
                    sb.Append(r > 0 ? "（剩 " + AccountState.Dur((int)r) + "）" : "（已到）");
                    if (Until != ResetAt) sb.Append("\n网关重试：" ).Append(Clock(Until, now));
                }
                return sb.ToString();
            }
            if (HasReset)
            {
                long r = SecondsLeft(ResetAt, now);
                sb.Append("上游重置：").Append(Clock(ResetAt, now));
                sb.Append(r > 0 ? "（剩 " + AccountState.Dur((int)r) + "）" : "（已到）");
            }
            else if (HasUntil)
            {
                long u = SecondsLeft(Until, now);
                sb.Append("预计恢复：").Append(Clock(Until, now));
                sb.Append(u > 0 ? "（剩 " + AccountState.Dur((int)u) + "）" : "（已过，等待恢复）");
            }
            else
            {
                sb.Append("恢复时间未知");
            }
            return sb.ToString();
        }

        /// <summary>解析 RFC3339 / 带偏移时间；空值与 0001-01-01 一律视为「未定」。</summary>
        public static DateTime ParseTime(string s)
        {
            if (string.IsNullOrEmpty(s)) return DateTime.MinValue;
            string t = s.Trim();
            if (t.Length >= 4 && t.StartsWith("0001", StringComparison.Ordinal)) return DateTime.MinValue;
            DateTime dt;
            if (!DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out dt))
                return DateTime.MinValue;
            if (dt.Year <= 1) return DateTime.MinValue;
            if (dt.Kind == DateTimeKind.Utc) return dt.ToLocalTime();
            if (dt.Kind == DateTimeKind.Unspecified) return DateTime.SpecifyKind(dt, DateTimeKind.Local);
            return dt;
        }
    }
}
