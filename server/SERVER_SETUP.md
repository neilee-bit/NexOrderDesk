# PromoSys Server — set up the company storage PC

PromoSys Server turns an old office PC into the company's always-on storage server. Everything is kept in **one folder,
`D:\PromoSysData`**:

```
D:\PromoSysData\
  Orders\2026-11\4455 - Hasini Travels - T-Shirt Order - Kasun\     one folder per order
        4455 - Hasini Travels - T-Shirt Order - Kasun.pdf             the order PDF ("(2)", "(3)" = corrected versions)
        Attachments\receipt.jpg                                       advance / payment attachments from Marketing
        Order details.txt                                             number, name, customer, customer no., coordinator, dates
  archive\      every approved order with its full sheet (searched from every PromoSys PC)
  files\        pictures used on the order sheets, profile pictures, imported old NEX ORDER DESK PDFs
  backups\      daily backup of the online order data (90 days)
  logs\         server log (30 days)
```

Order folders are named **order number - customer - order name - coordinator** (until the Order Clerk gives the number they
start with `NEW`), so on the server PC you find any order with the Windows Explorer search box in `D:\PromoSysData\Orders`
(shortcut **PromoSys Orders** on the desktop). In PromoSys, search old orders in **Order Progress** (number, name, customer,
coordinator) and press **View**: the order details, its PDF and every file in its server folder open inside PromoSys.

Supabase ("PromoSys Demo") only carries light shared information: order details, users, permissions, progress and
approvals. That keeps the free plan far below its 500 MB limit.

## 1. What you need

| | |
|---|---|
| PC | Any Windows 10 / 11 PC (64-bit). 4 GB RAM is plenty. A small UPS is a good idea. |
| Disk | Drive `D:` for the data (if the PC has no `D:`, `C:\PromoSysData` is used). A second disk or USB drive for backups is best. |
| Network | Connected to the office network **by cable** (needed to switch the PC on over the network). |
| Fixed address | In your router, reserve the PC's IP address (DHCP reservation), e.g. `192.168.1.20`, so it never changes. |

## 2. Install (or update)

1. Download `PromoSys_Server_<version>.zip` from the PromoSys release on GitHub and unzip it on the server PC
   (for example to `C:\PromoSysServerSetup`).
2. Double-click **`Install.cmd`** and answer **Yes** to the Administrator question. That is all:
   - data folder `D:\PromoSysData`, backup copy on another drive when there is one (e.g. `E:\PromoSysBackup`);
   - the server starts with Windows, before anyone signs in, and restarts itself if it ever stops; a watchdog checks it
     every 5 minutes;
   - the **always-on settings** below;
   - at the end it shows the **address** (e.g. `http://192.168.1.20:8765`) and the **key** (`PSK-…`). Keep the key safe.

   Other folders or options (PowerShell as Administrator):

   ```powershell
   powershell -ExecutionPolicy Bypass -File install-server.ps1 -DataPath D:\PromoSysData -BackupPath E:\PromoSysBackup
   ```

   `-Port 8765` (default), `-BackupHour 21` (nightly backup at 9 pm), `-Name "Storage PC"`, `-SkipAlwaysOn`.

**Update** to a new version: unzip it and double-click `Install.cmd` again. The key, settings and all data are kept; files
saved by version 0.3.0 are moved into the order folders automatically at the first start. An install that used another data
folder (e.g. `C:\PromoSysData`) is copied to `D:\PromoSysData`; the old folder is kept as `…-moved-yyyyMMdd` until you delete it.

Check it: open `http://localhost:8765` on the server PC — the status page shows the address, free space, the number of order
folders and the last backup.

## 3. Always on (done by the installer: `always-on.ps1`)

- Power plan **PromoSys Server (always on)** (based on Ultimate / High performance): never sleeps or hibernates, disks never
  stop, processor at full speed, no power saving on USB, PCI Express and the network adapter. Only the screen turns off.
- The **power and sleep buttons do nothing**, and **Shut down / Restart / Sleep are removed** from the Start menu,
  Ctrl+Alt+Del and the sign-in screen, so nobody switches the server off by mistake.
- **Wake-on-LAN** is switched on. Every PromoSys PC remembers the server's network adapter; when the server does not answer,
  PromoSys sends the "wake up" signal and the server PC switches itself on. PromoSys shows *Server ✓* or *Server offline* next
  to "Synced".
- Hibernation and Fast Startup off; Windows restarts by itself after a crash and does not stop at "Startup Repair" after a
  power cut.
- Windows Update keeps the PC safe but restarts only at night (outside 06:00 – 23:00); the server starts again by itself.

**Set once in the BIOS / UEFI** (press Del or F2 while the PC starts; names differ by make):

| Setting | Value | Why |
|---|---|---|
| Restore on AC Power Loss / After Power Failure / AC Recovery | **Power On** | switches on by itself when the power comes back |
| Wake on LAN / Power On by PCI-E / Resume by LAN | **Enabled** | PromoSys can switch it on over the network |
| ErP / EuP Ready / Deep Sleep | **Disabled** | otherwise Wake-on-LAN does not work when the PC is off |

**Maintenance restart:** `restart-server-pc.cmd` (in `C:\Program Files\PromoSys Server`). To switch it off completely
(moving the PC): Command Prompt as Administrator → `shutdown /s /t 0`.
**Undo the always-on settings:** `always-on.ps1 -Undo`.

## 4. Connect PromoSys (once, on the Admin PC)

PromoSys → **Admin → Company server & backups** → choose **PromoSys Server**, enter the address and the key →
**Test** → **Save for every PC**. Every PromoSys PC uses the server from then on.

- New PDFs and attachments go into the order folders on the server, sheet pictures to `files\` (not online).
- **Name order folders** — gives every existing order its folder (number - customer - order name - coordinator) and updates
  the names; run it once after connecting, and any time later.
- **Move online files to the server** copies the files from older versions (stored online) into the order folders and removes
  them online — this frees the free-plan storage.
- **Archive old orders** keeps only the light details of completed orders older than the chosen months online; the full sheet
  stays on the server and opens from there.
- **Import old order PDFs** adds old NEX ORDER DESK PDFs to the searchable history.

## 5. When the server is off or the network is down

PromoSys keeps working. Files that cannot reach the server are kept on that PC (`%LocalAppData%\PromoSys\outbox`) and sent
automatically as soon as the server is back; the app shows how many are waiting and tries to switch the server on
(Wake-on-LAN). Small files (under 1 MB) are put online instead, so the Order Clerk still sees them —
**Move online files to the server** moves them later.

## 6. Backups and recovery

- Every night (BackupHour) new and changed files are copied to `BackupPath\current`, and the order archive of the day is saved
  as `BackupPath\snapshots\archive-yyyy-MM-dd.zip` (30 days kept). Files renamed or deleted on the server (e.g. an order folder
  renamed when it gets its number) move to `BackupPath\removed\yyyy-MM-dd` and are kept 30 days.
- PromoSys also saves a daily backup of all online order data to `DataPath\backups` (90 days kept).
- Run a backup now: Admin → Company server & backups → **Back up now**.

**Restore after a disk failure** (new disk, same drive letter):

```powershell
powershell -ExecutionPolicy Bypass -File "C:\Program Files\PromoSys Server\restore-server.ps1"
```

**Move to another PC:** install on the new PC, copy `D:\PromoSysData` (or restore from the backup disk), and copy
`%ProgramData%\PromoSysServer\server.json` from the old PC to keep the same key. Then update the address in PromoSys
(Admin → Company server).

## 7. Remove

`uninstall-server.ps1` (as Administrator) removes the program, its tasks and the always-on settings (`-KeepAlwaysOn` keeps
them). Data and backups are kept.

## 8. Settings file

`%ProgramData%\PromoSysServer\server.json` (readable by Administrators only):

```json
{
  "Port": 8765,
  "DataPath": "D:\\PromoSysData",
  "BackupPath": "E:\\PromoSysBackup",
  "BackupHour": 21,
  "KeepSnapshots": 30,
  "ApiKey": "PSK-XXXX-XXXX-XXXX-XXXX",
  "MaxFileMb": 200,
  "Name": "STORAGE-PC"
}
```

After changing it: run `Install.cmd` again, or restart the task (`Stop-ScheduledTask "PromoSys Server"; Start-ScheduledTask
"PromoSys Server"`). A new key (`"ApiKey": ""` → a new one is made at start) must then be entered again in PromoSys.

Logs: `D:\PromoSysData\logs\server-yyyyMMdd.log`.
