using System.Collections.Generic;

namespace DraftPilot
{
    internal static class UiText
    {
        public static bool English { get; set; }
        private static readonly string[] ChineseRoles = { "上路", "打野", "中路", "下路", "辅助" };
        private static readonly string[] EnglishRoles = { "Top", "Jungle", "Mid", "Bot", "Support" };
        public static string[] Roles { get { return English ? EnglishRoles : ChineseRoles; } }
        public static string Title => English ? "Matchups" : "对位速查";
        public static string Open => English ? "Open DraftPilot" : "打开对位速查";
        public static string Exit => English ? "Exit" : "退出";
        public static string Pin => English ? "Pin" : "置顶";
        public static string Minimize => English ? "Minimize" : "最小化";
        public static string Hide => English ? "Hide to tray" : "收回托盘";
        public static string Opponent => English ? "Enemy champion" : "敌方英雄";
        public static string Search => English ? "Search for an enemy champion" : "搜索或更换敌方英雄";
        public static string Clear => English ? "Clear" : "清除";
        public static string OnlyPool => English ? "Pool only" : "只看英雄池";
        public static string EditPool => English ? "Edit pool" : "编辑英雄池";
        public static string Data => English ? "Data ▾" : "数据 ▾";
        public static string Refresh => English ? "Refresh data" : "刷新当前数据";
        public static string AboutMenu => English ? "About and data sources" : "关于与统计口径";
        public static string LinkError => English ? "Could not open OP.GG." : "无法打开 OP.GG。";
        public static string Reading => English ? "Reading local data…" : "正在读取本地数据…";
        public static string Pool => English ? "★" : "池";
        public static string Champion => English ? "Champion" : "英雄";
        public static string LaneRate => English ? "Lane win %" : "分路胜率";
        public static string Matchup => English ? "Matchup" : "对位";
        public static string PickRate => English ? "Pick win %" : "我方胜率";
        public static string Games => English ? "Games" : "场次";
        public static string LaneTime => English ? "  ·  Lane list at " : "  ·  分路榜取于 ";
        public static string GuideTime => English ? "  ·  Guide at " : "  ·  指南取于 ";
        public static string PicksTime => English ? "  ·  Picks at " : "  ·  推荐取于 ";
        public static string GuideError => English ? "Guide update failed. " : "对线指南刷新失败。";
        public static string PicksError => English ? "Pick update failed. " : "推荐名单刷新失败。";
        public static string LaneError => English ? "Lane update failed. " : "分路榜刷新失败。";
        public static string Loading => English ? "Loading OP.GG…" : "正在查询 OP.GG…";
        public static string NoSamples => English ? "No matchup samples for this role." : "OP.GG 暂无这个分路的对位样本。";
        public static string Suggestions => English ? "Counter picks" : "对位建议";
        public static string Ranking => English ? "Lane tier list" : "分路榜单";
        public static string MatchGames => English ? "Games" : "对位场次";
        public static string LaneGames => English ? "Games" : "分路场次";
        public static string CountSuffix => English ? " matchups" : " 组对位";
        public static string Strong => English ? "Favorable" : "好打";
        public static string Weak => English ? "Unfavorable" : "难打";
        public static string Stats => English ? "Stats only" : "有统计";
        public static string NoData => English ? "No data" : "暂无数据";
        public static string TierTip => English ? "Tier in the OP.GG lane list" : "OP.GG 默认分路榜的梯队";
        public static string GuideTip => English ? "Calculated from guide wins and games" : "按对线指南的胜场和场次计算";
        public static string ShortlistTip => English ? "Matchup win rate from OP.GG's shortlist" : "OP.GG 推荐名单中的对位胜率";
        public static string NoPool => English ? " · No pool results" : " · 英雄池暂无结果";
        public static string PoolSuffix => English ? " pool" : "英雄池";
        public static string PoolSearch => English ? "Search pool" : "搜索英雄池";
        public static string NameSearch => English ? "Search Chinese or English names" : "搜索中英文英雄名";
        public static string Save => English ? "Save pool" : "保存英雄池";
        public static string EnemyPrefix => English ? "Enemy " : "敌方";
        public static string AboutTitle => English ? "About DraftPilot" : "关于对位速查";
        public static string HotkeyError => English ? "Hotkey unavailable (" : "热键不可用 (";
        public static string TrayFallback => English ? "). Open from tray." : ")，可从托盘打开";
        public static string SaveError => English ? "Could not save settings." : "保存本地设置失败。";
        public static string About => English
            ? "Lane tiers, win rates and games come from OP.GG. Times show when this computer fetched the data.\r\n\r\nMatchup numbers use the lane guide when available, then the shortlist. Favorable and Unfavorable are OP.GG recommendations from your pick’s perspective. Stats only means the guide reports games without a recommendation.\r\n\r\nYour pool comes first. Within each group, favorable picks lead and stats-only picks are ordered by games. Champion names and art come from Riot Data Dragon."
            : "分路榜来自 OP.GG。时间表示本机取数时间。\r\n\r\n对位胜率和场次优先取自对线指南，缺少时采用推荐记录。好打和难打来自 OP.GG 推荐名单，均从我方英雄看。有统计表示指南提供了数据。\r\n\r\n英雄池优先。同组先列好打的英雄，只有统计的英雄按场次排列。英雄名称和图片来自 Riot Data Dragon。";

        private static readonly Dictionary<string, string> ChineseErrors = new Dictionary<string, string>
        {
            { "OP.GG rate limit reached. Try again later.", "OP.GG 暂时限流，请稍后刷新。" },
            { "OP.GG could not complete the query. Try again later.", "OP.GG 未能完成该查询，请稍后刷新。" },
            { "OP.GG rejected the query.", "OP.GG 拒绝了本次查询。" },
            { "Unexpected OP.GG response format.", "OP.GG 返回的数据格式有变化。" },
            { "Check your connection and refresh.", "请检查网络后刷新。" },
        };

        public static string Error(string message)
        {
            string translation;
            return !English && ChineseErrors.TryGetValue(message, out translation) ? translation : message;
        }
    }
}
