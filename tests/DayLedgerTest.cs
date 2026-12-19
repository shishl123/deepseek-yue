using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DshPet;

// 控制台自测：csc /target:exe /out:DayLedgerTest.exe tests\DayLedgerTest.cs src\DayLedger.cs
// 用法：DayLedgerTest.exe [balance-yyyyMMdd.csv]
internal static class DayLedgerTest
{
    static int _fail;

    static void Check(string name, bool ok, string detail)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + "   " + detail);
        if (!ok) _fail++;
    }

    static string[] Rows(params string[] rows)
    {
        // 每行：credits_sum,credits_total,delta,note
        List<string> list = new List<string>();
        list.Add("time,credits_sum,credits_total,healthy,total,cooling,disabled,delta,expiring,locked_accounts,model_locks,note");
        foreach (string r in rows)
        {
            string[] p = r.Split(',');
            list.Add("2026-12-18 23:00:00," + p[0] + "," + p[1] + ",7,7,0,0," + p[2] + ",0,0,," + p[3]);
        }
        return list.ToArray();
    }

    static int Main(string[] args)
    {
        // 1) 真实样本：2026-12-18 当天 CSV，正 delta 合计 1009，其中 849 是 23:13:57 的刷新校正
        string csv = args.Length > 0 ? args[0] : Path.Combine("tests", "data", "balance-20261218.csv");
        if (File.Exists(csv))
        {
            long got = DayLedger.SumConsumed(File.ReadAllLines(csv));
            Check("fixture 2026-12-18 -> 160", got == 160, "got=" + got + " expect=160 (1009 - 849 sync)");
        }
        else
        {
            Check("fixture exists", false, csv);
        }

        // 2) IsSync 判定
        Check("IsSync(8397,7528)=true", DayLedger.IsSync(8397, 7528), "total changed -> correction");
        Check("IsSync(8397,8397)=false", !DayLedger.IsSync(8397, 8397), "total same -> real consume");
        Check("IsSync(-1,7528)=false", !DayLedger.IsSync(-1, 7528), "no previous row");

        // 3) 合成样本：只有 consume 且 total 未变才计数
        string[] rows = Rows(
            "7779,8397,0,ok",          // 基准
            "7778,8397,1,consume",     // 计 1
            "7770,8397,8,consume",     // 计 8
            "7700,8397,70,consume",    // 计 70
            "7619,8397,81,consume",    // 计 81  -> 小计 160
            "6770,7528,849,consume",   // 旧版本写下的校正行（total 变了）-> 跳过
            "6770,7528,0,ok",
            "6800,7528,-30,recharge",  // 入账 -> 不计
            "6800,7528,0,ok",
            "6799,7528,1,consume",     // 计 1 -> 161
            "6799,7528,0,error",       // 失败轮
            "6799,7528,0,error",
            "6798,7528,1,consume",     // 计 1 -> 162
            "6798,7528,1234,demo"      // 演示 -> 不计
        );
        long synth = DayLedger.SumConsumed(rows);
        Check("synthetic rows -> 162", synth == 162, "got=" + synth + " expect=162");

        // 4) 新逻辑写的 sync 行也不计
        string[] rows2 = Rows(
            "7619,8397,0,ok",
            "6770,7528,849,sync",
            "6770,7528,0,ok"
        );
        Check("new sync row ignored -> 0", DayLedger.SumConsumed(rows2) == 0, "got=" + DayLedger.SumConsumed(rows2));

        // 5) 模拟 OnSnapshot 决策：23:13:57 那一轮不应该加进 _dayConsumed
        long day = 160;
        long prev = 7619, prevTotal = 8397;
        long cur = 6770, curTotal = 7528;
        bool counted = prev > cur && !DayLedger.IsSync(prevTotal, curTotal);
        Check("23:13:57 refresh not counted", !counted, "would add " + (prev - cur));
        // 正常一轮：total 没变，应计入
        bool counted2 = 7779 > 7778 && !DayLedger.IsSync(8397, 8397);
        Check("normal drop counted", counted2, "+1");
        Console.WriteLine("day(before)=" + day + " -> after sync stays " + day + ", after normal drop " + (day + 1));

        Console.WriteLine(_fail == 0 ? "ALL PASS" : (_fail + " FAILED"));
        return _fail == 0 ? 0 : 1;
    }
}
