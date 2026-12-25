using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace DshPet
{
    /// <summary>账号明细窗口：状态与原因口径对齐 WorkBuddy2API（pool.statusOf + panel renderAccounts）。</summary>
    public class DetailsForm : Form
    {
        readonly Snapshot _snap;

        public DetailsForm(Snapshot snap, string fontName, Config cfg)
        {
            _snap = snap;
            Text = "WorkBuddy2API 积分池 · 账号明细";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1320, 640);
            MinimumSize = new Size(900, 420);
            Font = new Font(fontName, 9f);
            ShowInTaskbar = true;
            try
            {
                string ico = System.IO.Path.Combine(cfg.BaseDir, "assets", "icon.ico");
                if (System.IO.File.Exists(ico)) Icon = new Icon(ico);
            }
            catch { }

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.RowCount = 2;
            root.ColumnCount = 1;
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56f));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            Controls.Add(root);

            // 「限流模型 N」按 (域, 模型) 去重计数，不是锁了几个号
            HashSet<string> lockedModels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelLock l in snap.Locks)
                lockedModels.Add((l.Realm ?? "") + "|" + (l.Model ?? ""));

            Label head = new Label();
            head.Dock = DockStyle.Fill;
            head.TextAlign = ContentAlignment.MiddleLeft;
            head.Padding = new Padding(10, 0, 0, 0);
            head.Font = new Font(fontName, 10f);
            head.Text = string.Format(
                "余额合计 {0}    累计发放 {1}    健康 {2}/{3}    禁用 {4}    鉴权受阻 {5}    暂停 {6}    冷却/降权 {7}    限流模型 {8}    {9} 天内到期 {10}    更新于 {11:HH:mm:ss}",
                N(snap.CreditsSum), N(snap.CreditsTotalSum), snap.Healthy, snap.Total,
                snap.DerivedDisabled, snap.DerivedAuthBlocked, snap.DerivedPaused, snap.DerivedCooling, lockedModels.Count,
                cfg.ExpiryWarnDays, N(snap.ExpiringRemain), snap.At);
            root.Controls.Add(head, 0, 0);

            DataGridView grid = new DataGridView();
            grid.Dock = DockStyle.Fill;
            grid.ReadOnly = true;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = false;
            grid.BackgroundColor = Color.FromArgb(250, 250, 252);
            grid.BorderStyle = BorderStyle.None;
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(238, 241, 248);
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(fontName, 9f, FontStyle.Bold);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(248, 250, 255);
            grid.ShowCellToolTips = true;

            grid.Columns.Add(Col("nickname", "昵称", 86));
            grid.Columns.Add(Col("realm", "区域", 42));
            grid.Columns.Add(Col("state", "状态", 96));
            grid.Columns.Add(Col("reason", "原因/说明", 190));
            grid.Columns.Add(Col("locks", "限流/不可用模型", 165));
            grid.Columns.Add(Col("credits", "当前积分", 62));
            grid.Columns.Add(Col("creditsTotal", "累计积分", 62));
            grid.Columns.Add(Col("earliest", "最早到期", 108));
            grid.Columns.Add(Col("remain", "该批剩余", 58));
            grid.Columns.Add(Col("fails", "连败", 42));
            grid.Columns.Add(Col("okfail", "成功/失败", 68));
            grid.Columns.Add(Col("lastSuccess", "最近成功", 86));
            grid.Columns.Add(Col("lastErr", "最近异常", 86));
            grid.Columns.Add(Col("tokens", "累计 token", 66));
            grid.Columns.Add(Col("requests", "请求数", 48));

            grid.Rows.Clear();
            DateTime now = DateTime.Now;
            foreach (AccountInfo a in snap.Accounts)
            {
                AccountState st = AccountState.Derive(a, now);

                string stateText = st.ShortLabel;
                string reasonText = st.ReasonText.Length > 0 ? st.ReasonText : "—";

                string locksText = "";
                string locksTip = "";
                foreach (ModelLock l in a.Locks)
                {
                    if (locksText.Length > 0) locksText += "、";
                    locksText += l.Model + "(" + l.CellText(now) + ")";
                    if (locksTip.Length > 0) locksTip += "\n\n";
                    locksTip += l.DetailText(now);
                }

                string expiry = "";
                DateTime earliestAt = DateTime.MinValue;
                try
                {
                    DateTime dt;
                    if (DateTime.TryParse(a.EarliestExpiry, CultureInfo.InvariantCulture, DateTimeStyles.None, out dt) && dt.Year > 2000)
                    {
                        earliestAt = dt;
                        expiry = dt.ToString("MM-dd HH:mm");
                    }
                }
                catch { }

                bool unlimited = a.CreditsTotal == -1;
                string creditsText = unlimited ? "不限" : N(a.Credits);
                string totalText = unlimited ? "不限" : N(a.CreditsTotal);
                string okfail = N(a.SuccessCount) + " / " + N(a.ErrTotal);

                // 「最近异常」取业务 last_err 与鉴权 last_auth_fail_at 中较新的有效时间：
                // 鉴权受阻号 last_err 常为零，不能因此显示 —。
                DateTime recentErr = a.LastErr;
                if (a.LastAuthFailAt != DateTime.MinValue && (recentErr == DateTime.MinValue || a.LastAuthFailAt > recentErr))
                    recentErr = a.LastAuthFailAt;

                string cleanName = TextRepair.Display(a.Nickname);
                int idx = grid.Rows.Add(
                    string.IsNullOrEmpty(cleanName) ? "(未命名)" : cleanName,
                    a.Realm.Length > 0 ? a.Realm : "cn",
                    stateText, reasonText, locksText, creditsText, totalText, expiry, N(a.EarliestRemaining),
                    a.ConsecutiveFails.ToString(CultureInfo.InvariantCulture), okfail,
                    FmtShort(a.LastSuccess, now), FmtShort(recentErr, now), N(a.Tokens), N(a.Requests));

                DataGridViewRow row = grid.Rows[idx];
                row.Cells["nickname"].ToolTipText = "uid: " + a.Uid
                    + (a.Enterprise ? "\n企业版账号" : "")
                    + (a.CheckinDone ? "\n今日已签到" : "");
                if (a.InFlight > 0)
                    row.Cells["state"].ToolTipText = "在途请求：" + a.InFlight.ToString(CultureInfo.InvariantCulture);
                if (locksTip.Length > 0)
                    row.Cells["locks"].ToolTipText = locksTip;
                row.Cells["fails"].ToolTipText = "连续失败（业务） " + a.ConsecutiveFails.ToString(CultureInfo.InvariantCulture)
                    + " 次；熔断失败计数 " + a.BreakerFails.ToString(CultureInfo.InvariantCulture)
                    + (a.SoftStreak > 0 ? ("；连续软冷却 " + a.SoftStreak.ToString(CultureInfo.InvariantCulture) + " 次") : "")
                    + (a.AuthBlocked ? ("\n鉴权失败（独立计数） " + a.AuthFailures.ToString(CultureInfo.InvariantCulture) + " 次") : "");
                row.Cells["lastErr"].ToolTipText = "最近业务失败：" + FmtFull(a.LastErr)
                    + "\n最近鉴权失败：" + FmtFull(a.LastAuthFailAt)
                    + "\n最近鉴权成功：" + FmtFull(a.LastAuthOkAt);
                // 「该批剩余」只是最早一批；窗口内合计看 credits_expiring（如 153****9819：161 vs 702）
                StringBuilder expTip = new StringBuilder();
                if (earliestAt != DateTime.MinValue)
                    expTip.Append("最早一批：").Append(FmtFull(earliestAt)).Append("，剩余 ").Append(N(a.EarliestRemaining));
                if (!unlimited && a.CreditsExpiring > 0)
                {
                    if (expTip.Length > 0) expTip.Append('\n');
                    expTip.Append(cfg.ExpiryWarnDays.ToString(CultureInfo.InvariantCulture))
                          .Append(" 天内到期合计：").Append(N(a.CreditsExpiring)).Append("（credits_expiring）");
                }
                if (expTip.Length > 0)
                {
                    row.Cells["earliest"].ToolTipText = expTip.ToString();
                    row.Cells["remain"].ToolTipText = expTip.ToString();
                }
                if (st.IsAbnormal)
                {
                    string tip = BuildReasonTip(a, st);
                    if (tip.Length > 0)
                    {
                        row.Cells["reason"].ToolTipText = tip;
                        row.Cells["state"].ToolTipText = tip;
                    }
                }
                else if (a.LastAuthFailAt != DateTime.MinValue || a.LastAuthOkAt != DateTime.MinValue)
                {
                    string tip = "最近鉴权成功：" + FmtFull(a.LastAuthOkAt) + "\n最近鉴权失败：" + FmtFull(a.LastAuthFailAt);
                    row.Cells["state"].ToolTipText = tip;
                }

                Color color;
                bool paint = true;
                switch (st.Kind)
                {
                    case AccountKind.Disabled: color = Color.FromArgb(150, 60, 60); break;
                    case AccountKind.AuthBlocked: color = Color.FromArgb(200, 80, 40); break;
                    case AccountKind.Paused: color = Color.FromArgb(90, 110, 150); break;
                    case AccountKind.Breaker:
                    case AccountKind.Degraded:
                    case AccountKind.HardCredit:
                    case AccountKind.SoftRate:
                        color = Color.FromArgb(170, 130, 20); break;
                    default:
                        color = Color.FromArgb(190, 60, 60);
                        paint = !unlimited && a.Credits <= 0;
                        break;
                }
                if (paint) row.DefaultCellStyle.ForeColor = color;
            }
            root.Controls.Add(grid, 0, 1);
        }

        static void AppendAuthTip(StringBuilder sb, AccountInfo a)
        {
            string err = TextRepair.Display(a.LastAuthError);
            sb.Append("鉴权失败原文：").Append(err.Length > 0 ? err : "(上游未提供)");
            sb.Append("\n已失败次数：").Append(a.AuthFailures.ToString(CultureInfo.InvariantCulture));
            sb.Append("\n最近鉴权失败：").Append(FmtFull(a.LastAuthFailAt));
            sb.Append("\n最近鉴权成功：").Append(FmtFull(a.LastAuthOkAt));
        }

        static string BuildReasonTip(AccountInfo a, AccountState st)
        {
            StringBuilder sb = new StringBuilder();
            if (st.Kind == AccountKind.Disabled)
            {
                string dr = TextRepair.Display(a.DisabledReason.Length > 0 ? a.DisabledReason : st.RawReason);
                sb.Append("禁用原因原文：").Append(dr.Length > 0 ? dr : "(上游未提供)");
            }
            else if (st.Kind == AccountKind.AuthBlocked)
            {
                AppendAuthTip(sb, a);
            }
            else if (st.IsCoolingKind)
            {
                string cr = TextRepair.Display(st.RawReason);
                sb.Append("冷却原因原文：").Append(cr.Length > 0 ? cr : "(上游未提供)");
            }

            if (st.Kind == AccountKind.Disabled && a.AuthBlocked)
            {
                // 禁用 + 鉴权受阻同时为真：标签按禁用（优先级更高），鉴权信息仍完整列出
                sb.Append("\n另：鉴权受阻\n");
                AppendAuthTip(sb, a);
            }
            if (st.Kind == AccountKind.AuthBlocked && a.Paused)
                sb.Append("\n另：已暂停选号（仍照常保号）");

            if (st.Until != DateTime.MinValue)
                sb.Append("\n预计结束：").Append(st.Until.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
                  .Append("（剩 ").Append(AccountState.Dur(st.RemainingSec)).Append("）");
            if (st.Kind == AccountKind.Breaker || st.Kind == AccountKind.Degraded)
                sb.Append("\n连续失败 ").Append(a.ConsecutiveFails.ToString(CultureInfo.InvariantCulture))
                  .Append(" 次；熔断计数 ").Append(a.BreakerFails.ToString(CultureInfo.InvariantCulture));
            if (a.SoftStreak > 0)
                sb.Append("\n连续软冷却 ").Append(a.SoftStreak.ToString(CultureInfo.InvariantCulture)).Append(" 次");
            if (st.Kind != AccountKind.AuthBlocked && st.Kind != AccountKind.Disabled && a.LastAuthFailAt != DateTime.MinValue)
                sb.Append("\n最近鉴权失败：").Append(FmtFull(a.LastAuthFailAt));
            return sb.ToString();
        }

        static string FmtShort(DateTime t, DateTime now)
        {
            if (t == DateTime.MinValue) return "—";
            DateTime lt = t.ToLocalTime();
            if (lt.Date == now.Date) return lt.ToString("HH:mm", CultureInfo.InvariantCulture);
            return lt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        static string FmtFull(DateTime t)
        {
            if (t == DateTime.MinValue) return "—";
            return t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        static DataGridViewTextBoxColumn Col(string name, string header, int width)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.Name = name;
            c.HeaderText = header;
            c.FillWeight = width;
            c.MinimumWidth = 40;
            c.SortMode = DataGridViewColumnSortMode.Automatic;
            return c;
        }

        static string N(long v)
        {
            return v.ToString("N0", CultureInfo.InvariantCulture);
        }
    }
}
