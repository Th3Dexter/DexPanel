# Trusting DexPanel's HTTPS certificate on the iPhone (one time)

The agent encrypts the connection with its **own** local root certificate. It creates the
certificate on first start, in `%ProgramData%\DexPanel\certs\`. No public certificate authority
is involved and nothing leaves your network. The iPhone has to be told once to trust that root.

## Why it is safe to trust

- The root can only vouch for **private IP addresses** (10.x, 172.16–31.x, 192.168.x, 127.x) and
  names ending in `.local` or your PC's name. This is enforced by *name constraints* in the
  certificate itself. Even if someone copied it, it could not impersonate a real website.
- Its private key never leaves the PC. The folder is readable only by SYSTEM and Administrators
  (set by `install.ps1`). The phone receives only the public `ca.cer`.

## Steps

1. On the iPhone, connected to the same Wi-Fi, open Safari at the **setup link** the agent prints.
   It looks like `http://192.168.1.50:8420/setup`. To show it again on the PC (elevated):
   ```powershell
   & "$env:ProgramFiles\DexPanel\DexPanel.Agent.exe" --show-pairing
   ```
2. Tap **Download the DexPanel certificate** → *Allow*. iOS says "Profile Downloaded".
3. Settings → General → **VPN & Device Management** → *DexPanel Local CA (your PC)* → **Install**.
4. Settings → General → About → **Certificate Trust Settings** → switch on **DexPanel Local CA**.
   (iOS requires this second step for any root you install yourself.)
5. Optional check: the SHA-256 fingerprint shown in the profile must match the one on the setup page.
6. Open the **pairing link** (`https://192.168.1.50:8443/#pair=K7QM4XPA`), or open `https://192.168.1.50:8443` and type the 8-character **pairing code** (e.g. `K7QM-4XPA`; case and dash don't matter). The status dot turns green.
7. Share → **Add to Home Screen**. Start DexPanel from the icon: full screen, landscape, and
   "Keep screen on" now works.

The `https://` address is a different site to Safari than the old `http://` one. Saved settings
and pairing don't carry over, so pair once more (step 6).

## Good to know

- **The PC gets a new IP address:** the agent issues a new server certificate from the same root
  automatically. The phone keeps trusting it, but it has to open the new address. Give the PC a
  fixed address (a DHCP reservation in your router) to avoid this.
- **Server certificate renewal:** automatic, 30 days before its 397-day validity ends. Nothing to do.
- **Starting over:** delete `%ProgramData%\DexPanel\certs\`, restart the agent, remove the old
  profile on the iPhone (VPN & Device Management) and repeat the steps.
- **Development without HTTPS:** set `"requireHttps": false` in `agent.json`. The dashboard then
  also works on `http://…:8420`, without wake lock or home-screen app support.
