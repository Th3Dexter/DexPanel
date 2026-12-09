# iPhone display settings for a permanent DexPanel screen

DexPanel can only control what it draws. iOS decides brightness, when the screen turns off and
whether the phone locks. These settings make the iPhone 12 work as an always-on monitor while
keeping wear on the OLED panel low.

> **No software can guarantee that an OLED display will not burn in.** DexPanel's protection
> (black background, dimming, screen saver, pixel shift) reduces how long the same pixels stay
> bright. It doesn't remove the risk. Lower brightness and less on-time matter most.

## Required

| Setting | Where | Value | Why |
|---|---|---|---|
| Auto-Lock | Settings → Display & Brightness → Auto-Lock | **Never** (recommended) | DexPanel asks iOS to keep the screen on (Screen Wake Lock) when opened over HTTPS — but iOS drops that request in some situations (Low Power Mode, after a call). *Never* is the reliable fallback. Over plain `http://` it is required. |
| Rotation | Control Center → Portrait Orientation Lock | **Off** | The dashboard is designed for landscape. A web app cannot rotate itself. |
| Low Power Mode | Settings → Battery | **Off** | It forces Auto-Lock to 30 seconds and blocks the screen wake lock. |

## Recommended for OLED life

| Setting | Where | Suggested |
|---|---|---|
| Brightness | Control Center | As low as is comfortable (about 30–50 % indoors). The most effective protection. |
| Auto-Brightness | Settings → Accessibility → Display & Text Size | On. Lets iOS dim the screen in a dark room. |
| Reduce White Point | Settings → Accessibility → Display & Text Size | On, about 25–50 %. Lowers the brightest whites further. |
| Night Shift | Settings → Display & Brightness → Night Shift | Scheduled or always on. Warmer white puts less load on blue sub-pixels. |
| True Tone | Settings → Display & Brightness | Personal preference. No effect on burn-in. |

## Turning the screen off when you don't need it

A web app cannot switch the display off. Options:

- Press the side button when you leave the PC. Unlock and the page reconnects by itself.
- **Shortcuts → Automation → Time of Day** (e.g. 23:00) → *Lock Screen*, and another to open
  DexPanel in the morning, if your iOS version offers these actions.
- In DexPanel Settings, set **Dim level → Black**: after the dim delay the screen stays on but
  fully black (OLED pixels off) until you touch it.

## DexPanel's own protection (Settings on the phone)

| Feature | Default | What it does |
|---|---|---|
| Dim after | 1 min | Darkens the whole UI by the chosen level (Light, Medium, Strong or Black = pixels off). Redraws slow to every 5 s. |
| Pixel shift | On | Moves the UI by up to 2 px every 2 minutes, so edges and text don't sit on the same pixels for hours. |
| Reduce motion | On | No transitions or animations. |
| Keep screen on | On | Uses the Screen Wake Lock API. Works on the `https://` address (home-screen app included, iOS 18.4+); on `http://` the Auto-Lock setting decides. |

Any touch wakes the screen. That first touch only wakes it, so it can't press a button by accident.

## Power

Keep the phone on its Lightning cable. A battery that is always charged ages faster. In
Settings → Battery → Battery Health & Charging, turn **Optimized Battery Charging** on.
