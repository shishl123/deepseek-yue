using System;
using System.Globalization;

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
