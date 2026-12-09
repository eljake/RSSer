# RSSer 2.0.27

**Free RSS/Atom feed reader for Windows**

📥 **Download:** [RSSer-Setup.msi](https://github.com/eljake/RSSer/releases/latest/download/RSSer-Setup.msi). It's free. See the [2.0.27 release notes](https://github.com/eljake/RSSer/releases/tag/v2.0.27) for the latest changes.

I built it because, as a security researcher, I needed a feed reader for a specific purpose with a particular set of requirements.

The result is **RSSer**, a small, free Windows RSS reader that keeps me informed without getting in the way. I wanted something simple that could quietly monitor security news and other feeds while I focused on my work.

---

## Simple by design

Paste a feed URL, click **Add feed**, and you're ready. RSSer checks that the address actually returns an RSS or Atom feed before saving it.

Each feed gets its own tab, so different sources stay organised and easy to browse. Double-click an entry to open the full article in your browser.

New installations start with the [Cloudflare Radar CVE feed](https://radar.cloudflare.com/zero-wire/cves/feed). Upgrading leaves existing subscriptions unchanged.

## Quietly working in the background

Closing the window doesn't stop RSSer. It stays active in the system tray and keeps checking your feeds. The tray icon changes when new entries arrive, and optional popup notifications tell you what's new.

Feeds refresh every **five minutes** by default, but you can change the interval. Want fewer interruptions? Turn off the popups and check the tray icon when it suits you.

## Small details that make a difference

- **Unread indicators:** a red line marks inactive tabs that have new entries.
- **Saved subscriptions:** your feeds are remembered between sessions.
- **Saved entries:** downloaded headlines and text are cached as JSON in `%LOCALAPPDATA%\RSSer\Entries`, survive restarts, and are available offline. Refreshes merge new entries without discarding older saved entries.
- **Retention controls:** keep up to **999 entries per feed** by default for **30 days**. Change either setting in Preferences, or use **Purge now** to remove older entries. Articles no longer supplied by the feed cannot be recovered retroactively. Removing a feed deletes its cache.
- **Search:** filter titles and summaries across feed tabs as you type; press **Esc** to clear.
- **Copy entries:** right-click an entry and choose **Copy**, or press **Ctrl+C**, to copy its headline and text.
- **Clickable notifications:** clicking a notification popup opens RSSer, restoring it if hidden or minimized.
- **Easy sharing:** the **Feeds** menu shows each feed's name and URL, with options to copy one address or all of them.
- **Light and dark themes:** RSSer follows your Windows colour scheme.
- **Stay in control:** mark feeds as read, refresh them manually, or exit completely from the tray menu.
- **No admin rights needed:** the installer works only within your Windows account and includes the required .NET runtime.

---

RSSer isn't trying to be a browser, a social platform or a huge news dashboard. It does one job: it keeps an eye on the feeds you choose, with a straightforward interface and minimal fuss.

> *Your feeds, quietly keeping you up to date.*

## Installing or upgrading

Download `RSSer-Setup.msi` from GitHub Releases and run it. Before upgrading, exit the running app using the system tray menu's **Exit** option; closing the window only hides it.

## Feedback

Feature requests or bug reports: [eljake@gmail.com](mailto:eljake@gmail.com)
