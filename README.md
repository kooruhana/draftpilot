# DraftPilot

[简体中文](#简体中文) · [English](#english)

## 简体中文

DraftPilot 是一个用在《英雄联盟》选人阶段的 Windows 小窗。先手看五路强度榜，对手亮英雄后查对位胜率。你收藏的英雄优先显示。

- **轻量**　Windows 原生应用，下载包约 3.2 MB，已包含英雄头像和对位横幅。
- **无广告**　选人界面没有广告横幅或推广弹窗。
- **快速响应**　按热键呼出小窗即可输入英雄名。搜索在本机完成，有缓存的对位数据直接显示。

### 开始使用

1. 解压 `DraftPilot-Windows.zip`，运行 `DraftPilot.exe`。需要 Windows 和 .NET Framework 4.8。如果 PickDesk 还在托盘里，先退出旧版。DraftPilot 会继续读取原有英雄池和缓存。
2. 首次打开默认显示简体中文。点击标题栏的 **EN** 切换英文，点击 **中文** 切回。选择会自动保存，在对位页面也能直接切换。
3. 选择分路，点 ☆ 收藏英雄，或打开「编辑英雄池」。各位置独立保存。输入「阿狸」「九尾妖狐」或 `Ahri`，按回车即可查看对位。点「清除」返回盲选榜。
4. 按 `Ctrl+Shift+F10` 呼出小窗并聚焦搜索框。小窗有焦点时再按一次可收起。热键被占用时依次尝试同组合键的 F9、F8，底部显示实际热键。双击托盘图标也可打开，托盘菜单提供退出。

### 数据与本地设置

分路 Tier、胜率和场次来自 OP.GG 默认分路榜。「我方胜率」指你准备选择的英雄打敌方英雄的胜率。胜率和场次优先取自对线指南，缺少时沿用推荐名单里的记录。「好打」「难打」来自推荐名单，「有统计」表示有对局数字，「暂无数据」表示两个来源都没有该对位。指南使用 OP.GG 默认范围，推荐名单按钻石以上排位查询。

程序直接调用 OP.GG 官方接口，无需 API 密钥。每个分路的榜单以及各敌方英雄的指南、推荐名单各缓存一小时。首次查询或缓存过期后需要联网，可从「数据 → 刷新当前数据」手动刷新。头像和横幅随程序提供。

新安装的设置保存在 `%LOCALAPPDATA%\DraftPilot\preferences.json`，缓存位于同目录的 `opgg-v1\`。已有 PickDesk 目录时继续使用 `%LOCALAPPDATA%\PickDesk\`。

## English

DraftPilot is a small Windows companion for League of Legends champion select. Browse all five role tier lists for a blind pick, or enter an enemy champion to compare matchups. Champions in your personal pool appear first.

- **Lightweight.** The native Windows app is about 3.2 MB to download, including champion portraits and matchup banners.
- **Ad-free.** The champion select window has no ads or promotional pop-ups.
- **Fast and responsive.** Press the hotkey and start typing. Champion search runs locally, and cached matchup stats appear immediately.

### Getting started

1. Extract `DraftPilot-Windows.zip` and run `DraftPilot.exe`. Windows and .NET Framework 4.8 are required. When upgrading from PickDesk, quit the old app from the system tray first. DraftPilot reuses your existing pools and cache.
2. The first launch defaults to Simplified Chinese. Click **EN** in the title bar for English or **中文** to switch back. The app remembers your choice, and you can switch while viewing a matchup.
3. Choose a role. Click ☆ to add a champion or open **Edit pool**. Each role has its own pool. Type `Ahri`, `阿狸` or `九尾妖狐` and press Enter to compare picks against Ahri. Click **Clear** to return to the tier list.
4. Press `Ctrl+Shift+F10` to open the window and focus search. Press it again while the window has focus to hide it. If the shortcut is taken, DraftPilot tries F9 and then F8 with the same modifiers. The footer displays the active shortcut. You can also double-click the tray icon to open the app or use its menu to quit.

### Data and local settings

Lane tiers, win rates and games come from OP.GG’s default role rankings. **Pick win %** is the win rate of the candidate you would play against the selected enemy. Wins and games come from the lane guide when available, then from the shortlist. **Favorable** and **Unfavorable** are shortlist recommendations. **Stats only** means the guide has numbers for the pair. **No data** means neither source reported it. The guide uses OP.GG’s default scope. Shortlist queries request Diamond+ ranked data.

DraftPilot queries OP.GG directly and requires no API key. Role rankings, enemy matchup guides and shortlists are cached separately for one hour. First-time and expired queries require internet access. Use **Data → Refresh data** to request an update. Champion portraits and banners are bundled locally.

New installations store settings in `%LOCALAPPDATA%\DraftPilot\preferences.json` and the cache in the adjacent `opgg-v1\` folder. Installations with an existing PickDesk directory continue using `%LOCALAPPDATA%\PickDesk\`.

## 构建与验证 / Build and checks

在已安装 .NET SDK 的 Windows 上从源码目录运行。Run these commands in PowerShell from the source directory on Windows with the .NET SDK installed.

```powershell
.\build.ps1
.\build.ps1 -Check
.\build.ps1 -Live -WindowCheck
```

- `-Check` 运行离线回归。Runs offline regression checks.
- `-Live` 查询真实分路和对位数据。Queries live role and matchup data.
- `-WindowCheck` 使用独立测试设置验证窗口、语言切换和热键。Exercises the window, language switch and hotkey with isolated test settings. Both live and window checks require connectivity.

构建输出 / Build outputs: `out/DraftPilot.exe`, `release/DraftPilot-Windows.zip`.

DraftPilot 是独立个人工具。DraftPilot is an independent personal tool. League of Legends and its associated trademarks belong to Riot Games. [OP.GG MCP](https://github.com/opgginc/opgg-mcp) · [Riot Data Dragon](https://developer.riotgames.com/docs/lol#data-dragon)
