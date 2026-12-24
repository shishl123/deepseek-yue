using System;
using System.Globalization;

namespace DshPet
{
    public enum AccountKind
    {
        Available = 0,
        Disabled = 1,
        Paused = 2,
        Breaker = 3,
        Degraded = 4,
        HardCredit = 5,
        SoftRate = 6,
        AuthBlocked = 7
    }

    /// <summary>
    /// 账号状态派生：唯一口径来自 WorkBuddy2API /status 的账号字段，
    /// 公式对齐上游面板 renderAccounts()：
    ///   禁用 → 暂停选号 → 熔断 → 连败降权 → 积分冷却 → 限流冷却 → 可用
    /// 模型级限流（rate_limited_models）是独立维度，不改变账号状态。
    /// </summary>
    public class AccountState
    {
        public AccountKind Kind = AccountKind.Available;
        public int RemainingSec;
        public DateTime Until = DateTime.MinValue;
        public string Label = "";
        public string ReasonText = "";
        public string RawReason = "";

        public bool IsAbnormal { get { return Kind != AccountKind.Available; } }

        public bool IsCoolingKind
        {
            get
            {
                return Kind == AccountKind.Breaker || Kind == AccountKind.Degraded
                    || Kind == AccountKind.HardCredit || Kind == AccountKind.SoftRate;
            }
        }

        public string Key { get { return KeyOf(Kind); } }

        /// <summary>
        /// "熔断 · 15分00秒" / "积分冷却 · 到 04:00"；禁用/暂停/可用不附加时间。
        /// 积分冷却固定到次日 04:00 签到恢复，直接显示到点时刻比倒计时更好读。
        /// </summary>
        public string ShortLabel
        {
            get
            {
                if (Kind == AccountKind.HardCredit && Until != DateTime.MinValue)
                    return Label + " · 到 " + Until.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture);
                if (IsCoolingKind && RemainingSec > 0) return Label + " · " + Dur(RemainingSec);
                if (IsCoolingKind) return Label + " · 即将结束";
                return Label;
            }
        }

        public static string KeyOf(AccountKind k)
        {
            switch (k)
            {
                case AccountKind.Disabled: return "disabled";
                case AccountKind.Paused: return "paused";
                case AccountKind.Breaker: return "breaker";
                case AccountKind.Degraded: return "degraded";
                case AccountKind.HardCredit: return "hard_credit";
                case AccountKind.SoftRate: return "soft_rate";
                case AccountKind.AuthBlocked: return "auth_blocked";
                default: return "available";
            }
        }

        public static string LabelOf(AccountKind k)
        {
            switch (k)
            {
                case AccountKind.Disabled: return "禁用";
                case AccountKind.Paused: return "暂停选号";
                case AccountKind.Breaker: return "熔断";
                case AccountKind.Degraded: return "连败降权";
                case AccountKind.HardCredit: return "积分冷却";
                case AccountKind.SoftRate: return "限流冷却";
                case AccountKind.AuthBlocked: return "鉴权受阻";
                default: return "可用";
            }
        }

        public static AccountState Derive(AccountInfo a, DateTime now)
        {
            AccountState st = new AccountState();
            if (a == null) { st.Label = LabelOf(AccountKind.Available); return st; }

            double bl = a.BreakerUntil != DateTime.MinValue ? (a.BreakerUntil - now).TotalSeconds : 0;
            double dg = a.DegradeUntil != DateTime.MinValue ? (a.DegradeUntil - now).TotalSeconds : 0;
            double cr = a.CoolRemainingSec > 0 ? (double)a.CoolRemainingSec : 0;
            if (cr <= 0 && a.Cooling && a.CoolUntil != DateTime.MinValue)
            {
                // 老实例没有 cool_remaining_sec：只从 until 现算；熔断剩余由 bl 单独参与 max
                double u = (a.CoolUntil - now).TotalSeconds;
                if (u > 0) cr = u;
            }
            if (cr < 0) cr = 0;
            if (bl < 0) bl = 0;
            if (dg < 0) dg = 0;
            double cool = Math.Max(cr, Math.Max(bl, dg));
            int coolSec = cool > 0 ? (int)Math.Ceiling(cool) : 0;

            if (a.Disabled)
            {
                st.Kind = AccountKind.Disabled;
                st.RawReason = a.DisabledReason.Length > 0 ? a.DisabledReason : a.Reason;
                // 上游没给原因时保持为空：明细显示「—」，气泡用兜底文案「未给原因」
                st.ReasonText = TranslateReason(st.RawReason);
            }
            else if (a.AuthBlocked)
            {
                // 工作台部署实例新增的账号级准入状态：不体现在 cooling/disabled，但已移出 healthy。
                // 优先级：禁用 > 鉴权受阻 > 暂停选号 > 冷却类；暂停/禁用原因放 tooltip 分开写。
                st.Kind = AccountKind.AuthBlocked;
                st.RawReason = a.LastAuthError ?? "";
                st.ReasonText = TranslateAuthError(TextRepair.Display(st.RawReason), a.AuthFailures);
            }
            else if (a.Paused)
            {
                st.Kind = AccountKind.Paused;
                st.ReasonText = "运营暂停选号，仍照常保号";
            }
            else if (cool > 0.0)
            {
                bool breakerKind = string.Equals(a.CoolKind, "breaker", StringComparison.OrdinalIgnoreCase);
                if (bl > Math.Max(cr, dg) || (breakerKind && bl > 0))
                {
                    st.Kind = AccountKind.Breaker;
                    st.RemainingSec = (int)Math.Ceiling(Math.Max(bl, cool));
                    st.RawReason = a.Reason;
                    if (a.BreakerFails > 0)
                        st.ReasonText = "连续失败 " + a.BreakerFails.ToString(CultureInfo.InvariantCulture) + " 次熔断";
                    else if (TranslateReason(a.Reason).Length > 0)
                        st.ReasonText = TranslateReason(a.Reason);
                    else
                        st.ReasonText = "熔断中";
                }
                else if (dg > cr)
                {
                    st.Kind = AccountKind.Degraded;
                    st.RemainingSec = (int)Math.Ceiling(dg);
                    st.RawReason = a.Reason;
                    if (a.ConsecutiveFails > 0)
                        st.ReasonText = "连续失败 " + a.ConsecutiveFails.ToString(CultureInfo.InvariantCulture) + " 次，降权中";
                    else if (TranslateReason(a.Reason).Length > 0)
                        st.ReasonText = TranslateReason(a.Reason);
                    else
                        st.ReasonText = "连续失败降权";
                }
                else
                {
                    bool hard = string.Equals(a.CoolKind, "hard_credit", StringComparison.OrdinalIgnoreCase);
                    if (!hard && a.CoolKind.Length == 0 && a.Cooling)
                    {
                        // 老实例缺 cool_kind：从 reason 关键词回落
                        string lowR = (a.Reason ?? "").ToLowerInvariant();
                        if (lowR.Contains("余额不足") || lowR.Contains("insufficient") || lowR.Contains("hard_credit")) hard = true;
                    }
                    st.Kind = hard ? AccountKind.HardCredit : AccountKind.SoftRate;
                    st.RemainingSec = coolSec;
                    st.RawReason = a.Reason;
                    string tr = TranslateReason(a.Reason);
                    if (hard)
                        st.ReasonText = tr.Length > 0 ? tr : "积分不足，等签到恢复";
                    else
                        st.ReasonText = tr.Length > 0 ? tr : "上游限流";
                }
            }
            else
            {
                st.Kind = AccountKind.Available;
            }

            st.Label = LabelOf(st.Kind);
            if (st.RemainingSec > 0)
            {
                // 截止时刻优先取上游固定时间戳（用于状态差集稳定比较，避免每轮 now+剩余秒 漂移）；
                // 只有缺时间戳的老实例才回落到 now + 剩余秒。
                DateTime anchor = DateTime.MinValue;
                if (st.Kind == AccountKind.Breaker && a.BreakerUntil != DateTime.MinValue) anchor = a.BreakerUntil;
                else if (st.Kind == AccountKind.Degraded && a.DegradeUntil != DateTime.MinValue) anchor = a.DegradeUntil;
                else if ((st.Kind == AccountKind.HardCredit || st.Kind == AccountKind.SoftRate)
                         && a.CoolUntil != DateTime.MinValue && a.CoolUntil > now) anchor = a.CoolUntil;
                st.Until = anchor != DateTime.MinValue ? anchor : now.AddSeconds(st.RemainingSec);
            }
            return st;
        }

        /// <summary>
        /// 鉴权受阻（auth_blocked）的原因文案：输入是已做乱码修复的 last_auth_error。
        /// 末尾追加「已失败 N 次」（auth_failures；N=0 不写）。
        /// </summary>
        public static string TranslateAuthError(string decoded, long failures)
        {
            string text;
            if (string.IsNullOrEmpty(decoded) || decoded.Trim().Length == 0)
            {
                text = "鉴权受阻（上游未给原文）";
            }
            else
            {
                string t = decoded.Trim();
                string low = t.ToLowerInvariant();
                if (low.Contains("401") && (low.Contains("重验") || low.Contains("recheck") || low.Contains("balance")))
                {
                    bool gw = low.Contains("gateway html");
                    text = "重验余额：上游401鉴权失败" + (gw ? "（gateway HTML）" : "") + "，需重新登录/刷新授权";
                }
                else if (low.Contains("401"))
                {
                    text = "上游鉴权失败(401)，需重新登录/刷新授权";
                }
                else
                {
                    text = t.Length > 48 ? t.Substring(0, 48) + "…" : t;
                }
            }
            if (failures > 0) text += " · 已失败 " + failures.ToString(CultureInfo.InvariantCulture) + " 次";
            return text;
        }

        /// <summary>上游 reason 原文 → 一句人话。只在状态属于禁用/冷却时展示其结果。</summary>
        public static string TranslateReason(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string t = TextRepair.Display(raw).Trim();
            string low = t.ToLowerInvariant();

            if (low.Contains("refresh session dead") || (low.Contains("refresh token") && low.Contains("invalid")))
                return "刷新令牌失效，需重新登录";
            if (low.Contains("12153") || low.Contains("session dead"))
                return "会话失效(12153)，需重新登录";
            if (low.Contains("11140") && (low.Contains("restricted") || low.Contains("request illegal")))
                return "上游风控限制(11140)，需在 WorkBuddy 内申诉";
            if (low.Contains("11140"))
                return "上游限制(11140)";
            if (low.Contains("11102"))
                return "模型不可用(11102)";
            if (low.Contains("6004"))
                return "模型限流(6004)";
            if (low.Contains("manual") || low.Contains("手工禁用"))
                return "人工禁用";
            if (low.Contains("waf") && low.Contains("403"))
                return "网关 WAF 拦截(403)";
            if (low.Contains("余额不足") || low.Contains("insufficient") || low.Contains("hard_credit"))
                return "积分不足，等签到恢复";
            if (low.Contains("consecutive failures"))
                return "连续失败降权";
            if (low.Contains("429") || low.Contains("rate limit") || low.Contains("rate-limit"))
                return "上游限流(429)";
            if (low.Contains("unauthorized") || low.Contains("401"))
                return "鉴权失败(401)";
            if (low.Contains("timeout") || low.Contains("timed out"))
                return "请求超时";
            if (low.Contains("session") && (low.Contains("expire") || low.Contains("expired")))
                return "会话过期";
            return t.Length > 32 ? t.Substring(0, 32) + "…" : t;
        }

        /// <summary>与 WorkBuddy2API 面板 dur() 同款：1时02分 / 5分12秒 / 28秒（负数按 0）。</summary>
        public static string Dur(int seconds)
        {
            if (seconds < 0) seconds = 0;
            int h = seconds / 3600;
            int m = (seconds % 3600) / 60;
            int s = seconds % 60;
            if (h > 0) return h.ToString(CultureInfo.InvariantCulture) + "时" + m.ToString("00", CultureInfo.InvariantCulture) + "分";
            if (m > 0) return m.ToString(CultureInfo.InvariantCulture) + "分" + s.ToString("00", CultureInfo.InvariantCulture) + "秒";
            return s.ToString(CultureInfo.InvariantCulture) + "秒";
        }
    }
}
