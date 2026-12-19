using System;
using System.Collections.Generic;
using System.Globalization;

namespace DshPet
{
    /// <summary>
    /// 今日消耗账本。
    ///
    /// 服务端 /status 没有 daily_budget 字段，今日消耗只能靠本地对 credits_sum 的轮询累计。
    /// 但 credits_sum 下降不全是消费：手动「余额刷新」、积分包过期/回收，会让 credits_sum
    /// 和 credits_total 同时变——那是校正（sync），不是消耗。
    /// 这里把两类变化分开：只有 credits_total 没变的下降才算 consume。
    /// </summary>
    public static class DayLedger
    {
        public const string NoteConsume = "consume";
        public const string NoteSync = "sync";

        /// <summary>本轮变化是不是校正：总额也变了。prevTotal &lt; 0 表示没有上一轮可比。</summary>
        public static bool IsSync(long prevTotal, long curTotal)
        {
            return prevTotal >= 0 && curTotal != prevTotal;
        }

        /// <summary>
        /// 把 balance-*.csv 里属于「当天真实消耗」的行加起来。
        /// 只认 note=consume 且 credits_total 相比上一行没变的行：
        ///  - recharge / ok / start / error / demo / sync 都不算；
        ///  - 旧版本把校正写成了 consume（例如 2026-12-18 23:13:57 的 849），
        ///    这里按「credits_total 变了」识别并跳过，历史文件不用改。
        /// </summary>
        public static long SumConsumed(IEnumerable<string> lines)
        {
            long sum = 0;
            long prevTotal = -1;
            foreach (string line in lines)
            {
                if (string.IsNullOrEmpty(line)) continue;
                string[] parts = line.Split(',');
                if (parts.Length < 9) continue;
                if (parts[0] == "time") continue;          // 表头
                string note = parts[parts.Length - 1].Trim();
                if (note == "error") continue;              // 失败轮：字段是 0，不能拿来当基准
                long total;
                if (!long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out total))
                    continue;
                long d;
                bool hasDelta = long.TryParse(parts[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out d);
                bool consume = hasDelta && d > 0 && note == NoteConsume && !IsSync(prevTotal, total);
                if (consume) sum += d;
                prevTotal = total;
            }
            return sum;
        }
    }
}
